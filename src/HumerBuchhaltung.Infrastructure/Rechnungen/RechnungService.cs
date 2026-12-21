using System.Data;
using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Vermittlung;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Rechnungen;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself. The figures of an invoice come from the Fachkern
/// (<see cref="Rechnungsbetraege"/>, <see cref="Pflichtangaben"/>, <see cref="Nummernkreis"/>); this service gathers what it
/// needs and stores the result.
/// </para>
/// <para>
/// Issuing, cancelling and taking over run in one serializable transaction each: the next number is read, the Einnahme (or
/// its Storno) is booked through <see cref="BuchungService"/> with every rule of the books, the PDF is stored as the Beleg of
/// that Buchung, the invoice is fixed and its cases are settled – all or nothing. Two people issuing at the same moment
/// block each other on the range of numbers; the database picks one, the execution strategy repeats the other from the
/// start, which then reads the next number: no number is skipped or given twice, and a case settled by the first is refused
/// for the second. If anything fails, nothing stays – except a PDF already written to the document store, which without its
/// row is seen by nobody (as with every upload).
/// </para>
/// </remarks>
internal sealed class RechnungService(
    AppDbContext context,
    MandantScope scope,
    BuchungService buchungen,
    IBelegService belege,
    IActorProvider actors,
    TimeProvider time) : IRechnungService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    private DateOnly Heute => BuchungenQuery.Today(time);

    // --- Reading --------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RechnungView>?> ListAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var von = new DateOnly(jahr, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);
        var rechnungen = await context.Set<Rechnung>().AsNoTracking()
            .Where(rechnung => rechnung.Status == RechnungStatus.Entwurf
                || rechnung.NummerJahr == jahr
                || (rechnung.Rechnungsdatum >= von && rechnung.Rechnungsdatum <= bis))
            .ToListAsync(cancellationToken);
        var geordnet = rechnungen
            .OrderBy(rechnung => rechnung.IsEntwurf ? 0 : 1)
            .ThenByDescending(rechnung => rechnung.Rechnungsdatum)
            .ThenByDescending(rechnung => rechnung.NummerLaufend)
            .ThenByDescending(rechnung => rechnung.CreatedAt)
            .ToList();
        return await ViewsAsync(geordnet, cancellationToken);
    }

    public Task<RechnungView?> GetAsync(Guid id, CancellationToken cancellationToken) => GetAsync(id, null, cancellationToken);

    public async Task<RechnungView?> GetAsync(Guid id, DateOnly? datum, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var rechnung = await context.Set<Rechnung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return rechnung is null ? null : (await ViewsAsync([rechnung], cancellationToken, datum))[0];
    }

    public async Task<OffeneRechnungen> OffeneAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var offen = await context.Set<Rechnung>().AsNoTracking()
            .Where(rechnung => rechnung.Art == RechnungArt.Rechnung && rechnung.Status == RechnungStatus.Ausgestellt)
            .ToListAsync(cancellationToken);
        var views = await ViewsAsync([.. offen.OrderBy(rechnung => rechnung.FaelligAm).ThenBy(rechnung => rechnung.Nummer, StringComparer.Ordinal)], cancellationToken);
        var ueberfaellig = views.Where(view => view.UeberfaelligTage > 0).ToList();
        return new OffeneRechnungen(
            views,
            views.Sum(view => view.SummeBrutto ?? 0m),
            ueberfaellig.Sum(view => view.SummeBrutto ?? 0m),
            ueberfaellig.Count);
    }

    public async Task<EntwuerfeZahl> EntwuerfeAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var entwuerfe = context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking().Where(rechnung => rechnung.Status == RechnungStatus.Entwurf);
        var anzahl = await entwuerfe.CountAsync(cancellationToken);
        return new EntwuerfeZahl(anzahl, anzahl == 1 ? await entwuerfe.Select(rechnung => rechnung.Id).SingleAsync(cancellationToken) : null);
    }

    public async Task<RechnungResult<NummerVorschau>?> NaechsteNummerAsync(int jahr, string? muster, int? mindeststellen, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var kreis = (await GrundlagenAsync(cancellationToken)).Nummernkreis;
        if (muster is not null || mindeststellen is not null)
        {
            // A pattern being typed in the settings: the next number as it would be written with it; nothing is stored.
            var probeMuster = muster ?? kreis.Muster;
            var probeStellen = mindeststellen ?? kreis.Mindeststellen;
            if (Nummernkreis.Pruefen("nummernmuster", probeMuster, probeStellen) is { Count: > 0 } errors)
            {
                return RechnungResult<NummerVorschau>.Invalid(errors);
            }

            kreis = new Nummernkreis(probeMuster.Trim(), probeStellen);
        }

        var nummer = await NaechsteAsync(kreis, jahr, cancellationToken);
        return RechnungResult<NummerVorschau>.Ok(new NummerVorschau(jahr, nummer.Text, kreis.Muster, kreis.Mindeststellen));
    }

    public async Task<RechnungDatei?> PdfAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var rechnung = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null || rechnung.IsEntwurf)
        {
            return null;
        }

        // A taken-over invoice may have got its PDF later, laid to its Buchung in the Belege.
        var belegId = rechnung.BelegId
            ?? await context.Set<Beleg>().AsNoTracking()
                .Where(beleg => beleg.BuchungId == rechnung.BuchungId)
                .OrderBy(beleg => beleg.EingegangenAm)
                .Select(beleg => (Guid?)beleg.Id)
                .FirstOrDefaultAsync(cancellationToken);
        if (belegId is not { } beleg || await belege.OpenFileAsync(beleg, cancellationToken) is not { } datei)
        {
            return null;
        }

        var endung = datei.Beleg.MediaType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => string.Empty,
        };
        return new RechnungDatei(Path.ChangeExtension(RechnungPdf.Dateiname(rechnung.Art, rechnung.Nummer!), endung), datei.Beleg.MediaType, datei.Content);
    }

    /// <remarks>
    /// Reads only: the draft is prepared and printed as <see cref="AusstellenInTransaktionAsync"/> would on that day (the same
    /// <see cref="Vorbereiten"/>, <see cref="Faelligkeit"/>, <see cref="NaechsteAsync"/> and <see cref="Drucken"/>), but
    /// nothing is tracked, booked or saved, so neither a number nor the change log is touched. The Kleinunternehmer counter is
    /// not asked: what it finds is for the person to confirm when issuing, not a reason to hide the preview.
    /// </remarks>
    public async Task<RechnungResult<RechnungDatei>> VorschauPdfAsync(Guid id, DateOnly? datum, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var rechnung = await context.Set<Rechnung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null || !rechnung.IsEntwurf)
        {
            return RechnungResult<RechnungDatei>.Failed(RechnungFailure.NotFound);
        }

        var tag = datum ?? rechnung.Rechnungsdatum ?? Heute;
        var datumFehler = Datumsfehler(tag, rechnung.FaelligAm);
        if (datumFehler.Count > 0)
        {
            return RechnungResult<RechnungDatei>.Invalid(datumFehler);
        }

        var grundlagen = await GrundlagenAsync(cancellationToken);
        var vorbereitung = Vorbereiten(rechnung.ToData(), grundlagen, tag, rechnung.Id);
        if (vorbereitung.Pflichtangaben.Any(befund => befund.Blockiert))
        {
            return RechnungResult<RechnungDatei>.Unvollstaendig(vorbereitung.Pflichtangaben);
        }

        if (await LetztesDatumAsync(tag.Year, cancellationToken) is { } letztes && tag < letztes)
        {
            return RechnungResult<RechnungDatei>.Invalid([new FieldError("rechnungsdatum", FieldErrorCode.Inconsistent)]);
        }

        var nummer = await NaechsteAsync(grundlagen.Nummernkreis, tag.Year, cancellationToken);
        var druck = Drucken(rechnung.Id, vorbereitung, grundlagen, nummer.Text, tag, Faelligkeit(rechnung.FaelligAm, tag, grundlagen), time.GetUtcNow(), vorschau: true);
        return RechnungResult<RechnungDatei>.Ok(new RechnungDatei(
            $"Vorschau {RechnungPdf.Dateiname(RechnungArt.Rechnung, nummer.Text)}",
            "application/pdf",
            new MemoryStream(RechnungPdf.Render(druck.Pdf), writable: false)));
    }

    public Task<KleinunternehmerView?> KleinunternehmerAsync(int jahr, CancellationToken cancellationToken) =>
        KleinunternehmerAsync(jahr, nurFuerKleinunternehmer: false, cancellationToken);

    public async Task<KleinunternehmerView?> KleinunternehmerAsync(int jahr, bool nurFuerKleinunternehmer, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (!Regelwerke.Exists(jahr) || Regelwerke.ForJahr(jahr).Rechnungen.Kleinunternehmer is not { } regel)
        {
            return null;
        }

        // The status of the year: on today in the current year, else on its last day.
        var profile = await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken);
        var stichtag = jahr == Heute.Year ? Heute : new DateOnly(jahr, 12, 31);
        var status = Steuerprofil.ValidOn(profile, stichtag)?.Umsatzsteuer;
        if (nurFuerKleinunternehmer && status != UmsatzsteuerStatus.Kleinunternehmer)
        {
            return null;
        }

        var umsaetze = await UmsaetzeAsync(jahr, cancellationToken);
        var stand = KleinunternehmerZaehler.Berechnen(jahr, regel, umsaetze);
        var entwuerfe = await context.Set<Rechnung>().AsNoTracking().Where(rechnung => rechnung.Status == RechnungStatus.Entwurf).ToListAsync(cancellationToken);
        return new KleinunternehmerView(
            jahr,
            regel.Umsatzgrenze,
            regel.Toleranzgrenze,
            regel.Warngrenze,
            stand.Umsatz,
            stand.UmsatzVorjahr,
            stand.Stufe,
            stand.Folge,
            stand.VorjahrUeberschritten,
            stand.BisZurGrenze,
            stand.GrenzeUeberschrittenAm,
            stand.ToleranzUeberschrittenAm,
            status,
            entwuerfe.Sum(entwurf => entwurf.Positionen.Sum(position => position.Netto)),
            umsaetze.Count(umsatz => umsatz.Ausfuehrung.Year == jahr));
    }

    /// <summary>The Kleinunternehmer counter of a year as it stands now; null for a year without rule set or without a modelled Kleinunternehmerregelung (2024).</summary>
    private async Task<KleinunternehmerStand?> StandAsync(int jahr, CancellationToken cancellationToken) =>
        Regelwerke.Exists(jahr) && Regelwerke.ForJahr(jahr).Rechnungen.Kleinunternehmer is { } regel
            ? KleinunternehmerZaehler.Berechnen(jahr, regel, await UmsaetzeAsync(jahr, cancellationToken))
            : null;

    /// <summary>
    /// The turnovers performed in <paramref name="jahr"/> and the year before, as the Kleinunternehmer limit counts them: every
    /// confirmed Einnahme by its Leistungsdatum (else Belegdatum), gross, and the Stornos of these on the day of their
    /// original, so that they take back what they cancel. Read for these two years only. Left out are positions with the key of
    /// the Eigenverbrauch without Umsatzsteuer („EVohneUSt“: by the stated choice no turnover). What the application cannot
    /// tell apart counts: Hilfsgeschäfte (a sale of a Wirtschaftsgut), compensations without supply in „Übrige Erträge“.
    /// </summary>
    private async Task<List<KleinunternehmerUmsatz>> UmsaetzeAsync(int jahr, CancellationToken cancellationToken)
    {
        var von = new DateOnly(jahr - 1, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);
        var einnahmen = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Art == BuchungArt.Einnahme && buchung.Status != BuchungStatus.Vorschlag && buchung.StornoVonId == null)
            .Where(buchung => (buchung.Leistungsdatum ?? buchung.Belegdatum) >= von && (buchung.Leistungsdatum ?? buchung.Belegdatum) <= bis)
            .ToListAsync(cancellationToken);
        var ids = einnahmen.Select(buchung => buchung.Id).ToList();
        var stornos = await context.Set<Buchung>().AsNoTracking()
            .Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value) && storno.Status != BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        var tage = einnahmen.ToDictionary(buchung => buchung.Id, buchung => buchung.Leistungsdatum ?? buchung.Belegdatum);
        static decimal Umsatz(Buchung buchung) =>
            buchung.Positionen.Where(position => position.Steuerschluessel != Domain.Eigenverbrauch.EigenverbrauchJahr.SteuerschluesselOhneUmsatzsteuer).Sum(position => position.Brutto);
        return
        [
            .. einnahmen.Select(buchung => new KleinunternehmerUmsatz(buchung.Id, tage[buchung.Id], Umsatz(buchung))),
            .. stornos.Select(storno => new KleinunternehmerUmsatz(storno.Id, tage[storno.StornoVonId!.Value], Umsatz(storno))),
        ];
    }
    // --- Drafts ---------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<RechnungView>> CreateAsync(RechnungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var (data, errors) = await EingabeAsync(eingabe.GeschaeftspartnerId, eingabe.LeistungVon, eingabe.LeistungBis, eingabe.Betreff, eingabe.Text, eingabe.Positionen, eingabe.Rechnungsdatum, eingabe.FaelligAm, eingabe.AuftragsangabenDrucken ?? true, cancellationToken);
        if (errors.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid(errors);
        }

        var rechnung = Rechnung.Entwurf(Guid.CreateVersion7(), mandantId, data, time.GetUtcNow());
        context.Add(rechnung);
        await context.SaveChangesAsync(cancellationToken);
        return RechnungResult<RechnungView>.Ok((await ViewsAsync([rechnung], cancellationToken))[0]);
    }

    public async Task<RechnungResult<RechnungView>> VorschauAsync(RechnungEingabe eingabe, DateOnly? datum, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var (data, errors) = await EingabeAsync(eingabe.GeschaeftspartnerId, eingabe.LeistungVon, eingabe.LeistungBis, eingabe.Betreff, eingabe.Text, eingabe.Positionen, eingabe.Rechnungsdatum, eingabe.FaelligAm, eingabe.AuftragsangabenDrucken ?? true, cancellationToken);
        if (errors.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid(errors);
        }

        // Never added to the context: the draft is shown as it would be, nothing is stored.
        var entwurf = Rechnung.Entwurf(Guid.CreateVersion7(), mandantId, data, time.GetUtcNow());
        return RechnungResult<RechnungView>.Ok((await ViewsAsync([entwurf], cancellationToken, datum))[0]);
    }

    public async Task<RechnungResult<RechnungView>> UpdateAsync(Guid id, RechnungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var rechnung = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        if (eingabe.Version is not { } version)
        {
            return RechnungResult<RechnungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        if (!rechnung.IsEntwurf)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Ausgestellt);
        }

        if (version != rechnung.Version)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        var (data, errors) = await EingabeAsync(eingabe.GeschaeftspartnerId, eingabe.LeistungVon, eingabe.LeistungBis, eingabe.Betreff, eingabe.Text, eingabe.Positionen, eingabe.Rechnungsdatum, eingabe.FaelligAm, eingabe.AuftragsangabenDrucken ?? true, cancellationToken);
        if (errors.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid(errors);
        }

        context.Entry(rechnung).Property(entity => entity.Version).OriginalValue = version;
        rechnung.ChangeEntwurf(data);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        return RechnungResult<RechnungView>.Ok((await ViewsAsync([rechnung], cancellationToken))[0]);
    }

    public async Task<RechnungResult<RechnungView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var rechnung = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        if (!rechnung.IsEntwurf)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Ausgestellt);
        }

        if (version is { } expected && expected != rechnung.Version)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        var view = (await ViewsAsync([rechnung], cancellationToken))[0];
        rechnung.EnsureDeletable();
        if (version is { } original)
        {
            context.Entry(rechnung).Property(entity => entity.Version).OriginalValue = original;
        }

        context.Remove(rechnung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        return RechnungResult<RechnungView>.Ok(view);
    }

    // --- Issuing ----------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<RechnungView>> AusstellenAsync(Guid id, AusstellenEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        if (eingabe.Version is not { } version)
        {
            return RechnungResult<RechnungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        // The dates given win; else those stored with the draft (the version check below makes sure they are still its own).
        var gespeichert = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(candidate => candidate.Id == id && candidate.Status == RechnungStatus.Entwurf)
            .Select(candidate => new { candidate.Rechnungsdatum, candidate.FaelligAm })
            .SingleOrDefaultAsync(cancellationToken);
        var datum = eingabe.Rechnungsdatum ?? gespeichert?.Rechnungsdatum ?? Heute;
        var faelligAm = eingabe.FaelligAm ?? gespeichert?.FaelligAm;
        var datumFehler = Datumsfehler(datum, faelligAm);
        if (datumFehler.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid(datumFehler);
        }

        var confirmation = Confirm();
        var mitTagen = eingabe with { Rechnungsdatum = datum, FaelligAm = faelligAm };
        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => AusstellenInTransaktionAsync(id, version, datum, mitTagen, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        return result ?? RechnungResult<RechnungView>.Ok((await GetAsync(id, cancellationToken))!);
    }

    private async Task<RechnungResult<RechnungView>?> AusstellenInTransaktionAsync(Guid id, int version, DateOnly datum, AusstellenEingabe eingabe, Confirmation confirmation, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var rechnung = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        if (!rechnung.IsEntwurf)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Ausgestellt);
        }

        if (rechnung.Version != version)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        var grundlagen = await GrundlagenAsync(cancellationToken, faelleVerfolgen: true);
        var stand = await StandAsync((rechnung.LeistungBis ?? datum).Year, cancellationToken);
        var vorbereitung = Vorbereiten(rechnung.ToData(), grundlagen, datum, rechnung.Id, stand, eingabe.GrenzeBestaetigt);
        if (vorbereitung.Pflichtangaben.Any(befund => befund.Blockiert))
        {
            return RechnungResult<RechnungView>.Unvollstaendig(vorbereitung.Pflichtangaben);
        }

        // Numbers follow the days: an invoice is not dated before the last one issued in its year.
        if (await LetztesDatumAsync(datum.Year, cancellationToken) is { } letztes && datum < letztes)
        {
            return RechnungResult<RechnungView>.Invalid([new FieldError("rechnungsdatum", FieldErrorCode.Inconsistent)]);
        }

        var betraege = vorbereitung.Betraege!;
        Uebertragung? uebertragung = null;
        if (eingabe.ZahlungUebertragen)
        {
            var (gefunden, fehler) = await UebertragungAsync(rechnung, betraege.Brutto, cancellationToken);
            if (fehler is not null)
            {
                return RechnungResult<RechnungView>.Invalid([fehler]);
            }

            uebertragung = gefunden;
        }

        var faellig = Faelligkeit(eingabe.FaelligAm, datum, grundlagen);
        var nummer = await NaechsteAsync(grundlagen.Nummernkreis, datum.Year, cancellationToken);
        rechnung.ChangeEntwurf(vorbereitung.Daten);

        // The Stornorechnung of the paid original is settled on its own day; the money counts for this invoice from that day on.
        if (uebertragung is { } zahlung)
        {
            var settled = await buchungen.ZahlungFuerRechnungAsync(zahlung.Storno.BuchungId!.Value, zahlung.Tag, zahlung.Weg, cancellationToken);
            if (settled.Value is null)
            {
                return RechnungResult<RechnungView>.Refused(settled);
            }

            zahlung.Storno.Bezahlen(zahlung.Tag, zahlung.Weg);
        }

        var buchung = await buchungen.CreateFuerRechnungAsync(
            BuchungFor(vorbereitung.Daten, betraege, nummer.Text, datum, uebertragung?.Tag, uebertragung?.Weg ?? Zahlungsweg.Bank, grundlagen),
            cancellationToken);
        if (buchung.Value is not { } gebucht)
        {
            return RechnungResult<RechnungView>.Refused(buchung);
        }

        var druck = Drucken(rechnung.Id, vorbereitung, grundlagen, nummer.Text, datum, faellig, confirmation.At, vorschau: false);
        var belegId = await AblegenAsync(RechnungPdf.Render(druck.Pdf), RechnungPdf.Dateiname(RechnungArt.Rechnung, nummer.Text), gebucht.Id, cancellationToken);
        if (belegId is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Beleg);
        }

        if (uebertragung is not null)
        {
            rechnung.ZahlungUebertragenVermerken();
        }

        rechnung.Ausstellen(new RechnungAusstellung(nummer, datum, faellig, druck.Empfaenger, druck.Status, druck.Befreiungshinweis, betraege, gebucht.Id, belegId, confirmation));
        if (uebertragung is { } bezahlt)
        {
            rechnung.Bezahlen(bezahlt.Tag, bezahlt.Weg);
        }

        if (Abrechnen(rechnung, grundlagen) is { Count: > 0 } vergeben)
        {
            return new RechnungResult<RechnungView>(null, RechnungFailure.FallVergeben, vergeben, []);
        }

        if (await SpeichernAsync(cancellationToken) is { } speicherfehler)
        {
            return speicherfehler.As<RechnungView>();
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>The payment of a cancelled, paid invoice carried over to its correction: its Stornorechnung, the day and the way.</summary>
    private sealed record Uebertragung(Rechnung Storno, DateOnly Tag, Zahlungsweg Weg);

    /// <summary>
    /// Whether the payment of the original of the correction <paramref name="korrektur"/> can be carried over to it, and how.
    /// <para>
    /// The money came once, on the day the original was paid. Cancelling a paid invoice and writing it anew with the same amount
    /// is no change of the Entgelt (§ 16 Abs. 1 UStG works only from the period of a change, UStR 2000 Rz 1533 and 2386): the
    /// original period stays as it is, and in the period of the correction the Stornorechnung and the new invoice cancel out. So
    /// the Stornorechnung counts as settled on its own day, and the new invoice as paid on that same day: in the
    /// Einnahmen-Ausgaben-Rechnung and the UVA the original stays one income on the real payment day, and the day of the
    /// correction adds −X + X = 0. A different amount is a different Entgelt: then the difference really flows and is paid or
    /// refunded on its own day, so carrying over is refused (no partial payments in these books).
    /// </para>
    /// </summary>
    private async Task<(Uebertragung? Uebertragung, FieldError? Fehler)> UebertragungAsync(Rechnung korrektur, decimal brutto, CancellationToken cancellationToken)
    {
        if (korrektur.KorrekturVonId is not { } originalId)
        {
            return (null, new FieldError("zahlungUebertragen", FieldErrorCode.InvalidValue));
        }

        var original = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking().SingleAsync(entry => entry.Id == originalId, cancellationToken);
        var storno = await context.Set<Rechnung>().SingleOrDefaultAsync(entry => entry.StornoVonId == originalId, cancellationToken);
        if (original is not { BezahltAm: not null, Zahlungsweg: { } weg } || storno is not { Status: RechnungStatus.Ausgestellt, Rechnungsdatum: { } tag })
        {
            // Nothing to carry over: the original was not paid, or its money was paid back already.
            return (null, new FieldError("zahlungUebertragen", FieldErrorCode.InvalidValue));
        }

        return original.SummeBrutto != brutto
            ? (null, new FieldError("zahlungUebertragen", FieldErrorCode.Inconsistent))
            : (new Uebertragung(storno, tag, weg), null);
    }
    // --- Payment ----------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<RechnungView>> ZahlungAsync(Guid id, ZahlungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var errors = new Checker().Given("bezahltAm", eingabe.BezahltAm).Given("version", eingabe.Version).Day("bezahltAm", eingabe.BezahltAm, required: false);
        if (eingabe.Zahlungsweg is { } weg && (!Enum.IsDefined(weg) || weg == Zahlungsweg.Entnahme))
        {
            errors.Add("zahlungsweg", FieldErrorCode.InvalidValue);
        }

        if (eingabe.BezahltAm > Heute)
        {
            errors.Add("bezahltAm", FieldErrorCode.OutOfRange);
        }

        if (errors.Errors.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid(errors.Errors);
        }

        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => ZahlungInTransaktionAsync(id, eingabe.Version!.Value, eingabe.BezahltAm, eingabe.Zahlungsweg ?? Zahlungsweg.Bank, cancellationToken));
        context.ChangeTracker.Clear();
        return result ?? RechnungResult<RechnungView>.Ok((await GetAsync(id, cancellationToken))!);
    }

    public async Task<RechnungResult<RechnungView>> ZahlungZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (version is not { } expected)
        {
            return RechnungResult<RechnungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => ZahlungInTransaktionAsync(id, expected, null, Zahlungsweg.Bank, cancellationToken));
        context.ChangeTracker.Clear();
        return result ?? RechnungResult<RechnungView>.Ok((await GetAsync(id, cancellationToken))!);
    }

    /// <summary>Records the payment (or with <paramref name="bezahltAm"/> null takes it back) on invoice and Buchung together.</summary>
    private async Task<RechnungResult<RechnungView>?> ZahlungInTransaktionAsync(Guid id, int version, DateOnly? bezahltAm, Zahlungsweg zahlungsweg, CancellationToken cancellationToken)
    {
        // Inside the transaction of a caller (the bank assigns a line to the invoice) the payment is part of that one.
        var eigene = context.Database.CurrentTransaction is null;
        if (eigene)
        {
            context.ChangeTracker.Clear();
        }

        await using var transaction = eigene ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        var rechnung = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        if (rechnung.Version != version)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        var erwartet = bezahltAm is null ? RechnungStatus.Bezahlt : RechnungStatus.Ausgestellt;
        if (rechnung.Status != erwartet || rechnung.BuchungId is not { } buchungId)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.FalscherStatus);
        }

        // A Stornorechnung is „paid“ when the money of its paid original went back; an unpaid original has nothing to refund.
        if (bezahltAm is not null && rechnung.StornoVonId is { } originalId
            && await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking().Where(original => original.Id == originalId).Select(original => original.BezahltAm).SingleAsync(cancellationToken) is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.FalscherStatus);
        }

        var buchung = await buchungen.ZahlungFuerRechnungAsync(buchungId, bezahltAm, zahlungsweg, cancellationToken);
        if (buchung.Value is null)
        {
            return RechnungResult<RechnungView>.Refused(buchung);
        }

        if (bezahltAm is { } tag)
        {
            rechnung.Bezahlen(tag, zahlungsweg);
        }
        else
        {
            rechnung.ZahlungZuruecknehmen();
        }

        if (await SpeichernAsync(cancellationToken) is { } fehler)
        {
            return fehler.As<RechnungView>();
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return null;
    }

    // --- Storno -----------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<StornoErgebnis>> StornoAsync(Guid id, RechnungStornoEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        if (eingabe.Version is not { } version)
        {
            return RechnungResult<StornoErgebnis>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var datum = eingabe.Datum ?? Heute;
        var errors = new Checker().Day("datum", datum, required: true).Optional("text", eingabe.Text, Limits.Note).Errors.ToList();
        if (datum > Heute)
        {
            errors.Add(new FieldError("datum", FieldErrorCode.OutOfRange));
        }

        if (errors.Count > 0)
        {
            return RechnungResult<StornoErgebnis>.Invalid(errors);
        }

        var confirmation = Confirm();
        Guid? korrekturId = eingabe.Korrektur ? Guid.CreateVersion7() : null;
        var stornoId = Guid.CreateVersion7();
        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => StornoInTransaktionAsync(id, version, datum, eingabe.Text, stornoId, korrekturId, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        if (result is not null)
        {
            return result;
        }

        var storno = (await GetAsync(stornoId, cancellationToken))!;
        var original = (await GetAsync(id, cancellationToken))!;
        var korrektur = korrekturId is { } neu ? await GetAsync(neu, cancellationToken) : null;
        return RechnungResult<StornoErgebnis>.Ok(new StornoErgebnis(storno, original, korrektur, original.BezahltAm is not null));
    }

    private async Task<RechnungResult<StornoErgebnis>?> StornoInTransaktionAsync(Guid id, int version, DateOnly datum, string? text, Guid stornoId, Guid? korrekturId, Confirmation confirmation, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var original = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (original is null)
        {
            return RechnungResult<StornoErgebnis>.Failed(RechnungFailure.NotFound);
        }

        if (original.Version != version)
        {
            return RechnungResult<StornoErgebnis>.Failed(RechnungFailure.Stale);
        }

        if (original.Art != RechnungArt.Rechnung || original.Status is not (RechnungStatus.Ausgestellt or RechnungStatus.Bezahlt) || original.BuchungId is not { } buchungId)
        {
            return RechnungResult<StornoErgebnis>.Failed(RechnungFailure.FalscherStatus);
        }

        if (datum < original.Rechnungsdatum || (await LetztesDatumAsync(datum.Year, cancellationToken) is { } letztes && datum < letztes))
        {
            return RechnungResult<StornoErgebnis>.Invalid([new FieldError("datum", FieldErrorCode.Inconsistent)]);
        }

        var grundlagen = await GrundlagenAsync(cancellationToken, faelleVerfolgen: true);
        if (grundlagen.Briefkopf is null)
        {
            return RechnungResult<StornoErgebnis>.Unvollstaendig(AusstellerBefunde(grundlagen));
        }

        var nummer = await NaechsteAsync(grundlagen.Nummernkreis, datum.Year, cancellationToken);
        var begruendung = Checker.Clean(text) ?? $"Stornorechnung {nummer.Text} zur Rechnung {original.Nummer}";
        var buchung = await buchungen.StornoFuerRechnungAsync(buchungId, datum, nummer.Text, begruendung.Length > Limits.Note ? begruendung[..Limits.Note] : begruendung, cancellationToken);
        if (buchung.Value is not { } storniert)
        {
            return new RechnungResult<StornoErgebnis>(null, RechnungFailure.Buchung, [], [], buchung);
        }

        var betraege = original.Betraege()!;
        var negiert = Rechnungsbetraege.Aus([.. betraege.Positionen.Select(position => new RechnungsPositionBetrag(-position.Netto, position.SteuersatzProzent, -position.Umsatzsteuer, -position.Brutto))]);
        var empfaenger = new RechnungEmpfaenger(original.EmpfaengerName!, original.EmpfaengerZusatz, original.EmpfaengerStrasse, original.EmpfaengerPlz, original.EmpfaengerOrt, original.EmpfaengerLand ?? "AT", original.EmpfaengerUid);
        var pdf = RechnungPdf.Render(new RechnungPdfDaten(
            stornoId,
            RechnungArt.Stornorechnung,
            nummer.Text,
            datum,
            original.LeistungVon,
            original.LeistungBis!.Value,
            datum,
            original.Betreff,
            Checker.Clean(text),
            null,
            grundlagen.Briefkopf,
            empfaenger,
            original.Umsatzsteuer!.Value,
            original.Befreiungshinweis,
            [.. PdfPositionen([.. original.Positionen.Select(position => position.ToData())]).Select(position => position with { Einzelpreis = -position.Einzelpreis })],
            negiert,
            grundlagen.Konto,
            original.Nummer,
            original.Rechnungsdatum,
            confirmation.At,
            original.AuftragsangabenDrucken));
        var belegId = await AblegenAsync(pdf, RechnungPdf.Dateiname(RechnungArt.Stornorechnung, nummer.Text), storniert.Id, cancellationToken);
        if (belegId is null)
        {
            return RechnungResult<StornoErgebnis>.Failed(RechnungFailure.Beleg);
        }

        context.Add(Rechnung.Storno(stornoId, original, nummer, datum, text, storniert.Id, belegId, confirmation));
        original.Stornieren();

        // The cases are open for a new invoice again.
        foreach (var fall in grundlagen.Faelle.Values.Where(fall => fall.RechnungId == original.Id))
        {
            fall.RechnungFreigeben(original.Id);
        }

        if (korrekturId is { } neu)
        {
            context.Add(Rechnung.Korrekturentwurf(neu, original, confirmation.At));
        }

        if (await SpeichernAsync(cancellationToken) is { } fehler)
        {
            return fehler.As<StornoErgebnis>();
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    // --- Taking over ------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<RechnungView>> UebernehmenAsync(RechnungUebernahmeEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var check = new Checker()
            .Required("nummer", eingabe.Nummer, Rechnung.NummerMaxLength)
            .Day("rechnungsdatum", eingabe.Rechnungsdatum, required: true)
            .Day("faelligAm", eingabe.FaelligAm, required: false)
            .Given("geschaeftspartnerId", eingabe.GeschaeftspartnerId)
            .Day("bezahltAm", eingabe.BezahltAm, required: false);
        if (eingabe.Positionen is not { Count: > 0 })
        {
            check.Add("positionen", FieldErrorCode.Required);
        }

        if (eingabe.Rechnungsdatum > Heute)
        {
            check.Add("rechnungsdatum", FieldErrorCode.OutOfRange);
        }

        // A customer may pay on the order, before the invoice; never in the future.
        if (eingabe.BezahltAm is { } bezahlt && bezahlt > Heute)
        {
            check.Add("bezahltAm", FieldErrorCode.OutOfRange);
        }

        if (eingabe.FaelligAm is { } faellig && faellig < eingabe.Rechnungsdatum)
        {
            check.Add("faelligAm", FieldErrorCode.Inconsistent);
        }

        if (eingabe.Zahlungsweg is { } weg && (!Enum.IsDefined(weg) || weg == Zahlungsweg.Entnahme))
        {
            check.Add("zahlungsweg", FieldErrorCode.InvalidValue);
        }

        var (data, errors) = await EingabeAsync(eingabe.GeschaeftspartnerId, eingabe.LeistungVon, eingabe.LeistungBis ?? eingabe.Rechnungsdatum, eingabe.Betreff, eingabe.Text, eingabe.Positionen, null, null, true, cancellationToken);
        errors.InsertRange(0, check.Errors);
        if (eingabe.BelegId is { } wanted && await belege.GetAsync(wanted, cancellationToken) is not { Zustand: BelegZustand.Offen })
        {
            // Only a Beleg that waits for the Belegprüfung becomes the PDF of the invoice.
            errors.Add(new FieldError("belegId", FieldErrorCode.UnknownReference));
        }

        if (errors.Count > 0)
        {
            return RechnungResult<RechnungView>.Invalid([.. errors.DistinctBy(error => (error.Field, error.Code))]);
        }

        var id = Guid.CreateVersion7();
        var confirmation = Confirm();
        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => UebernehmenInTransaktionAsync(id, mandantId, eingabe, data, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        return result ?? RechnungResult<RechnungView>.Ok((await GetAsync(id, cancellationToken))!);
    }

    private async Task<RechnungResult<RechnungView>?> UebernehmenInTransaktionAsync(Guid id, Guid mandantId, RechnungUebernahmeEingabe eingabe, RechnungData data, Confirmation confirmation, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var datum = eingabe.Rechnungsdatum!.Value;
        var grundlagen = await GrundlagenAsync(cancellationToken, faelleVerfolgen: true);

        // A number that fits the pattern occupies its running number; any other is kept as text and moves no counter.
        var text = Checker.Clean(eingabe.Nummer)!;
        var nummer = grundlagen.Nummernkreis.TryLesen(text, out var jahr, out var laufend)
            ? new RechnungNummer(text, jahr, laufend)
            : new RechnungNummer(text, datum.Year, null);
        var vergeben = await context.Set<Rechnung>().IgnoreAutoIncludes()
            .AnyAsync(rechnung => rechnung.Nummer == text || (nummer.Laufend != null && rechnung.NummerJahr == nummer.Jahr && rechnung.NummerLaufend == nummer.Laufend), cancellationToken);
        if (vergeben)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NummerVergeben);
        }

        // A number that is not the next of its year leaves a gap for good (or fills one): only when the person confirms it.
        if (nummer.Laufend is { } belegt && !eingabe.NummerBestaetigt)
        {
            var naechste = await NaechsteAsync(grundlagen.Nummernkreis, nummer.Jahr, cancellationToken);
            if (naechste.Laufend != belegt)
            {
                return new RechnungResult<RechnungView>(null, RechnungFailure.NummerLuecke, [], [], ErwarteteNummer: naechste.Text);
            }
        }

        // What the books need; the issuer's details are on the invoice written outside and are not asked for here.
        var vorbereitung = Vorbereiten(data, grundlagen, datum, id);
        var blockiert = vorbereitung.Pflichtangaben
            .Where(befund => befund.Blockiert && befund.Code is not (PflichtangabeCode.AusstellerName or PflichtangabeCode.AusstellerAnschrift or PflichtangabeCode.AusstellerUid or PflichtangabeCode.Bankkonto or PflichtangabeCode.EmpfaengerAnschrift))
            .ToList();
        if (blockiert.Count > 0)
        {
            return RechnungResult<RechnungView>.Unvollstaendig(blockiert);
        }

        var betraege = vorbereitung.Betraege!;
        var bezahltAm = eingabe.BezahltAm;
        var zahlungsweg = eingabe.Zahlungsweg ?? Zahlungsweg.Bank;
        Guid buchungId;
        if (eingabe.BuchungId is { } vorhandeneId)
        {
            // The income is in the books already (the takeover of the workbooks, or entered by hand): the invoice takes that
            // Buchung over instead of counting the income twice. It decides the payment.
            var (vorhanden, fehler) = await VorhandeneBuchungAsync(vorhandeneId, data.GeschaeftspartnerId!.Value, betraege.Brutto, bezahltAm, cancellationToken);
            if (fehler is not null)
            {
                return RechnungResult<RechnungView>.Invalid([fehler]);
            }

            buchungId = vorhanden!.Id;
            bezahltAm = vorhanden.Zahlungsdatum;
            zahlungsweg = vorhanden.Zahlungsweg;
        }
        else
        {
            // Herkunft „Erzeugt“: this Buchung was written for the take-over and goes with it when the take-over is withdrawn.
            var buchung = await buchungen.CreateFuerRechnungAsync(BuchungFor(vorbereitung.Daten, betraege, text, datum, bezahltAm, zahlungsweg, grundlagen, Herkunft.Erzeugt), cancellationToken);
            if (buchung.Value is not { } gebucht)
            {
                return RechnungResult<RechnungView>.Refused(buchung);
            }

            buchungId = gebucht.Id;
        }

        if (eingabe.BelegId is { } belegId && (await belege.LinkAsync(belegId, buchungId, cancellationToken)).Beleg is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Beleg);
        }

        var status = vorbereitung.Status!.Value;
        var hinweis = Befreiungshinweis(vorbereitung);
        var faellig = Faelligkeit(eingabe.FaelligAm, datum, grundlagen);
        var rechnung = Rechnung.Uebernehmen(
            id,
            mandantId,
            vorbereitung.Daten,
            new RechnungAusstellung(nummer, datum, faellig, Empfaenger(grundlagen.Partner[data.GeschaeftspartnerId!.Value]), status, hinweis, betraege, buchungId, eingabe.BelegId, confirmation),
            bezahltAm,
            zahlungsweg,
            confirmation.At);
        context.Add(rechnung);
        if (Abrechnen(rechnung, grundlagen) is { Count: > 0 } faelle)
        {
            return new RechnungResult<RechnungView>(null, RechnungFailure.FallVergeben, faelle, []);
        }

        if (await SpeichernAsync(cancellationToken) is { } speicherfehler)
        {
            return speicherfehler.Failure == RechnungFailure.Stale ? RechnungResult<RechnungView>.Failed(RechnungFailure.NummerVergeben) : speicherfehler;
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// A Buchung a taken-over invoice may take over: a confirmed Einnahme of the customer that is no Storno, not cancelled, no
    /// other invoice's and no yearly transfer's, with the gross amount of the invoice. A payment day given must be its own.
    /// </summary>
    private async Task<(Buchung? Buchung, FieldError? Fehler)> VorhandeneBuchungAsync(Guid id, Guid kunde, decimal brutto, DateOnly? bezahltAm, CancellationToken cancellationToken)
    {
        var buchung = await context.Set<Buchung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (buchung is null)
        {
            return (null, new FieldError("buchungId", FieldErrorCode.UnknownReference));
        }

        var geeignet = buchung is { Art: BuchungArt.Einnahme, StornoVonId: null } && buchung.Status != BuchungStatus.Vorschlag && buchung.GeschaeftspartnerId == kunde
            && !await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(storno => storno.StornoVonId == id, cancellationToken)
            && await Rechnungsbuchungen.FuerBuchungAsync(context, id, cancellationToken) is null
            && await Jahresuebernahmen.FuerBuchungAsync(context, id, cancellationToken) is null;
        if (!geeignet)
        {
            return (null, new FieldError("buchungId", FieldErrorCode.InvalidValue));
        }

        if (buchung.Positionen.Sum(position => position.Brutto) != brutto)
        {
            return (null, new FieldError("buchungId", FieldErrorCode.Inconsistent));
        }

        return bezahltAm is { } tag && tag != buchung.Zahlungsdatum
            ? (null, new FieldError("bezahltAm", FieldErrorCode.Inconsistent))
            : (buchung, null);
    }

    public async Task<RechnungResult<RechnungView>> UebernahmeZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (version is not { } expected)
        {
            return RechnungResult<RechnungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var view = await GetAsync(id, cancellationToken);
        if (view is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        var result = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => ZuruecknehmenInTransaktionAsync(id, expected, cancellationToken));
        context.ChangeTracker.Clear();
        return result ?? RechnungResult<RechnungView>.Ok(view);
    }

    /// <summary>
    /// The take-over goes as a whole: invoice and lines (the change log keeps them), its PDF back to the Belegprüfung, the cases
    /// open again, its own Buchung deleted through the books (refused there once reported or festgeschrieben); a Buchung it
    /// adopted stays as it was before.
    /// </summary>
    private async Task<RechnungResult<RechnungView>?> ZuruecknehmenInTransaktionAsync(Guid id, int version, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var rechnung = await context.Set<Rechnung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (rechnung is null)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NotFound);
        }

        if (rechnung.Version != version)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }

        try
        {
            rechnung.EnsureZuruecknehmbar();
        }
        catch (RuleViolationException)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.FalscherStatus);
        }

        // Nothing issued after it in its year: its number may already be what later numbers continue from.
        var spaeter = await context.Set<Rechnung>().IgnoreAutoIncludes()
            .AnyAsync(
                other => other.Id != id && other.Status != RechnungStatus.Entwurf && other.NummerJahr == rechnung.NummerJahr
                    && (other.AusgestelltAm > rechnung.AusgestelltAm || (rechnung.NummerLaufend != null && other.NummerLaufend > rechnung.NummerLaufend)),
                cancellationToken);
        var buchung = await context.Set<Buchung>().AsNoTracking().SingleAsync(entry => entry.Id == rechnung.BuchungId, cancellationToken);
        // An issued invoice whose Buchung went into a report stays issued: it is cancelled by a Stornorechnung
        // (docs/RECHNUNGEN.md), the one place where the Storno remains the way – the invoice was sent out.
        if (spaeter || buchung.Status is BuchungStatus.Gemeldet or BuchungStatus.Festgeschrieben)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NichtZurueckzunehmen);
        }

        foreach (var fall in await context.Set<Vermittlungsfall>().Where(fall => fall.RechnungId == id).ToListAsync(cancellationToken))
        {
            fall.RechnungFreigeben(id);
        }

        var belegIds = await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.BuchungId == buchung.Id).Select(beleg => beleg.Id).ToListAsync(cancellationToken);
        context.Remove(rechnung);
        if (await SpeichernAsync(cancellationToken) is { } fehler)
        {
            return fehler;
        }

        if (buchung.Herkunft == Herkunft.Erzeugt)
        {
            // Its own Buchung: the Belege go back to the Belegprüfung, the Buchung is taken back by the books.
            foreach (var belegId in belegIds)
            {
                if ((await belege.UnlinkAsync(belegId, cancellationToken)).Failure is not null)
                {
                    return RechnungResult<RechnungView>.Failed(RechnungFailure.Beleg);
                }
            }

            var geloescht = await buchungen.DeleteAsync(buchung.Id, null, cancellationToken);
            if (geloescht.Value is null)
            {
                return RechnungResult<RechnungView>.Failed(RechnungFailure.NichtZurueckzunehmen);
            }
        }
        else if (rechnung.BelegId is { } pdf && (await belege.UnlinkAsync(pdf, cancellationToken)).Failure is not null)
        {
            // An adopted Buchung keeps its own Belege; only the PDF taken over with the invoice goes back.
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Beleg);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }
    // --- Reminder ---------------------------------------------------------------------------------------------------------

    public async Task<RechnungResult<RechnungDatei>> ZahlungserinnerungAsync(ZahlungserinnerungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        if (eingabe.GeschaeftspartnerId is not { } partnerId)
        {
            return RechnungResult<RechnungDatei>.Invalid([new FieldError("geschaeftspartnerId", FieldErrorCode.Required)]);
        }

        var offen = await context.Set<Rechnung>()
            .Where(rechnung => rechnung.GeschaeftspartnerId == partnerId && rechnung.Art == RechnungArt.Rechnung && rechnung.Status == RechnungStatus.Ausgestellt)
            .OrderBy(rechnung => rechnung.FaelligAm)
            .ThenBy(rechnung => rechnung.Nummer)
            .ToListAsync(cancellationToken);
        if (eingabe.RechnungIds is { Count: > 0 } ids)
        {
            if (ids.Any(wanted => offen.All(rechnung => rechnung.Id != wanted)))
            {
                // Only open invoices of this customer.
                return RechnungResult<RechnungDatei>.Invalid([new FieldError("rechnungIds", FieldErrorCode.UnknownReference)]);
            }

            offen = [.. offen.Where(rechnung => ids.Contains(rechnung.Id))];
        }
        else
        {
            // Without a choice: what is overdue; an invoice not yet due is no reason to remind.
            var stichtag = Heute;
            offen = [.. offen.Where(rechnung => rechnung.FaelligAm < stichtag)];
        }

        if (offen.Count == 0)
        {
            return RechnungResult<RechnungDatei>.Failed(RechnungFailure.NichtsOffen);
        }

        var grundlagen = await GrundlagenAsync(cancellationToken);
        if (grundlagen.Briefkopf is null)
        {
            return RechnungResult<RechnungDatei>.Unvollstaendig(AusstellerBefunde(grundlagen));
        }

        var heute = Heute;
        var erste = offen[0];
        var pdf = ZahlungserinnerungPdf.Render(new ZahlungserinnerungDaten(
            Guid.CreateVersion7(),
            heute,
            grundlagen.Briefkopf,
            new RechnungEmpfaenger(erste.EmpfaengerName!, erste.EmpfaengerZusatz, erste.EmpfaengerStrasse, erste.EmpfaengerPlz, erste.EmpfaengerOrt, erste.EmpfaengerLand ?? "AT", erste.EmpfaengerUid),
            [.. offen.Select(rechnung => new ErinnerungPosten(rechnung.Nummer!, rechnung.Rechnungsdatum!.Value, rechnung.FaelligAm!.Value, rechnung.SummeBrutto ?? 0m))],
            grundlagen.Konto,
            time.GetUtcNow()));
        offen.ForEach(rechnung => rechnung.ErinnerungVermerken(heute));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RechnungResult<RechnungDatei>.Failed(RechnungFailure.Stale);
        }

        return RechnungResult<RechnungDatei>.Ok(new RechnungDatei(ZahlungserinnerungPdf.Dateiname(heute), "application/pdf", new MemoryStream(pdf, writable: false)));
    }

    // --- What issuing needs -----------------------------------------------------------------------------------------------

    /// <summary>The issuer, the settings and everything a draft refers to, read once.</summary>
    private sealed record Grundlagen(
        MandantStammdaten? Stammdaten,
        RechnungseinstellungenData Einstellungen,
        Nummernkreis Nummernkreis,
        Bankkonto? Bank,
        List<Steuerprofil> Profile,
        Dictionary<Guid, Geschaeftspartner> Partner,
        Dictionary<Guid, Kategorie> Kategorien,
        Dictionary<Guid, Vermittlungsfall> Faelle,
        HashSet<Guid> StornierteGutschriften)
    {
        public Zahlungskonto? Konto => Bank is { } bank ? new Zahlungskonto(bank.Iban, bank.Bic, bank.BankName, bank.AccountHolder) : null;

        /// <summary>The letterhead; null while name or address of the issuer are missing.</summary>
        public Briefkopf? Briefkopf =>
            Stammdaten is { OfficialName: { } name, Street: { } strasse, PostalCode: { } plz, City: { } ort }
                ? new Briefkopf(name, Stammdaten.LegalForm, strasse, $"{plz} {ort}", Stammdaten.Phone, Stammdaten.Email, Stammdaten.Steuernummer, Stammdaten.Uid, Stammdaten.Finanzamt)
                : null;
    }

    private async Task<Grundlagen> GrundlagenAsync(CancellationToken cancellationToken, bool faelleVerfolgen = false)
    {
        var mandantId = MandantId;
        var stammdaten = await context.Set<MandantStammdaten>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == mandantId, cancellationToken);
        var einstellungen = (await context.Set<Rechnungseinstellungen>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == mandantId, cancellationToken))?.ToData()
            ?? Rechnungseinstellungen.Standard;
        var bank = einstellungen.BankkontoId is { } bankId
            ? await context.Set<Bankkonto>().AsNoTracking().SingleOrDefaultAsync(konto => konto.Id == bankId, cancellationToken)
            : null;
        var faelle = await (faelleVerfolgen ? context.Set<Vermittlungsfall>() : context.Set<Vermittlungsfall>().AsNoTracking()).ToDictionaryAsync(fall => fall.Id, cancellationToken);
        return new Grundlagen(
            stammdaten,
            einstellungen,
            new Nummernkreis(einstellungen.Nummernmuster ?? Nummernkreis.StandardMuster, einstellungen.Mindeststellen ?? Nummernkreis.StandardMindeststellen),
            bank,
            await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(partner => partner.Id, cancellationToken),
            await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken),
            faelle,
            await VermittlungsfallService.StornierteAsync(context, faelle.Values.Select(fall => fall.GutschriftBuchungId).OfType<Guid>(), cancellationToken));
    }

    /// <summary>A draft as it would be issued on <paramref name="datum"/>: its lines completed, its figures, what is missing.</summary>
    private sealed record Vorbereitung(
        RechnungData Daten,
        UmsatzsteuerStatus? Status,
        Jahresregelwerk? Regelwerk,
        Rechnungsbetraege? Betraege,
        IReadOnlyList<Pflichtangabe> Pflichtangaben);

    /// <param name="stand">The Kleinunternehmer counter of the year of the service, without this invoice; null: not checked.</param>
    /// <param name="grenzeBestaetigt">The person confirmed issuing without Umsatzsteuer although the limit is passed.</param>
    private static Vorbereitung Vorbereiten(RechnungData data, Grundlagen grundlagen, DateOnly datum, Guid rechnungId, KleinunternehmerStand? stand = null, bool grenzeBestaetigt = false)
    {
        // Taxed as the Mandant was taxed when it rendered the service (the end of the period), like the counter and the books.
        var status = Steuerprofil.ValidOn(grundlagen.Profile, data.LeistungBis ?? datum)?.Umsatzsteuer;
        var regelwerk = Regelwerke.Exists(datum.Year) ? Regelwerke.ForJahr(datum.Year) : null;
        var standardSchluessel = status is { } bekannt ? Rechnungssteuer.Standard(bekannt) : null;
        var positionen = (data.Positionen ?? [])
            .Select(position => Vervollstaendigen(position, grundlagen, standardSchluessel))
            .ToList();
        var vollstaendig = data with { Positionen = positionen };

        Rechnungsbetraege? betraege = regelwerk is null
            ? null
            : Rechnungsbetraege.Berechnen(positionen.Select(position => new RechnungsPositionWerte(
                position.Menge ?? 1m,
                position.Einzelpreis ?? 0m,
                position.Steuerschluessel is { } code && regelwerk.TryGetSteuerschluessel(code, out var key) ? key.RatePercent : 0m)));
        var brutto = betraege?.Brutto ?? positionen.Sum(position => Rechnungsbetraege.NettoAus(position.Menge ?? 1m, position.Einzelpreis ?? 0m));

        var stammdaten = grundlagen.Stammdaten;
        var partner = data.GeschaeftspartnerId is { } partnerId ? grundlagen.Partner.GetValueOrDefault(partnerId) : null;
        var befunde = Pflichtangaben.Pruefen(new RechnungsPruefung(
            regelwerk?.Rechnungen,
            status,
            new AusstellerAngaben(stammdaten?.OfficialName, stammdaten?.Street, stammdaten?.PostalCode, stammdaten?.City, stammdaten?.Uid, grundlagen.Bank is not null),
            partner is null ? null : new EmpfaengerAngaben(partner.Name, partner.Street, partner.PostalCode, partner.City, partner.Uid),
            data.LeistungBis,
            [.. positionen.Select(position => new PositionAngaben(position.Bezeichnung, position.Steuerschluessel, position.KategorieId is not null))],
            brutto)).ToList();

        // The cases: each with an order and a commission, not settled by anything else, of the customer of the invoice.
        for (var index = 0; index < positionen.Count; index++)
        {
            if (positionen[index].VermittlungsfallId is not { } fallId || !grundlagen.Faelle.TryGetValue(fallId, out var fall))
            {
                continue;
            }

            var feld = string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.vermittlungsfallId");
            var gutschrift = fall.GutschriftBuchungId is { } gutschriftId && !grundlagen.StornierteGutschriften.Contains(gutschriftId);
            var vergeben = gutschrift || (fall.RechnungId is { } andere && andere != rechnungId);
            if (vergeben || fall.Stand != VermittlungsfallStand.AuftragErteilt || fall.Provision.Betrag is null)
            {
                befunde.Add(new Pflichtangabe(PflichtangabeCode.FallNichtAbrechenbar, feld, Blockiert: true));
            }
            else if (fall.AuftraggeberId != data.GeschaeftspartnerId)
            {
                befunde.Add(new Pflichtangabe(PflichtangabeCode.FallAndererAuftraggeber, feld, Blockiert: true));
            }
        }

        if (status == UmsatzsteuerStatus.Kleinunternehmer && stand is not null)
        {
            befunde.AddRange(Pflichtangaben.Kleinunternehmergrenze(stand, brutto)
                .Select(befund => grenzeBestaetigt && Pflichtangaben.IstBestaetigbar(befund.Code) ? befund with { Blockiert = false } : befund));
        }

        return new Vorbereitung(vollstaendig, status, regelwerk, betraege, befunde);
    }

    /// <summary>A line with the defaults filled in, and a commission line with the figures of its case as they are now.</summary>
    private static RechnungPositionData Vervollstaendigen(RechnungPositionData position, Grundlagen grundlagen, string? standardSchluessel)
    {
        var mitStandard = position with
        {
            Steuerschluessel = Checker.Clean(position.Steuerschluessel) ?? standardSchluessel,
            KategorieId = position.KategorieId ?? grundlagen.Einstellungen.KategorieId,
        };
        return position.VermittlungsfallId is { } fallId && grundlagen.Faelle.TryGetValue(fallId, out var fall)
            ? Provisionszeile(mitStandard, fall)
            : mitStandard;
    }

    /// <summary>The line of a case: one commission at the amount of the case, with its order number, order sum and rate.</summary>
    private static RechnungPositionData Provisionszeile(RechnungPositionData position, Vermittlungsfall fall) =>
        position with
        {
            Bezeichnung = Checker.Clean(position.Bezeichnung) ?? Provisionstext(fall),
            Menge = 1m,
            Einheit = null,
            Einzelpreis = fall.Provision.Betrag ?? 0m,
            VermittlungsfallId = fall.Id,
            Auftragsnummer = fall.Auftragsnummer,
            Auftragssumme = fall.Auftragssumme,
            ProvisionssatzProzent = fall.ProvisionssatzProzent,
        };

    private static string Kuerzen(string text) => text.Length > Limits.Text ? text[..Limits.Text] : text;

    /// <summary>„Vermittlungsprovision PV-Anlage Musterhof (Erika Beispiel, Musterort)“, at most as long as a line may be.</summary>
    internal static string Provisionstext(Vermittlungsfall fall)
    {
        var bezug = string.Join(", ", new[] { fall.Endkunde, fall.EndkundeOrt }.OfType<string>());
        var text = $"Vermittlungsprovision {fall.Bezeichnung}{(bezug.Length > 0 ? $" ({bezug})" : string.Empty)}";
        return text.Length > Limits.Text ? text[..Limits.Text] : text;
    }

    /// <summary>The input as a draft: checked, its references found in the open Mandant, its case lines filled from the cases.</summary>
    private async Task<(RechnungData Data, List<FieldError> Errors)> EingabeAsync(
        Guid? partnerId,
        DateOnly? leistungVon,
        DateOnly? leistungBis,
        string? betreff,
        string? text,
        IReadOnlyList<RechnungPositionEingabe>? positionen,
        DateOnly? rechnungsdatum,
        DateOnly? faelligAm,
        bool auftragsangabenDrucken,
        CancellationToken cancellationToken)
    {
        var faelleIds = (positionen ?? []).OfType<RechnungPositionEingabe>().Select(position => position.VermittlungsfallId).OfType<Guid>().Distinct().ToList();
        var faelle = await context.Set<Vermittlungsfall>().AsNoTracking().Where(fall => faelleIds.Contains(fall.Id)).ToDictionaryAsync(fall => fall.Id, cancellationToken);
        var data = new RechnungData(
            partnerId,
            leistungVon,
            leistungBis,
            betreff,
            text,
            positionen is null
                ? null
                : [
                    .. positionen.Select(position => position is null
                        ? null!
                        : position.VermittlungsfallId is { } fallId && faelle.TryGetValue(fallId, out var fall)
                            ? Provisionszeile(new RechnungPositionData(position.Bezeichnung, null, null, null, position.Steuerschluessel, position.KategorieId, fallId), fall)
                            : new RechnungPositionData(position.Bezeichnung, position.Menge, position.Einheit, position.Einzelpreis, position.Steuerschluessel, position.KategorieId, position.VermittlungsfallId)),
                ],
            rechnungsdatum,
            faelligAm,
            auftragsangabenDrucken);
        var errors = Rechnung.Validate(data).ToList();
        if (errors.Count > 0)
        {
            return (data, errors);
        }

        foreach (var reference in Rechnung.References(data))
        {
            if (await context.FindAsync(reference.EntityType, [reference.Id], cancellationToken) is not Domain.Mandanten.IMandantOwned owned || owned.MandantId != MandantId)
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        var lines = data.Positionen ?? [];
        for (var index = 0; index < lines.Count; index++)
        {
            if (lines[index].VermittlungsfallId is { } fallId && !faelle.ContainsKey(fallId))
            {
                errors.Add(new FieldError(string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.vermittlungsfallId"), FieldErrorCode.UnknownReference));
            }
        }

        return (data, errors);
    }

    /// <summary>Settles the cases of the invoice with it; the field errors of those settled already.</summary>
    private static List<FieldError> Abrechnen(Rechnung rechnung, Grundlagen grundlagen)
    {
        var errors = new List<FieldError>();
        var positionen = rechnung.Positionen;
        for (var index = 0; index < positionen.Count; index++)
        {
            if (positionen[index].VermittlungsfallId is not { } fallId || !grundlagen.Faelle.TryGetValue(fallId, out var fall))
            {
                continue;
            }

            try
            {
                // A credit note cancelled since settles nothing: let go of it first.
                if (fall.GutschriftBuchungId is { } gutschrift && grundlagen.StornierteGutschriften.Contains(gutschrift))
                {
                    fall.GutschriftLoesen();
                }

                fall.AbrechnenMitRechnung(rechnung.Id);
            }
            catch (RuleViolationException)
            {
                errors.Add(new FieldError(string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.vermittlungsfallId"), FieldErrorCode.Duplicate));
            }
        }

        return errors;
    }

    /// <summary>The next number of the year: one above the highest running number taken in it.</summary>
    private async Task<RechnungNummer> NaechsteAsync(Nummernkreis kreis, int jahr, CancellationToken cancellationToken)
    {
        var vergeben = await context.Set<Rechnung>().IgnoreAutoIncludes()
            .Where(rechnung => rechnung.NummerJahr == jahr && rechnung.NummerLaufend != null)
            .Select(rechnung => rechnung.NummerLaufend!.Value)
            .ToListAsync(cancellationToken);
        var laufend = Nummernkreis.Naechste(vergeben);
        return new RechnungNummer(kreis.Formatieren(jahr, laufend), jahr, laufend);
    }

    /// <summary>The latest date of an invoice issued in the application with a running number of the year.</summary>
    private async Task<DateOnly?> LetztesDatumAsync(int jahr, CancellationToken cancellationToken) =>
        await context.Set<Rechnung>().IgnoreAutoIncludes()
            .Where(rechnung => rechnung.NummerJahr == jahr && rechnung.NummerLaufend != null && !rechnung.Uebernommen)
            .MaxAsync(rechnung => rechnung.Rechnungsdatum, cancellationToken);

    private List<FieldError> Datumsfehler(DateOnly datum, DateOnly? faelligAm)
    {
        var errors = new Checker().Day("rechnungsdatum", datum, required: true).Day("faelligAm", faelligAm, required: false).Errors.ToList();
        if (datum > Heute)
        {
            // An invoice is issued on its day, never in advance.
            errors.Add(new FieldError("rechnungsdatum", FieldErrorCode.OutOfRange));
        }

        if (faelligAm is { } faellig && faellig < datum)
        {
            errors.Add(new FieldError("faelligAm", FieldErrorCode.Inconsistent));
        }

        return errors;
    }

    private static List<Pflichtangabe> AusstellerBefunde(Grundlagen grundlagen) =>
    [
        .. Pflichtangaben.Pruefen(new RechnungsPruefung(
                null,
                UmsatzsteuerStatus.Kleinunternehmer,
                new AusstellerAngaben(grundlagen.Stammdaten?.OfficialName, grundlagen.Stammdaten?.Street, grundlagen.Stammdaten?.PostalCode, grundlagen.Stammdaten?.City, null, true),
                null,
                null,
                [],
                0m))
            .Where(befund => befund.Code is PflichtangabeCode.AusstellerName or PflichtangabeCode.AusstellerAnschrift),
    ];

    private static RechnungEmpfaenger Empfaenger(Geschaeftspartner partner) =>
        new(partner.Name, partner.AddressAddition, partner.Street, partner.PostalCode, partner.City, partner.Country, partner.Uid);

    /// <summary>The due day issuing takes: the one given (or stored with the draft), else the day plus the payment term of the settings.</summary>
    private static DateOnly Faelligkeit(DateOnly? faelligAm, DateOnly datum, Grundlagen grundlagen) =>
        faelligAm ?? datum.AddDays(grundlagen.Einstellungen.ZahlungszielTage ?? Rechnungseinstellungen.StandardZahlungszielTage);

    /// <summary>The note on the exemption a Kleinunternehmer's invoice prints, as the rule set of its year words it; null otherwise.</summary>
    private static string? Befreiungshinweis(Vorbereitung vorbereitung) =>
        vorbereitung.Status == UmsatzsteuerStatus.Kleinunternehmer
            ? (vorbereitung.Regelwerk!.Rechnungen.Kleinunternehmer ?? throw new InvalidOperationException("The check refuses a Kleinunternehmer invoice in a year without the rule.")).Befreiungshinweis
            : null;

    /// <summary>How a draft prints when it is issued: the content of its PDF, and what issuing fixes with it besides.</summary>
    private sealed record Druckfassung(RechnungPdfDaten Pdf, RechnungEmpfaenger Empfaenger, UmsatzsteuerStatus Status, string? Befreiungshinweis);

    /// <summary>
    /// The PDF of a draft issued on <paramref name="datum"/> with <paramref name="nummer"/>, from its prepared lines
    /// (<see cref="Vorbereiten"/>, without blocking findings). The one place that builds it, for issuing and for the preview
    /// alike, so that the preview shows exactly what issuing stores.
    /// </summary>
    private static Druckfassung Drucken(Guid rechnungId, Vorbereitung vorbereitung, Grundlagen grundlagen, string nummer, DateOnly datum, DateOnly faellig, DateTimeOffset erstellt, bool vorschau)
    {
        var daten = vorbereitung.Daten;
        var empfaenger = Empfaenger(grundlagen.Partner[daten.GeschaeftspartnerId!.Value]);
        var status = vorbereitung.Status!.Value;
        var hinweis = Befreiungshinweis(vorbereitung);
        var pdf = new RechnungPdfDaten(
            rechnungId,
            RechnungArt.Rechnung,
            nummer,
            datum,
            daten.LeistungVon,
            daten.LeistungBis!.Value,
            faellig,
            daten.Betreff,
            daten.Text,
            grundlagen.Einstellungen.Schlusstext,
            grundlagen.Briefkopf!,
            empfaenger,
            status,
            hinweis,
            PdfPositionen(daten.Positionen!),
            vorbereitung.Betraege!,
            grundlagen.Konto,
            null,
            null,
            erstellt,
            daten.AuftragsangabenDrucken,
            vorschau);
        return new Druckfassung(pdf, empfaenger, status, hinweis);
    }

    private static List<RechnungPdfPosition> PdfPositionen(IReadOnlyList<RechnungPositionData> positionen) =>
    [
        .. positionen.Select((position, index) => new RechnungPdfPosition(
            index + 1,
            position.Bezeichnung ?? string.Empty,
            position.Menge ?? 1m,
            position.Einheit,
            position.Einzelpreis ?? 0m,
            position.Auftragsnummer,
            position.Auftragssumme,
            position.ProvisionssatzProzent,
            ProvisionVonHand(position))),
    ];

    /// <summary>
    /// A commission line whose amount is not order sum × rate (set by hand, or without the two figures): the invoice and its
    /// PDF then do not show the equation, which would be untrue.
    /// </summary>
    private static bool ProvisionVonHand(RechnungPositionData position) =>
        (position.VermittlungsfallId is not null || position.Auftragssumme is not null || position.ProvisionssatzProzent is not null)
        && Domain.Vermittlung.Provision.VonHand(position.Auftragssumme, position.ProvisionssatzProzent, (position.Menge ?? 1m) * (position.Einzelpreis ?? 0m));

    /// <summary>The Einnahme of an invoice: its number as Belegnummer, its date, the end of the service period, one line per invoice line.</summary>
    /// <remarks>
    /// A commission line goes into the books as „Vermittlungsprovision <project>, Auftrag <number>“: the name and place of the
    /// end customer stay on the invoice and its PDF and never reach the Buchungsliste, the Einnahmen-Ausgaben-Rechnung or the
    /// exports.
    /// </remarks>
    private static BuchungEingabe BuchungFor(RechnungData data, Rechnungsbetraege betraege, string nummer, DateOnly datum, DateOnly? bezahltAm, Zahlungsweg zahlungsweg, Grundlagen grundlagen, Herkunft herkunft = Herkunft.Manuell)
    {
        var positionen = data.Positionen!;
        string? Buchungstext(RechnungPositionData position) =>
            position.VermittlungsfallId is { } fallId && grundlagen.Faelle.TryGetValue(fallId, out var fall)
                ? Kuerzen($"Vermittlungsprovision {fall.Bezeichnung}{(fall.Auftragsnummer is { } auftrag ? $", Auftrag {auftrag}" : string.Empty)}")
                : position.Bezeichnung;
        return new BuchungEingabe(
            BuchungArt.Einnahme,
            data.GeschaeftspartnerId,
            nummer,
            datum,
            data.LeistungBis,
            bezahltAm,
            zahlungsweg,
            null,
            null,
            [
                .. positionen.Select((position, index) => new BuchungPositionData(
                    Buchungstext(position),
                    position.KategorieId,
                    position.Steuerschluessel,
                    betraege.Positionen[index].Netto,
                    betraege.Positionen[index].Umsatzsteuer,
                    betraege.Positionen[index].Brutto,
                    null)),
            ],
            herkunft);
    }

    /// <summary>Stores the PDF as the Beleg of the Buchung; null when it did not end up there.</summary>
    private async Task<Guid?> AblegenAsync(byte[] pdf, string dateiname, Guid buchungId, CancellationToken cancellationToken)
    {
        await using var content = new MemoryStream(pdf, writable: false);
        var upload = await belege.ErzeugtAblegenAsync(content, dateiname, buchungId, cancellationToken);
        return upload is { Duplicate: false, Beleg: { } beleg } && beleg.BuchungId == buchungId ? beleg.Id : null;
    }

    /// <summary>Saves; the refusal when someone else changed the invoice or a case at the same moment, or a number was taken.</summary>
    private async Task<RechnungResult<RechnungView>?> SpeichernAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return RechnungResult<RechnungView>.Failed(RechnungFailure.NummerVergeben);
        }
    }

    /// <summary>The signed-in person issues: no invoice, and so no Buchung, without a person.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("An invoice is issued by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }

    // --- Views ------------------------------------------------------------------------------------------------------------

    /// <param name="datum">The invoice date a draft is shown for: its findings, figures and number as if issued that day; today without it.</param>
    private async Task<List<RechnungView>> ViewsAsync(IReadOnlyList<Rechnung> rechnungen, CancellationToken cancellationToken, DateOnly? datum = null)
    {
        if (rechnungen.Count == 0)
        {
            return [];
        }

        var grundlagen = await GrundlagenAsync(cancellationToken);
        var heute = Heute;
        var ids = rechnungen.Select(rechnung => rechnung.Id).ToList();
        var verweisIds = rechnungen.SelectMany(rechnung => new[] { rechnung.StornoVonId, rechnung.KorrekturVonId }).OfType<Guid>().ToList();
        var andere = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => verweisIds.Contains(rechnung.Id) || (rechnung.StornoVonId != null && ids.Contains(rechnung.StornoVonId.Value)))
            .Select(rechnung => new { rechnung.Id, rechnung.Art, rechnung.Nummer, rechnung.Rechnungsdatum, rechnung.StornoVonId, rechnung.BezahltAm })
            .ToListAsync(cancellationToken);
        var verweise = andere.ToDictionary(rechnung => rechnung.Id, rechnung => new RechnungVerweis(rechnung.Id, rechnung.Art, rechnung.Nummer, rechnung.Rechnungsdatum));
        var storniertDurch = andere.Where(rechnung => rechnung.StornoVonId is not null).ToDictionary(rechnung => rechnung.StornoVonId!.Value, rechnung => verweise[rechnung.Id]);

        var userIds = rechnungen.Select(rechnung => rechnung.AusgestelltVon).OfType<Guid>().Distinct().ToList();
        var namen = await context.Users.AsNoTracking().Where(user => userIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

        // What the books say about the Buchung: in a reported period without being in its report (shown as a difference until a
        // Berichtigung contains it), and whether the payment can be taken back – while its year is open, reported or not.
        var buchungIds = rechnungen.Select(rechnung => rechnung.BuchungId).OfType<Guid>().ToList();
        var zusatz = new Zusatz([], [], [], []);
        if (buchungIds.Count > 0)
        {
            var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
            var gebucht = await context.Set<Buchung>().AsNoTracking().Where(buchung => buchungIds.Contains(buchung.Id)).ToListAsync(cancellationToken);
            foreach (var view in await BuchungViews.ToViewsAsync(context, gebucht, perioden, cancellationToken))
            {
                if (view.Status == BuchungStatus.Geprueft && view.GemeldetIn is { } zeitraum)
                {
                    zusatz.Nachtrag[view.Id] = zeitraum;
                }

                var festgeschrieben = view.Status == BuchungStatus.Festgeschrieben || view.AbgeschlossenIn is not null;
                if (view.Status is BuchungStatus.Geprueft or BuchungStatus.Gemeldet && !festgeschrieben)
                {
                    zusatz.ZahlungAenderbar.Add(view.Id);
                }

                // Gemeldet and BisZurBerichtigung are no longer given (docs/AENDERN-STATT-STORNO.md); the values stay stable.
                zusatz.Ruecknahme[view.Id] = festgeschrieben ? ZahlungRuecknahme.Festgeschrieben
                    : zusatz.ZahlungAenderbar.Contains(view.Id) ? ZahlungRuecknahme.Moeglich
                    : ZahlungRuecknahme.Gemeldet;
            }
        }

        // A Stornorechnung settled by carrying its original's payment over to the correction: that correction, by original.
        var stornoOriginale = rechnungen.Where(rechnung => rechnung.Art == RechnungArt.Stornorechnung).Select(rechnung => rechnung.StornoVonId).OfType<Guid>().ToList();
        if (stornoOriginale.Count > 0)
        {
            foreach (var korrektur in await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(rechnung => rechnung.ZahlungUebertragen && rechnung.KorrekturVonId != null && stornoOriginale.Contains(rechnung.KorrekturVonId.Value))
                .Select(rechnung => new { rechnung.Id, rechnung.Art, rechnung.Nummer, rechnung.Rechnungsdatum, Original = rechnung.KorrekturVonId!.Value })
                .ToListAsync(cancellationToken))
            {
                zusatz.UebertragenAuf[korrektur.Original] = new RechnungVerweis(korrektur.Id, korrektur.Art, korrektur.Nummer, korrektur.Rechnungsdatum);
            }
        }

        // A correction of a paid invoice whose money was not paid back: the payment can be carried over to it.
        var korrekturVon = rechnungen.Where(rechnung => rechnung.IsEntwurf).Select(rechnung => rechnung.KorrekturVonId).OfType<Guid>().ToList();
        if (korrekturVon.Count > 0)
        {
            var bezahlt = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(original => korrekturVon.Contains(original.Id) && original.BezahltAm != null)
                .Select(original => original.Id)
                .ToListAsync(cancellationToken);
            var offen = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(storno => storno.StornoVonId != null && bezahlt.Contains(storno.StornoVonId.Value) && storno.Status == RechnungStatus.Ausgestellt)
                .Select(storno => storno.StornoVonId!.Value)
                .ToListAsync(cancellationToken);
            zusatz.Uebertragbar.UnionWith(offen);
        }

        // A draft is shown for its day: the date asked for, else the one stored with it, else today.
        DateOnly Stichtag(Rechnung rechnung) => datum ?? rechnung.Rechnungsdatum ?? heute;
        var entwuerfe = rechnungen.Where(rechnung => rechnung.IsEntwurf).ToList();

        // The Kleinunternehmer counter of each year a draft's service falls into, for its hints.
        foreach (var jahr in entwuerfe.Select(rechnung => (rechnung.LeistungBis ?? Stichtag(rechnung)).Year).Distinct().Where(jahr => jahr is >= 2000 and <= 2100))
        {
            zusatz.Staende[jahr] = await StandAsync(jahr, cancellationToken);
        }

        foreach (var jahr in entwuerfe.Select(rechnung => Stichtag(rechnung).Year).Distinct().Where(jahr => jahr is >= 2000 and <= 2100))
        {
            zusatz.Nummern[jahr] = (await NaechsteAsync(grundlagen.Nummernkreis, jahr, cancellationToken)).Text;
        }

        // A PDF laid later to the Buchung of a taken-over invoice.
        var ohneEigenesPdf = rechnungen.Where(rechnung => rechnung.BelegId is null && rechnung.BuchungId is not null).Select(rechnung => rechnung.BuchungId!.Value).ToList();
        if (ohneEigenesPdf.Count > 0)
        {
            zusatz.MitPdf.UnionWith(await context.Set<Beleg>().AsNoTracking()
                .Where(beleg => beleg.BuchungId != null && ohneEigenesPdf.Contains(beleg.BuchungId.Value))
                .Select(beleg => beleg.BuchungId!.Value)
                .ToListAsync(cancellationToken));
        }

        // A Stornorechnung whose paid original's money is neither paid back nor carried over.
        zusatz.OriginalBezahlt.UnionWith(andere.Where(rechnung => rechnung.BezahltAm is not null).Select(rechnung => rechnung.Id));

        return [.. rechnungen.Select(rechnung => View(rechnung, grundlagen, heute, Stichtag(rechnung), verweise, storniertDurch, namen, zusatz))];
    }

    /// <summary>
    /// What a view needs besides the invoice: Nachträge and changeable payments by Buchung, correctable originals, counters and
    /// next numbers by year, Buchungen with a PDF laid later, paid originals.
    /// </summary>
    private sealed record Zusatz(
        Dictionary<Guid, string> Nachtrag,
        HashSet<Guid> ZahlungAenderbar,
        HashSet<Guid> Uebertragbar,
        Dictionary<int, KleinunternehmerStand?> Staende)
    {
        public Dictionary<int, string> Nummern { get; } = [];

        public HashSet<Guid> MitPdf { get; } = [];

        public HashSet<Guid> OriginalBezahlt { get; } = [];

        /// <summary>Whether and why the payment can be taken back, by Buchung.</summary>
        public Dictionary<Guid, ZahlungRuecknahme> Ruecknahme { get; } = [];

        /// <summary>The correction that took over the payment, by the original it corrects.</summary>
        public Dictionary<Guid, RechnungVerweis> UebertragenAuf { get; } = [];
    }

    private static RechnungView View(
        Rechnung rechnung,
        Grundlagen grundlagen,
        DateOnly heute,
        DateOnly stichtag,
        Dictionary<Guid, RechnungVerweis> verweise,
        Dictionary<Guid, RechnungVerweis> storniertDurch,
        Dictionary<Guid, string> namen,
        Zusatz zusatz)
    {
        var partner = rechnung.GeschaeftspartnerId is { } partnerId ? grundlagen.Partner.GetValueOrDefault(partnerId) : null;
        RechnungEmpfaengerView empfaenger;
        IReadOnlyList<RechnungPositionData> daten;
        Rechnungsbetraege? betraege;
        IReadOnlyList<PflichtangabeView> befunde = [];
        var status = rechnung.Umsatzsteuer;
        var befreiungshinweis = rechnung.Befreiungshinweis;
        if (rechnung.IsEntwurf)
        {
            var vorbereitung = Vorbereiten(rechnung.ToData(), grundlagen, stichtag, rechnung.Id, zusatz.Staende.GetValueOrDefault((rechnung.LeistungBis ?? stichtag).Year));
            daten = vorbereitung.Daten.Positionen ?? [];
            betraege = vorbereitung.Betraege;
            befunde = [.. vorbereitung.Pflichtangaben.Select(PflichtangabeTexte.View)];
            status = vorbereitung.Status;

            // The note a Kleinunternehmer's invoice would carry if issued on that day, so that the form shows it as it will print.
            befreiungshinweis = status == UmsatzsteuerStatus.Kleinunternehmer ? vorbereitung.Regelwerk?.Rechnungen.Kleinunternehmer?.Befreiungshinweis : null;
            empfaenger = new RechnungEmpfaengerView(partner?.Id, partner?.Name, partner?.AddressAddition, partner?.Street, partner?.PostalCode, partner?.City, partner?.Country, partner?.Uid);
        }
        else
        {
            daten = [.. rechnung.Positionen.Select(position => position.ToData())];
            betraege = rechnung.Betraege();
            empfaenger = new RechnungEmpfaengerView(rechnung.GeschaeftspartnerId, rechnung.EmpfaengerName, rechnung.EmpfaengerZusatz, rechnung.EmpfaengerStrasse, rechnung.EmpfaengerPlz, rechnung.EmpfaengerOrt, rechnung.EmpfaengerLand, rechnung.EmpfaengerUid);
        }

        var positionen = daten.Select((position, index) =>
        {
            var betrag = betraege?.Positionen[index];
            var fall = position.VermittlungsfallId is { } fallId ? grundlagen.Faelle.GetValueOrDefault(fallId) : null;
            return new RechnungPositionView(
                index + 1,
                position.Bezeichnung,
                position.Menge ?? 1m,
                position.Einheit,
                position.Einzelpreis ?? 0m,
                position.Steuerschluessel,
                position.KategorieId,
                position.KategorieId is { } kategorieId ? grundlagen.Kategorien.GetValueOrDefault(kategorieId)?.Name : null,
                position.VermittlungsfallId,
                fall?.Bezeichnung,
                position.Auftragsnummer,
                position.Auftragssumme,
                position.ProvisionssatzProzent,
                betrag?.Netto ?? Rechnungsbetraege.NettoAus(position.Menge ?? 1m, position.Einzelpreis ?? 0m),
                betrag?.SteuersatzProzent,
                betrag?.Umsatzsteuer,
                betrag?.Brutto,
                ProvisionVonHand(position));
        }).ToList();

        var offen = rechnung.Art == RechnungArt.Rechnung && rechnung.Status == RechnungStatus.Ausgestellt;
        int? ueberfaellig = offen && rechnung.FaelligAm is { } faellig && heute > faellig ? heute.DayNumber - faellig.DayNumber : null;
        return new RechnungView(
            rechnung.Id,
            rechnung.Art,
            rechnung.Status,
            rechnung.Nummer,
            rechnung.Rechnungsdatum,
            rechnung.LeistungVon,
            rechnung.LeistungBis,
            rechnung.Betreff,
            rechnung.Text,
            empfaenger,
            status,
            befreiungshinweis,
            positionen,
            [.. (betraege?.JeSteuersatz ?? []).Select(satz => new RechnungSteuersatzView(satz.SteuersatzProzent, satz.Netto, satz.Umsatzsteuer, satz.Brutto))],
            positionen.Sum(position => position.Netto),
            betraege?.Umsatzsteuer,
            betraege?.Brutto,
            rechnung.FaelligAm,
            ueberfaellig,
            rechnung.BezahltAm,
            rechnung.Zahlungsweg,
            rechnung.LetzteErinnerungAm,
            rechnung.Uebernommen,
            rechnung.BuchungId,
            rechnung.BelegId,
            rechnung.StornoVonId is { } stornoVon ? verweise.GetValueOrDefault(stornoVon) : null,
            storniertDurch.GetValueOrDefault(rechnung.Id),
            rechnung.KorrekturVonId is { } korrekturVon ? verweise.GetValueOrDefault(korrekturVon) : null,
            befunde,
            rechnung.IsEntwurf ? zusatz.Nummern.GetValueOrDefault(stichtag.Year) : null,
            rechnung.AusgestelltAm,
            rechnung.AusgestelltVon is { } von ? namen.GetValueOrDefault(von) : null,
            rechnung.Status == RechnungStatus.Bezahlt && rechnung.BuchungId is { } buchungId && zusatz.ZahlungAenderbar.Contains(buchungId),
            rechnung.Version,
            rechnung.BuchungId is { } nachtragId ? zusatz.Nachtrag.GetValueOrDefault(nachtragId) : null,
            rechnung.KorrekturVonId is { } originalId && zusatz.Uebertragbar.Contains(originalId),
            !rechnung.IsEntwurf && (rechnung.BelegId is not null || (rechnung.BuchungId is { } pdfBuchung && zusatz.MitPdf.Contains(pdfBuchung))),
            rechnung is { Art: RechnungArt.Stornorechnung, Status: RechnungStatus.Ausgestellt, StornoVonId: { } bezahltesOriginal } && zusatz.OriginalBezahlt.Contains(bezahltesOriginal),
            rechnung.IsEntwurf ? Faelligkeit(rechnung.FaelligAm, stichtag, grundlagen) : null,
            rechnung is { Art: RechnungArt.Stornorechnung, StornoVonId: { } original } ? zusatz.UebertragenAuf.GetValueOrDefault(original) : null,
            rechnung is { ZahlungUebertragen: true, KorrekturVonId: { } korrigiert } ? verweise.GetValueOrDefault(korrigiert) : null,
            rechnung.Status == RechnungStatus.Bezahlt && rechnung.BuchungId is { } bezahlteBuchung ? zusatz.Ruecknahme.GetValueOrDefault(bezahlteBuchung, ZahlungRuecknahme.Gemeldet) : null,
            rechnung.AuftragsangabenDrucken);
    }
}
