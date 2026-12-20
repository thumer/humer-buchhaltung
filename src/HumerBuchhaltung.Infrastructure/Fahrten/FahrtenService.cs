using System.Data;
using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Fahrten;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Fahrten;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself. The Kilometergeld is never
/// stored per trip: it is calculated from the trips of the year by <see cref="Fahrtenliste"/> with the
/// rule set of that year, every time, so that a corrected rule set needs no repair of data.
/// </para>
/// <para>
/// The transfer creates its Buchung through <see cref="IBuchungService"/> with all the rules of the
/// books (Kategorie, Steuerschlüssel, reported periods, duplicates), and stores the transfer in the
/// same database transaction: either both are there or neither. The transaction is serializable, so
/// that no trip of the year can be added between reading the trips and storing their sum. In the same
/// transaction the Fahrtenliste is stored as a PDF through <see cref="IBelegService"/> and laid to the
/// Buchung as its Beleg: the trips are what proves the Kilometergeld. If anything fails, nothing of it
/// stays – except the file in the document store, which is never deleted and without its row is seen by
/// nobody (as with every upload). Taking back lays the PDF off the Buchung and discards it; it stays
/// with its file among the discarded Belege.
/// </para>
/// </remarks>
internal sealed class FahrtenService(AppDbContext context, MandantScope scope, IBuchungService buchungen, IBelegService belege, IActorProvider actors, TimeProvider time) : IFahrtenService
{
    /// <summary>The Steuerschlüssel of the Buchung: Kilometergeld carries no Umsatzsteuer.</summary>
    public const string OhneVorsteuer = "VSt0";

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<FahrtenResult<FahrtenJahr>?> GetJahrAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        return Regelwerke.Exists(jahr)
            ? FahrtenResult<FahrtenJahr>.Ok(await JahrAsync(jahr, cancellationToken))
            : FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.KeinRegelwerk, jahr);
    }

    public async Task<FahrtenResult<FahrtView>> CreateAsync(FahrtEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var (data, errors) = await PrepareAsync(eingabe, cancellationToken);
        if (errors.Count > 0)
        {
            return FahrtenResult<FahrtView>.Invalid(errors);
        }

        var jahr = data.Datum!.Value.Year;
        if (await IsAbgeschlossenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.JahrAbgeschlossen, jahr);
        }

        if (await IsUebernommenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Uebernommen, jahr);
        }

        var fahrt = Fahrt.Create(Guid.CreateVersion7(), mandantId, data, time.GetUtcNow());
        context.Add(fahrt);
        await context.SaveChangesAsync(cancellationToken);
        return FahrtenResult<FahrtView>.Ok(await ViewAsync(fahrt, cancellationToken));
    }

    public async Task<FahrtenResult<FahrtView>> UpdateAsync(Guid id, FahrtEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var fahrt = await context.Set<Fahrt>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (fahrt is null)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.NotFound);
        }

        if (eingabe.Version is not { } version)
        {
            return FahrtenResult<FahrtView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        if (await IsAbgeschlossenAsync(fahrt.Jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.JahrAbgeschlossen, fahrt.Jahr);
        }

        if (await IsUebernommenAsync(fahrt.Jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Uebernommen, fahrt.Jahr);
        }

        if (version != fahrt.Version)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Stale);
        }

        var (data, errors) = await PrepareAsync(eingabe, cancellationToken);
        if (errors.Count > 0)
        {
            return FahrtenResult<FahrtView>.Invalid(errors);
        }

        // Nor into a year that is closed or taken over.
        var jahr = data.Datum!.Value.Year;
        if (jahr != fahrt.Jahr && await IsAbgeschlossenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.JahrAbgeschlossen, jahr);
        }

        if (jahr != fahrt.Jahr && await IsUebernommenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Uebernommen, jahr);
        }

        context.Entry(fahrt).Property(entity => entity.Version).OriginalValue = version;
        fahrt.Change(data);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Stale);
        }

        return FahrtenResult<FahrtView>.Ok(await ViewAsync(fahrt, cancellationToken));
    }

    public async Task<FahrtenResult<FahrtView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var fahrt = await context.Set<Fahrt>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (fahrt is null)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.NotFound);
        }

        if (await IsAbgeschlossenAsync(fahrt.Jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.JahrAbgeschlossen, fahrt.Jahr);
        }

        if (await IsUebernommenAsync(fahrt.Jahr, cancellationToken))
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Uebernommen, fahrt.Jahr);
        }

        if (version is { } expected && expected != fahrt.Version)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Stale);
        }

        var view = await ViewAsync(fahrt, cancellationToken);
        if (version is { } original)
        {
            context.Entry(fahrt).Property(entity => entity.Version).OriginalValue = original;
        }

        context.Remove(fahrt);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return FahrtenResult<FahrtView>.Failed(FahrtenFailure.Stale);
        }

        return FahrtenResult<FahrtView>.Ok(view);
    }

    public async Task<FahrtenResult<FahrtenJahr>> UebernehmenAsync(int jahr, FahrtenUebernahmeEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return FahrtenResult<FahrtenJahr>.Invalid([new FieldError("jahr", FieldErrorCode.InvalidYear)]);
        }

        if (!Regelwerke.Exists(jahr))
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.KeinRegelwerk, jahr);
        }

        if (await IsAbgeschlossenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.JahrAbgeschlossen, jahr);
        }

        if (await IsUebernommenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.Uebernommen, jahr);
        }

        var reisekategorien = await ReisekategorienAsync(jahr, cancellationToken);
        if (reisekategorien.Count == 0)
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.KeineReisekategorie, jahr);
        }

        var errors = new List<FieldError>();
        var kategorieId = eingabe.KategorieId ?? (reisekategorien.Count == 1 ? reisekategorien[0].Id : null);
        if (kategorieId is null)
        {
            errors.Add(new FieldError("kategorieId", FieldErrorCode.Required));
        }
        else if (reisekategorien.All(kategorie => kategorie.Id != kategorieId))
        {
            errors.Add(new FieldError("kategorieId", FieldErrorCode.NotInRegelwerk));
        }

        if (eingabe.GeschaeftspartnerId is null)
        {
            errors.Add(new FieldError("geschaeftspartnerId", FieldErrorCode.Required));
        }

        var datum = eingabe.Datum ?? new DateOnly(jahr, 12, 31);
        if (datum.Year != jahr)
        {
            errors.Add(new FieldError("datum", FieldErrorCode.OutOfRange));
        }

        if (errors.Count > 0)
        {
            return FahrtenResult<FahrtenJahr>.Invalid(errors);
        }

        var confirmation = Confirm();
        var refused = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => TransferAsync(jahr, mandantId, eingabe.GeschaeftspartnerId!.Value, kategorieId!.Value, datum, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        return refused ?? FahrtenResult<FahrtenJahr>.Ok(await JahrAsync(jahr, cancellationToken));
    }

    /// <summary>Buchung, transfer and the PDF of the Fahrtenliste in one serializable transaction; returns the refusal, or null when all are stored.</summary>
    private async Task<FahrtenResult<FahrtenJahr>?> TransferAsync(
        int jahr,
        Guid mandantId,
        Guid partnerId,
        Guid kategorieId,
        DateOnly datum,
        Confirmation confirmation,
        CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        // Read inside the transaction: the range stays locked until the transfer is stored.
        var auswertung = await AuswertungAsync(jahr, cancellationToken);
        if (auswertung.Summe.Anzahl == 0)
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.KeineFahrten, jahr);
        }

        // After a transfer released by a Storno, the new Buchung gets its own number, for example 'Fahrtenliste 2026 (2)'.
        var belegnummer = await Buchhaltung.Jahresuebernahmen.BelegnummerAsync(context, FahrtenJahresuebernahme.Belegnummer(jahr), cancellationToken);
        var buchung = await buchungen.CreateAsync(BuchungFor(auswertung, belegnummer, partnerId, kategorieId, datum), cancellationToken);
        if (buchung.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return FahrtenResult<FahrtenJahr>.Refused(buchung);
        }

        context.Add(FahrtenJahresuebernahme.Create(Guid.CreateVersion7(), mandantId, auswertung, buchung.Value.Id, confirmation));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Someone else took the year over a moment earlier; their Buchung counts, this one goes.
            await transaction.RollbackAsync(cancellationToken);
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.Uebernommen, jahr);
        }

        if (!await AnhangAblegenAsync(jahr, buchung.Value, auswertung, confirmation, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.Anhang, jahr);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Stores the Fahrtenliste of the year as a PDF and lays it to the Buchung of the transfer as its
    /// Beleg. False when the store refused it or it did not end up at that Buchung.
    /// </summary>
    internal async Task<bool> AnhangAblegenAsync(int jahr, BuchungView buchung, FahrtenAuswertung auswertung, Confirmation confirmation, CancellationToken cancellationToken)
    {
        var (views, _) = await ViewsAsync(jahr, cancellationToken);
        var mandant = await context.Mandanten.AsNoTracking().Where(entry => entry.Id == MandantId).Select(entry => entry.Name).SingleAsync(cancellationToken);
        var von = await context.Users.AsNoTracking().Where(user => user.Id == confirmation.UserId).Select(user => user.DisplayName).FirstOrDefaultAsync(cancellationToken);
        var pdf = FahrtenlisteAnhangPdf.Render(new FahrtenlisteAnhangDaten(
            mandant,
            jahr,
            views,
            Summen(auswertung.Summe),
            Saetze(auswertung.Saetze),
            buchung.Id,
            buchung.Belegnummer,
            buchung.Belegdatum,
            buchung.PartnerName,
            buchung.Positionen.FirstOrDefault()?.KategorieName ?? string.Empty,
            confirmation.At,
            string.IsNullOrWhiteSpace(von) ? "unbekannt" : von));
        await using var content = new MemoryStream(pdf, writable: false);
        var upload = await belege.ErzeugtAblegenAsync(content, FahrtenlisteAnhangPdf.Dateiname(jahr), buchung.Id, cancellationToken);
        return upload.Beleg is { } beleg && beleg.BuchungId == buchung.Id;
    }

    /// <summary>
    /// For transfers stored before the Fahrtenliste became the Beleg of its Buchung: lays the PDF to every
    /// Buchung of a transfer of the open Mandant that has none yet, as the transfer then would have. The
    /// trips of a transferred year no longer change, so the PDF shows what was taken over. Returns how
    /// many were added. Used by the demo data; real books get it the same way should they need it.
    /// </summary>
    internal async Task<int> AnhaengeNachtragenAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var nachgetragen = 0;
        foreach (var uebernahme in await context.Set<FahrtenJahresuebernahme>().AsNoTracking().OrderBy(entry => entry.Jahr).ToListAsync(cancellationToken))
        {
            if ((await AnhaengeAsync(uebernahme.BuchungId, cancellationToken)).Count > 0
                || await buchungen.GetAsync(uebernahme.BuchungId, cancellationToken) is not { } buchung
                || !Regelwerke.Exists(uebernahme.Jahr))
            {
                continue;
            }

            var confirmation = new Confirmation(uebernahme.UebernommenVon, uebernahme.UebernommenAm);
            if (await AnhangAblegenAsync(uebernahme.Jahr, buchung, await AuswertungAsync(uebernahme.Jahr, cancellationToken), confirmation, cancellationToken))
            {
                nachgetragen++;
            }
        }

        return nachgetragen;
    }

    /// <summary>The Belege of the Buchung that are its PDF of the Fahrtenliste: written by the application for the transfer.</summary>
    private async Task<List<Guid>> AnhaengeAsync(Guid buchungId, CancellationToken cancellationToken)
    {
        return await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => beleg.BuchungId == buchungId && beleg.Herkunft == Herkunft.Erzeugt)
            .Select(beleg => beleg.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<FahrtenResult<FahrtenJahr>> UebernahmeZuruecknehmenAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (await IsAbgeschlossenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.JahrAbgeschlossen, jahr);
        }

        if (!await IsUebernommenAsync(jahr, cancellationToken))
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.NichtUebernommen, jahr);
        }

        var refused = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => UndoAsync(jahr, cancellationToken));
        context.ChangeTracker.Clear();
        return refused ?? FahrtenResult<FahrtenJahr>.Ok(await JahrAsync(jahr, cancellationToken));
    }

    /// <summary>
    /// Transfer and Buchung go in one transaction; returns the refusal, or null when both are gone (a reported Buchung too,
    /// while its year is open). A transfer whose Buchung was cancelled by a Storno is only released: Buchung, Storno and PDF
    /// stay as they are, the year is open again.
    /// </summary>
    private async Task<FahrtenResult<FahrtenJahr>?> UndoAsync(int jahr, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var uebernahme = await context.Set<FahrtenJahresuebernahme>().SingleOrDefaultAsync(entry => entry.Jahr == jahr, cancellationToken);
        if (uebernahme is null)
        {
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.NichtUebernommen, jahr);
        }

        var ruecknahme = Jahresuebernahme.Ruecknahme(await buchungen.GetAsync(uebernahme.BuchungId, cancellationToken));
        context.Remove(uebernahme);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back at the same moment elsewhere.
            await transaction.RollbackAsync(cancellationToken);
            return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.NichtUebernommen, jahr);
        }

        if (ruecknahme == UebernahmeRuecknahme.Freigeben)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        // The PDF no longer proves anything; it stays with its file among the discarded Belege. Belege a person laid to the
        // Buchung go back to the Belegprüfung.
        var anhaenge = await AnhaengeAsync(uebernahme.BuchungId, cancellationToken);
        foreach (var anhang in anhaenge)
        {
            var unlinked = await belege.UnlinkAsync(anhang, cancellationToken);
            var discarded = unlinked.Failure is null ? await belege.DiscardAsync(anhang, cancellationToken) : null;
            if (unlinked.Failure is not null || discarded?.Failure is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.Anhang, jahr);
            }
        }

        foreach (var weiterer in await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.BuchungId == uebernahme.BuchungId).Select(beleg => beleg.Id).ToListAsync(cancellationToken))
        {
            if ((await belege.UnlinkAsync(weiterer, cancellationToken)).Failure is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return FahrtenResult<FahrtenJahr>.Failed(FahrtenFailure.Anhang, jahr);
            }
        }

        // The books decide whether their Buchung can still be taken back: not once its year is closed.
        var buchung = await buchungen.DeleteAsync(uebernahme.BuchungId, null, cancellationToken);
        if (buchung.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return FahrtenResult<FahrtenJahr>.Refused(buchung);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>The input as a trip: from the route where it leaves things out, checked, with its references found in the open Mandant.</summary>
    private async Task<(FahrtData Data, List<FieldError> Errors)> PrepareAsync(FahrtEingabe eingabe, CancellationToken cancellationToken)
    {
        var data = new FahrtData(
            eingabe.Datum,
            eingabe.StreckeId,
            eingabe.Von,
            eingabe.Nach,
            eingabe.KmEinfach,
            eingabe.HinUndZurueck ?? false,
            eingabe.Zweck,
            eingabe.FahrerId,
            eingabe.Mitfahrer ?? 0,
            eingabe.MitfahrerNamen,
            eingabe.Note);
        var errors = new List<FieldError>();
        if (eingabe.StreckeId is { } streckeId)
        {
            var strecke = await context.Set<Strecke>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == streckeId, cancellationToken);
            if (strecke is null)
            {
                errors.Add(new FieldError("streckeId", FieldErrorCode.UnknownReference));
                return (data, errors);
            }

            data = Fahrt.MitStrecke(data, strecke, eingabe.HinUndZurueck is not null);
        }

        errors.AddRange(Fahrt.Validate(data));
        if (data.Datum is { } datum && datum.Year is >= 2000 and <= 2100 && !Regelwerke.Exists(datum.Year))
        {
            // Without the rates of the year the trip would have no Kilometergeld.
            errors.Add(new FieldError("datum", FieldErrorCode.NoRegelwerk));
        }

        if (data.FahrerId is { } fahrerId && !await context.Set<Person>().AnyAsync(person => person.Id == fahrerId, cancellationToken))
        {
            errors.Add(new FieldError("fahrerId", FieldErrorCode.UnknownReference));
        }

        return (data, errors);
    }

    /// <summary>A closed year (S1-14): its trips and their transfer stay as they are.</summary>
    private Task<bool> IsAbgeschlossenAsync(int jahr, CancellationToken cancellationToken) =>
        Jahresabschluss.Jahresabschluesse.IstAbgeschlossenAsync(context, jahr, cancellationToken);

    private Task<bool> IsUebernommenAsync(int jahr, CancellationToken cancellationToken) =>
        context.Set<FahrtenJahresuebernahme>().AnyAsync(entry => entry.Jahr == jahr, cancellationToken);

    /// <summary>The trips of the year in the order driven, then entered.</summary>
    private async Task<List<Fahrt>> FahrtenAsync(int jahr, CancellationToken cancellationToken)
    {
        var from = new DateOnly(jahr, 1, 1);
        var to = new DateOnly(jahr, 12, 31);
        return await context.Set<Fahrt>().AsNoTracking()
            .Where(fahrt => fahrt.Datum >= from && fahrt.Datum <= to)
            .OrderBy(fahrt => fahrt.Datum)
            .ThenBy(fahrt => fahrt.CreatedAt)
            .ThenBy(fahrt => fahrt.Id)
            .ToListAsync(cancellationToken);
    }

    private async Task<FahrtenAuswertung> AuswertungAsync(int jahr, CancellationToken cancellationToken) =>
        Fahrtenliste.Auswerten(jahr, Regelwerke.ForJahr(jahr).Kilometergeld, (await FahrtenAsync(jahr, cancellationToken)).Select(FahrtPosten.Of));

    /// <summary>A trip with its Kilometergeld, which depends on the whole year (the yearly limit).</summary>
    private async Task<FahrtView> ViewAsync(Fahrt fahrt, CancellationToken cancellationToken)
    {
        var (views, _) = await ViewsAsync(fahrt.Jahr, cancellationToken);
        return views.Find(view => view.Id == fahrt.Id) ?? throw new InvalidOperationException("The trip just saved is not in its year.");
    }

    private async Task<(List<FahrtView> Views, FahrtenAuswertung Auswertung)> ViewsAsync(int jahr, CancellationToken cancellationToken)
    {
        var fahrten = await FahrtenAsync(jahr, cancellationToken);
        var auswertung = Fahrtenliste.Auswerten(jahr, Regelwerke.ForJahr(jahr).Kilometergeld, fahrten.Select(FahrtPosten.Of));
        var ergebnisse = auswertung.Fahrten.ToDictionary(ergebnis => ergebnis.Id);
        var personen = await context.Set<Person>().AsNoTracking().ToDictionaryAsync(person => person.Id, cancellationToken);
        var strecken = await context.Set<Strecke>().AsNoTracking().ToDictionaryAsync(strecke => strecke.Id, strecke => strecke.Name, cancellationToken);
        var views = fahrten
            .Select(fahrt =>
            {
                var ergebnis = ergebnisse[fahrt.Id];
                return new FahrtView(
                    fahrt.Id,
                    fahrt.Datum,
                    fahrt.StreckeId,
                    fahrt.StreckeId is { } streckeId ? strecken.GetValueOrDefault(streckeId) : null,
                    fahrt.Von,
                    fahrt.Nach,
                    fahrt.KmEinfach,
                    fahrt.HinUndZurueck,
                    ergebnis.KmGefahren,
                    ergebnis.KmAngesetzt,
                    fahrt.Zweck,
                    fahrt.FahrerId,
                    personen.TryGetValue(fahrt.FahrerId, out var fahrer) ? fahrer.DisplayLabel : string.Empty,
                    fahrt.Mitfahrer,
                    fahrt.MitfahrerNamen,
                    fahrt.Note,
                    ergebnis.Betrag,
                    ergebnis.MitfahrerZuschlag,
                    fahrt.Version);
            })
            .ToList();
        return (views, auswertung);
    }

    private async Task<FahrtenJahr> JahrAsync(int jahr, CancellationToken cancellationToken)
    {
        var (views, auswertung) = await ViewsAsync(jahr, cancellationToken);
        var uebernahme = await context.Set<FahrtenJahresuebernahme>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Jahr == jahr, cancellationToken);
        var reisekategorien = await ReisekategorienAsync(jahr, cancellationToken);
        return new FahrtenJahr(
            jahr,
            Saetze(auswertung.Saetze),
            views,
            Summen(auswertung.Summe),
            uebernahme is null ? null : await UebernahmeViewAsync(uebernahme, cancellationToken),
            reisekategorien,
            await VorgeschlagenerPartnerAsync(jahr, reisekategorien, cancellationToken));
    }

    private async Task<FahrtenUebernahmeView> UebernahmeViewAsync(FahrtenJahresuebernahme uebernahme, CancellationToken cancellationToken)
    {
        var buchung = await buchungen.GetAsync(uebernahme.BuchungId, cancellationToken);
        var name = await context.Users.AsNoTracking()
            .Where(user => user.Id == uebernahme.UebernommenVon)
            .Select(user => user.DisplayName)
            .FirstOrDefaultAsync(cancellationToken);
        return new FahrtenUebernahmeView(
            uebernahme.UebernommenAm,
            name,
            uebernahme.BuchungId,
            buchung?.Belegnummer ?? FahrtenJahresuebernahme.Belegnummer(uebernahme.Jahr),
            buchung?.Belegdatum,
            Summen(uebernahme.Summe),
            new KilometergeldSaetze(uebernahme.RatePerKm, uebernahme.MitfahrerSurchargePerKm, uebernahme.MaxKmPerJahr),
            Jahresuebernahme.Ruecknahme(buchung) is UebernahmeRuecknahme.Zuruecknehmen or UebernahmeRuecknahme.Freigeben,
            Jahresuebernahme.Ruecknahme(buchung));
    }

    private async Task<List<Reisekategorie>> ReisekategorienAsync(int jahr, CancellationToken cancellationToken) =>
        [
            .. (await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken))
                .Where(kategorie => Fahrtenliste.IstReisekategorie(kategorie, jahr))
                .OrderBy(kategorie => kategorie.SortKey, StringComparer.CurrentCultureIgnoreCase)
                .Select(kategorie => new Reisekategorie(kategorie.Id, kategorie.Name)),
        ];

    /// <summary>
    /// The partner of this year's transfer, else of the latest earlier one, else the only partner whose
    /// usual Kategorie is a travel Kategorie of the year. Null when none of these says it.
    /// </summary>
    private async Task<Guid?> VorgeschlagenerPartnerAsync(int jahr, IReadOnlyList<Reisekategorie> reisekategorien, CancellationToken cancellationToken)
    {
        var letzte = await context.Set<FahrtenJahresuebernahme>().AsNoTracking()
            .Where(entry => entry.Jahr <= jahr)
            .OrderByDescending(entry => entry.Jahr)
            .Select(entry => (Guid?)entry.BuchungId)
            .FirstOrDefaultAsync(cancellationToken);
        if (letzte is { } buchungId)
        {
            var partner = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(buchung => buchung.Id == buchungId)
                .Select(buchung => (Guid?)buchung.GeschaeftspartnerId)
                .FirstOrDefaultAsync(cancellationToken);
            if (partner is not null)
            {
                return partner;
            }
        }

        var ids = reisekategorien.Select(kategorie => (Guid?)kategorie.Id).ToList();
        var passend = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(partner => ids.Contains(partner.DefaultKategorieId))
            .Select(partner => partner.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return passend.Count == 1 ? passend[0] : null;
    }

    /// <summary>One expense for the year: no Umsatzsteuer, paid privately by the partners, dated as chosen, its origin in Belegnummer and text.</summary>
    private static BuchungEingabe BuchungFor(FahrtenAuswertung auswertung, string belegnummer, Guid partnerId, Guid kategorieId, DateOnly datum)
    {
        var summe = auswertung.Summe;
        var saetze = auswertung.Saetze;
        var fahrten = summe.Anzahl == 1 ? "Fahrt" : "Fahrten";
        var begruendung = string.Create(
            Deutsch,
            $"Aus der Fahrtenliste {auswertung.Jahr:0} übernommen: {summe.Anzahl} {fahrten}, {summe.KmGefahren:#,##0.0} km, Kilometergeld {saetze.RatePerKm:0.00} € je km und {saetze.MitfahrerSurchargePerKm:0.00} € je Mitfahrer und km.");
        if (summe.KmUeberGrenze > 0)
        {
            begruendung += string.Create(Deutsch, $" Höchstens {saetze.MaxKmPerJahr:#,##0} km im Jahr: {summe.KmUeberGrenze:#,##0.0} km ohne Kilometergeld.");
        }

        return new BuchungEingabe(
            BuchungArt.Ausgabe,
            partnerId,
            belegnummer,
            datum,
            datum,
            datum,
            Zahlungsweg.PrivatAusgelegt,
            null,
            begruendung,
            [new BuchungPositionData($"Kilometergeld laut Fahrtenliste {auswertung.Jahr.ToString(CultureInfo.InvariantCulture)}", kategorieId, OhneVorsteuer, summe.Betrag, 0m, summe.Betrag, null)],
            Herkunft.Manuell);
    }

    private static KilometergeldSaetze Saetze(Kilometergeld kilometergeld) =>
        new(kilometergeld.RatePerKm, kilometergeld.MitfahrerSurchargePerKm, kilometergeld.MaxKmPerJahr);

    private static FahrtenSummen Summen(FahrtenSumme summe) =>
        new(summe.Anzahl, summe.KmGefahren, summe.KmAngesetzt, summe.KmUeberGrenze, summe.Betrag, summe.MitfahrerZuschlag);

    /// <summary>The signed-in person takes the year over and so confirms its Buchung.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A year is taken over by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }
}
