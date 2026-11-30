using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Uebernahmen;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Uebernahmen;

/// <remarks>
/// <para>
/// Rows become Vorschläge through <see cref="IVorschlagService.ProposeAsync"/>, one hand-in per
/// quarter of the file, so that the Eingang names each with its quarter („Übernahme 2026,
/// 1. Quartal“). New partners are created through <see cref="IStammdatenService"/>. All of it –
/// partners, Vorschläge, replaced Vorschläge and the record of the takeover – is saved in one
/// transaction: a hand-in is stored completely or not at all.
/// </para>
/// <para>
/// A row is known again by its key in the file and the year, whatever happened to its Vorschlag
/// since; a changed row (other fingerprint) is only reported, and replaces its Vorschlag only when
/// asked and only while that is unconfirmed. A confirmed Buchung is never changed from here.
/// </para>
/// </remarks>
internal sealed class UebernahmeService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    IVorschlagService vorschlaege,
    IStammdatenService stammdaten,
    IUvaService uva) : IUebernahmeService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int MaxHinweisLength = 300;
    private const string Zeilensumme = "Summe der Zeilen";

    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<UebernahmeProbeResult> PruefenAsync(UebernahmeDatei? datei, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var fehler = UebernahmeRegeln.Pruefen(datei);
        if (fehler.Count > 0)
        {
            return UebernahmeProbeResult.Invalid(fehler);
        }

        var zeilen = await AnalyseAsync(datei!, cancellationToken);
        var stamm = await StammAsync(cancellationToken);
        var zuUebernehmen = zeilen.Where(zeile => zeile.Status == UebernahmeZeilenStatus.Neu || zeile.Ersetzbar).ToList();
        var quartale = datei!.Quartale!
            .OrderBy(quartal => quartal.Quartal)
            .Select(quartal => new UebernahmeProbeQuartal(
                quartal.Quartal!.Value,
                Bezeichnung(datei.Jahr!.Value, quartal.Quartal.Value),
                quartal.Quelle?.Datei,
                [.. zeilen.Where(zeile => zeile.Quartal == quartal.Quartal).Select(ToProbeZeile)],
                [.. (quartal.NichtZugeordnet ?? []).Where(zeile => zeile is not null).Select(ToNichtZugeordnet)],
                [.. (quartal.Hinweise ?? []).Where(hinweis => hinweis?.Stufe == UebernahmeStufe.Pruefen && !string.IsNullOrWhiteSpace(hinweis.Text)).Select(hinweis => Kurz(hinweis!.Text!))],
                MappenSummen(quartal)))
            .ToList();

        return UebernahmeProbeResult.Ok(new UebernahmeProbe(
            datei.Jahr!.Value,
            Pruefsumme(datei),
            quartale,
            PartnerVorschlaege(zuUebernehmen, stamm),
            AnlagenVorschlaege(zuUebernehmen, stamm),
            zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Neu),
            zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.SchonUebernommen),
            zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Geaendert),
            zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.NichtUebernommen)));
    }

    public async Task<UebernahmeResult> EinreichenAsync(UebernahmeEinreichen eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var dateiFehler = UebernahmeRegeln.Pruefen(eingabe.Datei);
        if (dateiFehler.Count > 0)
        {
            return UebernahmeResult.Invalid(dateiFehler);
        }

        var datei = eingabe.Datei!;
        var jahr = datei.Jahr!.Value;
        var zeilen = await AnalyseAsync(datei, cancellationToken);
        var stamm = await StammAsync(cancellationToken);
        var fehler = new List<UebernahmeFehler>();

        var ersetzen = (eingabe.Ersetzen ?? []).Where(key => key is not null).ToHashSet(StringComparer.Ordinal);
        if (ersetzen.Any(key => !zeilen.Any(zeile => zeile.Key == key && zeile.Ersetzbar)))
        {
            fehler.Add(new UebernahmeFehler(null, "ersetzen", FieldErrorCode.InvalidValue));
        }

        var neu = zeilen.Where(zeile => zeile.Status == UebernahmeZeilenStatus.Neu).ToList();
        var ersetzt = zeilen.Where(zeile => zeile.Ersetzbar && ersetzen.Contains(zeile.Key)).ToList();
        var plan = PlanZuordnung([.. neu, .. ersetzt], eingabe, stamm, fehler);
        if (fehler.Count > 0)
        {
            return UebernahmeResult.Invalid(fehler);
        }

        if (neu.Count == 0 && ersetzt.Count == 0)
        {
            return UebernahmeResult.Failed(UebernahmeFailure.NichtsNeues);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        UebernahmeResult? outcome;
        try
        {
            outcome = await context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
                HandInAsync(mandantId, datei, zeilen, neu, ersetzt, plan, durch, cancellationToken));
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            outcome = UebernahmeResult.Failed(UebernahmeFailure.Concurrent);
        }

        context.ChangeTracker.Clear();
        return outcome;
    }

    public async Task<UebernahmeVergleich?> VergleichAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var uebernahmen = await context.Set<Uebernahme>().AsNoTracking()
            .Where(uebernahme => uebernahme.Jahr == jahr)
            .OrderByDescending(uebernahme => uebernahme.EingereichtAm)
            .ToListAsync(cancellationToken);
        var namen = await NamenAsync([.. uebernahmen.Select(uebernahme => uebernahme.EingereichtVon)], cancellationToken);
        var eintraege = uebernahmen
            .Select(uebernahme => new UebernahmeEintrag(uebernahme.Id, uebernahme.EingereichtAm, namen.GetValueOrDefault(uebernahme.EingereichtVon) ?? "–", uebernahme.Eingereicht, uebernahme.Ersetzt))
            .ToList();
        if (uebernahmen.Count == 0)
        {
            return new UebernahmeVergleich(jahr, eintraege, []);
        }

        var letzte = uebernahmen[0].Id;
        var summen = await context.Set<UebernahmeKontrollsumme>().AsNoTracking().Where(summe => summe.UebernahmeId == letzte).ToListAsync(cancellationToken);
        var zeilen = await context.Set<UebernahmeZeile>().AsNoTracking().Where(zeile => zeile.Jahr == jahr).ToListAsync(cancellationToken);
        var buchungIds = zeilen.Select(zeile => zeile.BuchungId).ToList();
        var ausUebernahme = await context.Set<Buchung>().AsNoTracking().Where(buchung => buchungIds.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var quartalsnummern = zeilen.Select(zeile => zeile.Quartal).Concat(summen.Select(summe => summe.Quartal)).Distinct().Order().ToList();

        var quartale = new List<UebernahmeVergleichQuartal>();
        foreach (var nummer in quartalsnummern)
        {
            quartale.Add(await QuartalAsync(jahr, nummer, summen, zeilen, ausUebernahme, perioden, cancellationToken));
        }

        return new UebernahmeVergleich(jahr, eintraege, quartale);
    }

    private async Task<UebernahmeVergleichQuartal> QuartalAsync(
        int jahr,
        int nummer,
        List<UebernahmeKontrollsumme> summen,
        List<UebernahmeZeile> zeilen,
        Dictionary<Guid, Buchung> ausUebernahme,
        BuchungPerioden perioden,
        CancellationToken cancellationToken)
    {
        var zeitraum = Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Quartal, nummer);
        var buchungen = (await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), zeitraum.Von, zeitraum.Bis)
                .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
                .ToListAsync(cancellationToken))
            .Where(buchung => perioden.Stichtag(buchung) is { Vorlaeufig: false } stichtag && zeitraum.Contains(stichtag.Tag))
            .ToList();
        var auswertung = await uva.GetAsync(zeitraum.Kennung, cancellationToken);
        decimal? Kennzahl(string kz) => auswertung?.Kennzahlen.FirstOrDefault(kennzahl => kennzahl.Nummer == kz)?.Betrag;

        var einnahmen = buchungen.Where(buchung => buchung.Art == BuchungArt.Einnahme).SelectMany(buchung => buchung.Positionen).Sum(position => position.Netto);
        var ausgaben = buchungen.Where(buchung => buchung.Art == BuchungArt.Ausgabe).SelectMany(buchung => buchung.Positionen).ToList();
        var werte = new List<UebernahmeVergleichsZeile>
        {
            Wert(UebernahmeBedeutung.EinnahmenNetto, "Einnahmen netto", summen, nummer, einnahmen, "000", Kennzahl("000")),
            Wert(UebernahmeBedeutung.AusgabenNetto, "Ausgaben netto", summen, nummer, ausgaben.Sum(position => position.Netto), null, null),
            Wert(UebernahmeBedeutung.Vorsteuer, "Vorsteuer", summen, nummer, ausgaben.Sum(position => position.Umsatzsteuer), "060", Kennzahl("060")),
        };

        var eigene = zeilen.Where(zeile => zeile.Quartal == nummer).ToList();
        var erklaerungen = new List<UebernahmeErklaerung>();
        foreach (var zeile in eigene)
        {
            if (!ausUebernahme.TryGetValue(zeile.BuchungId, out var buchung))
            {
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, "Im Eingang abgelehnt; zählt nicht.", zeile.Netto, zeile.Umsatzsteuer));
            }
            else if (buchung.Status == BuchungStatus.Vorschlag)
            {
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, "Noch nicht bestätigt; zählt erst nach dem Bestätigen im Eingang.", zeile.Netto, zeile.Umsatzsteuer));
            }
            else if (!buchungen.Any(candidate => candidate.Id == buchung.Id))
            {
                var stichtag = perioden.Stichtag(buchung);
                var wo = stichtag.Vorlaeufig ? "noch keinem Zeitraum (unbezahlt)" : Voranmeldungszeitraum.Containing(stichtag.Tag, UvaZeitraum.Quartal).Label;
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, $"Zählt laut Datum im {wo}, nicht in diesem Quartal.", zeile.Netto, zeile.Umsatzsteuer));
            }
        }

        var hierherGezaehlt = zeilen.Where(zeile => zeile.Quartal != nummer && buchungen.Any(buchung => buchung.Id == zeile.BuchungId));
        erklaerungen.AddRange(hierherGezaehlt.Select(zeile =>
            new UebernahmeErklaerung(zeile.Quelle, $"Aus der Mappe des {UebernahmeRegeln.QuartalLabel(zeile.Quartal)}s; zählt laut Datum in diesem Quartal.", zeile.Netto, zeile.Umsatzsteuer)));

        var uebernommen = zeilen.Select(zeile => zeile.BuchungId).ToHashSet();
        erklaerungen.Sort((left, right) => ZeilenOrdnung(left.Quelle).CompareTo(ZeilenOrdnung(right.Quelle)));
        erklaerungen.AddRange(buchungen.Where(buchung => !uebernommen.Contains(buchung.Id)).Select(buchung =>
            new UebernahmeErklaerung(
                buchung.Belegnummer,
                "Nicht aus der Übernahme, in diesem Quartal gebucht.",
                buchung.Positionen.Sum(position => position.Netto),
                buchung.Art == BuchungArt.Ausgabe ? buchung.Positionen.Sum(position => position.Umsatzsteuer) : 0m)));

        return new UebernahmeVergleichQuartal(
            nummer,
            zeitraum.Kennung,
            Bezeichnung(jahr, nummer),
            auswertung?.Zeitraum.Status,
            eigene.Count,
            eigene.Count(zeile => ausUebernahme.TryGetValue(zeile.BuchungId, out var buchung) && buchung.Status == BuchungStatus.Vorschlag),
            eigene.Count(zeile => ausUebernahme.TryGetValue(zeile.BuchungId, out var buchung) && buchung.Status != BuchungStatus.Vorschlag),
            eigene.Count(zeile => !ausUebernahme.ContainsKey(zeile.BuchungId)),
            werte,
            erklaerungen);
    }

    /// <summary>Rows of the workbooks in sheet and row order („Tabelle1!7“ before „Tabelle1!23“).</summary>
    private static (string Blatt, int Zeile) ZeilenOrdnung(string quelle) =>
        quelle.LastIndexOf('!') is var bang and > 0 && int.TryParse(quelle[(bang + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var zeile)
            ? (quelle[..bang], zeile)
            : (quelle, int.MaxValue);

    private static UebernahmeVergleichsZeile Wert(UebernahmeBedeutung bedeutung, string bezeichnung, List<UebernahmeKontrollsumme> summen, int quartal, decimal buchungen, string? kennzahl, decimal? uvaWert)
    {
        var mappe = summen.Where(summe => summe.Quartal == quartal && summe.Bedeutung == bedeutung).OrderBy(summe => summe.Zelle is null ? 1 : 0).FirstOrDefault();
        var stimmt = mappe is not null && mappe.Wert == buchungen && (uvaWert is null || uvaWert == mappe.Wert);
        decimal? differenz = mappe is null || stimmt ? null : mappe.Wert != buchungen ? mappe.Wert - buchungen : mappe.Wert - uvaWert;
        return new UebernahmeVergleichsZeile(bedeutung, bezeichnung, mappe?.Wert, mappe is null ? null : mappe.Zelle ?? Zeilensumme, buchungen, kennzahl, uvaWert, stimmt, differenz);
    }

    /// <summary>Partners, Vorschläge, replacements and the record of the takeover, in one transaction; the refusal, or the result when all is stored.</summary>
    private async Task<UebernahmeResult> HandInAsync(
        Guid mandantId,
        UebernahmeDatei datei,
        List<Zeile> alle,
        List<Zeile> neu,
        List<Zeile> ersetzt,
        Zuordnung plan,
        Confirmation durch,
        CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var jahr = datei.Jahr!.Value;

        // New partners first: the Vorschläge refer to them.
        var partnerIds = new Dictionary<string, Guid>(plan.PartnerIds, StringComparer.Ordinal);
        var neuePartner = new List<string>();
        foreach (var (normalisiert, anlegen) in plan.NeuAnlegen)
        {
            var created = await stammdaten.CreateAsync<Geschaeftspartner, GeschaeftspartnerData>(anlegen, cancellationToken);
            if (created.Value is not { } stored)
            {
                return UebernahmeResult.Invalid([new UebernahmeFehler(null, $"partner:{normalisiert}.name", FieldErrorCode.Duplicate)]);
            }

            partnerIds[normalisiert] = stored.Id;
            neuePartner.Add(anlegen.Name!);
        }

        var uebernahmeId = Guid.CreateVersion7();
        var buchungIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var quartal in neu.GroupBy(zeile => zeile.Quartal).OrderBy(group => group.Key))
        {
            var liste = quartal.ToList();
            var eingereicht = await vorschlaege.ProposeAsync(
                new VorschlaegeEinreichen(Herkunft.Uebernahme, $"Übernahme {jahr}, {UebernahmeRegeln.QuartalLabel(quartal.Key)}", [.. liste.Select(zeile => new VorschlagEingabe(Data(zeile, partnerIds, plan)))]),
                cancellationToken);
            if (!eingereicht.Succeeded)
            {
                return UebernahmeResult.Refused(
                [
                    .. eingereicht.Errors.Select(error => new UebernahmeVorschlagFehler(UebernahmeRegeln.QuartalLabel(quartal.Key), BuchungResult.Invalid([error], []))),
                    .. eingereicht.Fehler.Select(fehler => new UebernahmeVorschlagFehler(liste[fehler.Index].Ort, fehler.Result)),
                ]);
            }

            for (var index = 0; index < liste.Count; index++)
            {
                buchungIds[liste[index].Key] = eingereicht.Ids[index];
            }
        }

        var checks = new BuchungChecks(context);
        foreach (var zeile in ersetzt)
        {
            var vorschlag = await context.Set<Buchung>().SingleOrDefaultAsync(buchung => buchung.Id == zeile.Bestehend!.BuchungId && buchung.Status == BuchungStatus.Vorschlag, cancellationToken);
            if (vorschlag is null)
            {
                return UebernahmeResult.Failed(UebernahmeFailure.Concurrent);
            }

            var data = Data(zeile, partnerIds, plan);
            var errors = await checks.ShapeAndReferencesAsync(data, [], cancellationToken);
            if (errors.Count > 0)
            {
                return UebernahmeResult.Refused([new UebernahmeVorschlagFehler(zeile.Ort, BuchungResult.Invalid(errors, []))]);
            }

            vorschlag.ChangeVorschlag(data);
        }

        context.Add(Uebernahme.Create(uebernahmeId, mandantId, jahr, Pruefsumme(datei), datei.Werkzeug, durch, neu.Count, ersetzt.Count));
        foreach (var (quartal, bedeutung, zelle, wert) in Kontrollsummen(datei))
        {
            context.Add(UebernahmeKontrollsumme.Create(Guid.CreateVersion7(), mandantId, uebernahmeId, quartal, bedeutung, zelle, wert));
        }

        foreach (var zeile in neu)
        {
            var (netto, ust) = Betraege(zeile.Buchung);
            context.Add(UebernahmeZeile.Create(Guid.CreateVersion7(), mandantId, jahr, zeile.Key, zeile.Quartal, zeile.Quelle, buchungIds[zeile.Key], uebernahmeId, zeile.Buchung.Art!.Value, netto, ust, zeile.Fingerabdruck, zeile.Hinweise));
        }

        foreach (var zeile in ersetzt)
        {
            var tracked = await context.Set<UebernahmeZeile>().SingleAsync(candidate => candidate.Id == zeile.Bestehend!.Id, cancellationToken);
            var (netto, ust) = Betraege(zeile.Buchung);
            tracked.Ersetzen(uebernahmeId, zeile.Buchung.Art!.Value, netto, ust, zeile.Fingerabdruck, zeile.Hinweise);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return UebernahmeResult.Ok(new UebernahmeErgebnis(
            uebernahmeId,
            jahr,
            neu.Count,
            ersetzt.Count,
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.SchonUebernommen),
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Geaendert) - ersetzt.Count,
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.NichtUebernommen),
            neuePartner));
    }

    /// <summary>
    /// Checks the assignments for the rows to hand in and resolves them: partner IDs by name, partners
    /// to create, the Kategorie per name and Art, the Anlage per heading. Adds what is wrong to <paramref name="fehler"/>.
    /// </summary>
    private static Zuordnung PlanZuordnung(List<Zeile> zeilen, UebernahmeEinreichen eingabe, Stamm stamm, List<UebernahmeFehler> fehler)
    {
        var plan = new Zuordnung();
        var zuordnungen = new Dictionary<string, UebernahmePartnerZuordnung>(StringComparer.Ordinal);
        foreach (var zuordnung in eingabe.Partner ?? [])
        {
            if (zuordnung?.Normalisiert is { } name)
            {
                zuordnungen[name] = zuordnung;
            }
        }

        var namen = zeilen.GroupBy(zeile => zeile.Normalisiert, StringComparer.Ordinal);
        foreach (var gruppe in namen)
        {
            var feld = $"partner:{gruppe.Key}";
            var einnahmen = gruppe.Any(zeile => zeile.Buchung.Art == BuchungArt.Einnahme);
            var ausgaben = gruppe.Any(zeile => zeile.Buchung.Art == BuchungArt.Ausgabe);
            if (!zuordnungen.TryGetValue(gruppe.Key, out var zuordnung))
            {
                fehler.Add(new UebernahmeFehler(null, $"{feld}.geschaeftspartnerId", FieldErrorCode.Required));
                continue;
            }

            Guid? einnahmeKategorie = einnahmen ? Kategorie(zuordnung.KategorieEinnahmeId, KategorieKind.Einnahme, $"{feld}.kategorieEinnahmeId") : null;
            Guid? ausgabeKategorie = ausgaben ? Kategorie(zuordnung.KategorieAusgabeId, KategorieKind.Ausgabe, $"{feld}.kategorieAusgabeId") : null;
            plan.Kategorien[(gruppe.Key, BuchungArt.Einnahme)] = einnahmeKategorie ?? Guid.Empty;
            plan.Kategorien[(gruppe.Key, BuchungArt.Ausgabe)] = ausgabeKategorie ?? Guid.Empty;

            if (zuordnung.NeuAnlegen)
            {
                var name = gruppe.First().Buchung.Partner!.Name!.Trim();
                plan.NeuAnlegen[gruppe.Key] = new GeschaeftspartnerData(
                    name, null, null, null, null, null, einnahmen, ausgaben, null, null, null,
                    einnahmen ? einnahmeKategorie : ausgabeKategorie,
                    "Angelegt bei der Übernahme aus den Quartalsmappen.");
            }
            else if (zuordnung.GeschaeftspartnerId is not { } id)
            {
                fehler.Add(new UebernahmeFehler(null, $"{feld}.geschaeftspartnerId", FieldErrorCode.Required));
            }
            else if (!stamm.Partner.Any(partner => partner.Id == id))
            {
                fehler.Add(new UebernahmeFehler(null, $"{feld}.geschaeftspartnerId", FieldErrorCode.UnknownReference));
            }
            else
            {
                plan.PartnerIds[gruppe.Key] = id;
            }
        }

        var ueberschriften = zeilen.Where(zeile => zeile.Buchung.Anlage is not null).Select(zeile => zeile.Buchung.Anlage!).ToHashSet(StringComparer.Ordinal);
        foreach (var zuordnung in eingabe.Anlagen ?? [])
        {
            if (zuordnung?.Anlage is not { } anlage)
            {
                continue;
            }

            if (!ueberschriften.Contains(anlage))
            {
                continue;
            }

            if (zuordnung.TechnischeAnlageId is { } id && !stamm.Anlagen.Any(candidate => candidate.Id == id))
            {
                fehler.Add(new UebernahmeFehler(null, $"anlage:{anlage}.technischeAnlageId", FieldErrorCode.UnknownReference));
                continue;
            }

            plan.Anlagen[anlage] = zuordnung.TechnischeAnlageId;
        }

        return plan;

        Guid? Kategorie(Guid? id, KategorieKind kind, string feld)
        {
            if (id is null)
            {
                fehler.Add(new UebernahmeFehler(null, feld, FieldErrorCode.Required));
                return null;
            }

            if (!stamm.Kategorien.Any(kategorie => kategorie.Id == id && kategorie.Kind == kind))
            {
                fehler.Add(new UebernahmeFehler(null, feld, FieldErrorCode.UnknownReference));
                return null;
            }

            return id;
        }
    }

    /// <summary>The Vorschlag of a row: as in the file, with the assigned partner, Kategorie and Anlage, paid by bank.</summary>
    private static BuchungData Data(Zeile zeile, Dictionary<string, Guid> partnerIds, Zuordnung plan)
    {
        var buchung = zeile.Buchung;
        var art = buchung.Art!.Value;
        var kategorie = plan.Kategorien[(zeile.Normalisiert, art)];
        return new BuchungData(
            art,
            partnerIds[zeile.Normalisiert],
            (buchung.Belegnummer ?? buchung.BelegnummerVorschlag)!.Trim(),
            buchung.Belegdatum,
            buchung.Leistungsdatum,
            buchung.Zahlungsdatum,
            Zahlungsweg.Bank,
            buchung.Anlage is { } anlage ? plan.Anlagen.GetValueOrDefault(anlage) : null,
            null,
            [.. buchung.Positionen!.Select(position => new BuchungPositionData(
                string.IsNullOrWhiteSpace(position.Bezeichnung) ? null : position.Bezeichnung.Trim(),
                kategorie,
                position.Steuerschluessel,
                position.Netto,
                position.Umsatzsteuer,
                position.Brutto,
                null))]);
    }

    /// <summary>Every row of the file with what it is against the rows taken over before, and its notes.</summary>
    private async Task<List<Zeile>> AnalyseAsync(UebernahmeDatei datei, CancellationToken cancellationToken)
    {
        var jahr = datei.Jahr!.Value;
        var bestehend = await context.Set<UebernahmeZeile>().AsNoTracking().Where(zeile => zeile.Jahr == jahr).ToDictionaryAsync(zeile => zeile.Key, StringComparer.Ordinal, cancellationToken);
        var ids = bestehend.Values.Select(zeile => zeile.BuchungId).ToList();
        var status = await context.Set<Buchung>().AsNoTracking().Where(buchung => ids.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, buchung => buchung.Status, cancellationToken);

        var alle = datei.Quartale!
            .SelectMany(quartal => (quartal.Buchungen ?? []).Select(buchung => (Quartal: quartal.Quartal!.Value, Buchung: buchung)))
            .ToList();
        var nachKey = alle.ToDictionary(entry => entry.Buchung.Key!, StringComparer.Ordinal);

        var zeilen = new List<Zeile>();
        foreach (var (quartal, buchung) in alle)
        {
            var fingerabdruck = UebernahmeRegeln.Fingerabdruck(buchung);
            var vorher = bestehend.GetValueOrDefault(buchung.Key!);
            UebernahmeVorschlagStand? stand = vorher is null ? null
                : !status.TryGetValue(vorher.BuchungId, out var buchungStatus) ? UebernahmeVorschlagStand.Abgelehnt
                : buchungStatus == BuchungStatus.Vorschlag ? UebernahmeVorschlagStand.Vorschlag
                : UebernahmeVorschlagStand.Bestaetigt;
            var zeilenStatus = buchung.Abschnitt == UebernahmeAbschnitt.Eigenleistung ? UebernahmeZeilenStatus.NichtUebernommen
                : vorher is null ? UebernahmeZeilenStatus.Neu
                : vorher.Fingerabdruck == fingerabdruck ? UebernahmeZeilenStatus.SchonUebernommen
                : UebernahmeZeilenStatus.Geaendert;
            zeilen.Add(new Zeile(
                quartal,
                buchung,
                UebernahmeRegeln.Ort(quartal, buchung),
                buchung.Quelle?.ToString() ?? buchung.Key!,
                fingerabdruck,
                vorher,
                stand,
                zeilenStatus,
                zeilenStatus == UebernahmeZeilenStatus.Geaendert && stand == UebernahmeVorschlagStand.Vorschlag,
                UebernahmeRegeln.Normalisieren(buchung.Partner?.Name),
                Hinweise(buchung, nachKey)));
        }

        return zeilen;
    }

    /// <summary>The sentences a person should read before confirming: the row's notes of level „Prüfen“ and its Storno links.</summary>
    private static List<string> Hinweise(UebernahmeDateiBuchung buchung, Dictionary<string, (int Quartal, UebernahmeDateiBuchung Buchung)> nachKey)
    {
        if (buchung.Abschnitt == UebernahmeAbschnitt.Eigenleistung)
        {
            return ["Nicht übernommen: Eigene Arbeitszeit der Beteiligten ist keine Ausgabe."];
        }

        var hinweise = (buchung.Hinweise ?? [])
            .Where(hinweis => hinweis?.Stufe == UebernahmeStufe.Pruefen && !string.IsNullOrWhiteSpace(hinweis.Text))
            .Select(hinweis => Kurz(hinweis!.Text!))
            .ToList();
        if (buchung.Storno is { } storno)
        {
            Add(storno.StornoVon, "Storniert den Beleg {0}.");
            Add(storno.StorniertDurch, "Wurde später mit {0} storniert.");
            Add(storno.Ersetzt, "Ersetzt den stornierten Beleg {0}.");
            Add(storno.ErsetztDurch, "Wurde storniert und durch {0} ersetzt.");
        }

        return hinweise;

        void Add(string? key, string satz)
        {
            if (key is null)
            {
                return;
            }

            var beleg = nachKey.TryGetValue(key, out var anderer)
                ? string.Create(Austrian, $"{anderer.Buchung.Belegnummer ?? anderer.Buchung.BelegnummerVorschlag} vom {anderer.Buchung.Zahlungsdatum:dd.MM.yyyy} ({UebernahmeRegeln.Ort(anderer.Quartal, anderer.Buchung)})")
                : key;
            hinweise.Add(string.Format(Austrian, satz, beleg));
        }
    }

    private async Task<Stamm> StammAsync(CancellationToken cancellationToken) =>
        new(
            await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Standort>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Vorlage>().AsNoTracking().ToListAsync(cancellationToken));

    private static List<UebernahmePartnerVorschlag> PartnerVorschlaege(List<Zeile> zeilen, Stamm stamm)
    {
        var nachName = stamm.Partner
            .GroupBy(partner => UebernahmeRegeln.Normalisieren(partner.Name), StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        return
        [
            .. zeilen
                .GroupBy(zeile => zeile.Normalisiert, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group =>
                {
                    var partner = nachName.GetValueOrDefault(group.Key);
                    var einnahmen = group.Count(zeile => zeile.Buchung.Art == BuchungArt.Einnahme);
                    var ausgaben = group.Count(zeile => zeile.Buchung.Art == BuchungArt.Ausgabe);
                    return new UebernahmePartnerVorschlag(
                        group.First().Buchung.Partner!.Name!.Trim(),
                        group.Key,
                        einnahmen,
                        ausgaben,
                        partner?.Id,
                        einnahmen > 0 ? UeblicheKategorie(partner, BuchungArt.Einnahme, stamm) : null,
                        ausgaben > 0 ? UeblicheKategorie(partner, BuchungArt.Ausgabe, stamm) : null);
                }),
        ];
    }

    /// <summary>The partner's default Kategorie when it fits the Art, otherwise the Kategorie of one of its Vorlagen of that Art.</summary>
    private static Guid? UeblicheKategorie(Geschaeftspartner? partner, BuchungArt art, Stamm stamm)
    {
        if (partner is null)
        {
            return null;
        }

        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        if (partner.DefaultKategorieId is { } id && stamm.Kategorien.Any(kategorie => kategorie.Id == id && kategorie.Kind == kind && kategorie.IsActive))
        {
            return id;
        }

        return stamm.Vorlagen.FirstOrDefault(vorlage => vorlage.GeschaeftspartnerId == partner.Id && vorlage.Art == art)?.KategorieId;
    }

    /// <summary>Each heading once, with the one Anlage whose name or site the heading names, if exactly one does.</summary>
    private static List<UebernahmeAnlageVorschlag> AnlagenVorschlaege(List<Zeile> zeilen, Stamm stamm) =>
    [
        .. zeilen
            .Where(zeile => zeile.Buchung.Anlage is not null && zeile.Buchung.Abschnitt == UebernahmeAbschnitt.Einnahmen)
            .GroupBy(zeile => zeile.Buchung.Anlage!, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var ueberschrift = UebernahmeRegeln.Normalisieren(group.Key);
                var standorte = stamm.Standorte.ToDictionary(standort => standort.Id, standort => UebernahmeRegeln.Normalisieren(standort.Name));
                var nachName = stamm.Anlagen.Where(anlage => Enthaelt(ueberschrift, UebernahmeRegeln.Normalisieren(anlage.Name))).ToList();
                var nachStandort = stamm.Anlagen.Where(anlage => standorte.TryGetValue(anlage.StandortId, out var standort) && Enthaelt(ueberschrift, standort)).ToList();
                var treffer = nachName.Count == 1 ? nachName[0] : nachName.Count == 0 && nachStandort.Count == 1 ? nachStandort[0] : null;
                return new UebernahmeAnlageVorschlag(group.Key, group.Count(), treffer?.Id);
            }),
    ];

    private static bool Enthaelt(string text, string wort) =>
        wort.Length > 0 && $" {text} ".Contains($" {wort} ", StringComparison.Ordinal);

    private static UebernahmeProbeZeile ToProbeZeile(Zeile zeile)
    {
        var (netto, ust) = Betraege(zeile.Buchung);
        return new UebernahmeProbeZeile(
            zeile.Key,
            zeile.Quelle,
            zeile.Buchung.Abschnitt!.Value,
            zeile.Buchung.Art,
            zeile.Buchung.Partner?.Name,
            string.Join(", ", (zeile.Buchung.Positionen ?? []).Select(position => position?.Bezeichnung).Where(text => !string.IsNullOrWhiteSpace(text))) is { Length: > 0 } text ? text : null,
            zeile.Buchung.Zahlungsdatum,
            netto,
            ust,
            zeile.Status,
            zeile.Stand,
            zeile.Ersetzbar,
            zeile.Hinweise);
    }

    private static UebernahmeNichtZugeordnet ToNichtZugeordnet(UebernahmeDateiNichtZugeordnet zeile) =>
        new(zeile.Quelle?.ToString() ?? "–", Kurz(zeile.Text ?? zeile.Grund ?? string.Empty), [.. (zeile.Zellen ?? new Dictionary<string, string>()).Select(zelle => Kurz($"{zelle.Key}={zelle.Value}"))]);

    private static (decimal Netto, decimal Umsatzsteuer) Betraege(UebernahmeDateiBuchung buchung) =>
        ((buchung.Positionen ?? []).Sum(position => position?.Netto ?? 0m), (buchung.Positionen ?? []).Sum(position => position?.Umsatzsteuer ?? 0m));

    /// <summary>The totals of the workbooks to keep: each quarter total of the income and the Vorsteuer, and the sums of the rows.</summary>
    private static IEnumerable<(int Quartal, UebernahmeBedeutung Bedeutung, string? Zelle, decimal Wert)> Kontrollsummen(UebernahmeDatei datei)
    {
        foreach (var quartal in datei.Quartale!)
        {
            var nummer = quartal.Quartal!.Value;
            foreach (var summe in quartal.Kontrollsummen ?? [])
            {
                if (summe?.Art == "Quartalssumme" && Enum.TryParse<UebernahmeBedeutung>(summe.Bedeutung, out var bedeutung) && summe.Wert is { } wert)
                {
                    yield return (nummer, bedeutung, $"{summe.Quelle?.Blatt}!{summe.Zelle}", wert);
                }
            }

            if (quartal.Berechnet is { } berechnet)
            {
                if (berechnet.EinnahmenNetto is { } einnahmen)
                {
                    yield return (nummer, UebernahmeBedeutung.EinnahmenNetto, null, MoneyCents(einnahmen));
                }

                if (berechnet.AusgabenNetto is { } ausgaben)
                {
                    yield return (nummer, UebernahmeBedeutung.AusgabenNetto, null, MoneyCents(ausgaben));
                }

                if (berechnet.Vorsteuer is { } vorsteuer)
                {
                    yield return (nummer, UebernahmeBedeutung.Vorsteuer, null, MoneyCents(vorsteuer));
                }
            }
        }
    }

    private static decimal MoneyCents(decimal value) => Domain.Money.MoneyRounding.ToCents(value);

    private static UebernahmeMappenSummen MappenSummen(UebernahmeDateiQuartal quartal)
    {
        decimal? Erste(string bedeutung) =>
            (quartal.Kontrollsummen ?? []).FirstOrDefault(summe => summe?.Art == "Quartalssumme" && summe.Bedeutung == bedeutung)?.Wert;
        return new UebernahmeMappenSummen(
            Erste(nameof(UebernahmeBedeutung.EinnahmenNetto)) ?? quartal.Berechnet?.EinnahmenNetto,
            Erste(nameof(UebernahmeBedeutung.AusgabenNetto)) ?? quartal.Berechnet?.AusgabenNetto,
            Erste(nameof(UebernahmeBedeutung.Vorsteuer)) ?? quartal.Berechnet?.Vorsteuer);
    }

    /// <summary>A fingerprint of the whole file as read: the fingerprints of its rows and its totals, in order.</summary>
    private static string Pruefsumme(UebernahmeDatei datei)
    {
        var teile = datei.Quartale!.OrderBy(quartal => quartal.Quartal).SelectMany(quartal =>
            (quartal.Buchungen ?? []).Select(UebernahmeRegeln.Fingerabdruck)
                .Concat((quartal.Kontrollsummen ?? []).Select(summe => string.Create(CultureInfo.InvariantCulture, $"{summe?.Zelle}={summe?.Wert}"))));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', teile))));
    }

    private static string Bezeichnung(int jahr, int quartal) => Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Quartal, quartal).Label;

    private static string Kurz(string text)
    {
        var trimmed = text.Replace('\n', ' ').Trim();
        return trimmed.Length <= MaxHinweisLength ? trimmed : trimmed[..(MaxHinweisLength - 1)] + "…";
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

    private sealed record Zeile(
        int Quartal,
        UebernahmeDateiBuchung Buchung,
        string Ort,
        string Quelle,
        string Fingerabdruck,
        UebernahmeZeile? Bestehend,
        UebernahmeVorschlagStand? Stand,
        UebernahmeZeilenStatus Status,
        bool Ersetzbar,
        string Normalisiert,
        List<string> Hinweise)
    {
        public string Key => Buchung.Key!;
    }

    private sealed record Stamm(
        List<Geschaeftspartner> Partner,
        List<Kategorie> Kategorien,
        List<TechnischeAnlage> Anlagen,
        List<Standort> Standorte,
        List<Vorlage> Vorlagen);

    private sealed class Zuordnung
    {
        public Dictionary<string, Guid> PartnerIds { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, GeschaeftspartnerData> NeuAnlegen { get; } = new(StringComparer.Ordinal);

        public Dictionary<(string Name, BuchungArt Art), Guid> Kategorien { get; } = [];

        public Dictionary<string, Guid?> Anlagen { get; } = new(StringComparer.Ordinal);
    }
}
