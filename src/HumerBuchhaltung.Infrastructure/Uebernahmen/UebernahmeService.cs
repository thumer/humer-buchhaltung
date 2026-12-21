using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Uebernahmen;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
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
/// partners, Vorschläge, replaced Vorschläge, moved rows and the record of the takeover – is saved in one
/// transaction: a hand-in is stored completely or not at all.
/// </para>
/// <para>
/// A row is known again by its key and content (<see cref="UebernahmeAbgleich"/>), whatever happened to its Vorschlag
/// since. A changed row is only reported, and replaces its Vorschlag only when asked and only while that is unconfirmed;
/// the replacement keeps what a person assigned (partner, Kategorien, Anlage, Privatanteil). A removed row is handed in
/// again only when asked. A confirmed Buchung is never changed from here. A file that differs from the last one taken
/// over is stored even without a row to hand in, so that its totals count in the comparison.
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
    private const string Zeilensumme = "Summe der Zeilen";

    /// <summary>How long a hand-in waits for another one of the same Mandant and year; below the command timeout.</summary>
    private const int SperreWartezeitMs = 15_000;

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

        // Said already in the trial run: nothing is taken over into a closed year (S1-14).
        if (await Jahresabschluss.Jahresabschluesse.IstAbgeschlossenAsync(context, datei!.Jahr!.Value, cancellationToken))
        {
            return UebernahmeProbeResult.Invalid([new UebernahmeFehler(null, "jahr", FieldErrorCode.JahrAbgeschlossen, datei.Jahr.Value)]);
        }

        var abgleich = await AbgleichAsync(datei!, cancellationToken);
        var stamm = await StammAsync(cancellationToken);
        var zuUebernehmen = abgleich.Zeilen.Where(zeile => zeile.Status == UebernahmeZeilenStatus.Neu || zeile.Erneut).ToList();
        var belegnummern = await BelegnummernAsync(abgleich, cancellationToken);
        var jahr = datei!.Jahr!.Value;
        var quartale = datei.Quartale!
            .OrderBy(quartal => quartal.Quartal)
            .Select(quartal => new UebernahmeProbeQuartal(
                quartal.Quartal!.Value,
                Bezeichnung(jahr, quartal.Quartal.Value),
                quartal.Quelle?.Datei,
                [.. abgleich.Zeilen.Where(zeile => zeile.Quartal == quartal.Quartal).Select(ToProbeZeile)],
                [.. (quartal.NichtZugeordnet ?? []).Where(zeile => zeile is not null).Select(ToNichtZugeordnet)],
                [
                    .. abgleich.Fehlend.Where(fehlend => fehlend.Zeile.Quartal == quartal.Quartal).Select(fehlend => new UebernahmeFehlendeZeile(
                        fehlend.Zeile.Key,
                        fehlend.Zeile.Quartal,
                        fehlend.Zeile.Quelle,
                        belegnummern.GetValueOrDefault(fehlend.Zeile.BuchungId),
                        fehlend.Zeile.Netto,
                        fehlend.Zeile.Umsatzsteuer,
                        fehlend.Stand,
                        UebernahmeAbgleich.Weg(fehlend.Stand))),
                ],
                [.. (quartal.Hinweise ?? []).Where(hinweis => hinweis?.Stufe == UebernahmeStufe.Pruefen && !string.IsNullOrWhiteSpace(hinweis.Text)).Select(hinweis => UebernahmeTexte.Kurz(hinweis!.Text!))],
                MappenSummen(quartal)))
            .ToList();

        var verschoben = abgleich.Zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Verschoben);
        var neu = abgleich.Zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Neu);
        return UebernahmeProbeResult.Ok(new UebernahmeProbe(
            jahr,
            Pruefsumme(datei),
            quartale,
            PartnerVorschlaege(zuUebernehmen, stamm),
            AnlagenVorschlaege(zuUebernehmen, stamm),
            neu,
            abgleich.Zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.SchonUebernommen),
            verschoben,
            abgleich.Zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Geaendert),
            abgleich.Zeilen.Count(zeile => zeile.Status == UebernahmeZeilenStatus.NichtUebernommen),
            abgleich.Fehlend.Count,
            neu > 0 || verschoben > 0 || !await LetzteDateiAsync(jahr, Pruefsumme(datei), cancellationToken)));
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
        if (await Jahresabschluss.Jahresabschluesse.IstAbgeschlossenAsync(context, jahr, cancellationToken))
        {
            return UebernahmeResult.Failed(UebernahmeFailure.JahrAbgeschlossen);
        }

        // Read before the comparison: whatever is handed in after this point makes the comparison stale.
        var stand = await StandAsync(jahr, cancellationToken);
        var abgleich = await AbgleichAsync(datei, cancellationToken);
        var stamm = await StammAsync(cancellationToken);
        var fehler = new List<UebernahmeFehler>();

        var ersetzen = (eingabe.Ersetzen ?? []).Where(key => key is not null).ToHashSet(StringComparer.Ordinal);
        if (ersetzen.Any(key => !abgleich.Zeilen.Any(zeile => zeile.Key == key && zeile.Ersetzbar)))
        {
            fehler.Add(new UebernahmeFehler(null, "ersetzen", FieldErrorCode.InvalidValue));
        }

        var erneutKeys = (eingabe.Erneut ?? []).Where(key => key is not null).ToHashSet(StringComparer.Ordinal);
        if (erneutKeys.Any(key => !abgleich.Zeilen.Any(zeile => zeile.Key == key && zeile.Erneut)))
        {
            fehler.Add(new UebernahmeFehler(null, "erneut", FieldErrorCode.InvalidValue));
        }

        var neu = abgleich.Zeilen.Where(zeile => zeile.Status == UebernahmeZeilenStatus.Neu).ToList();
        var erneut = abgleich.Zeilen.Where(zeile => zeile.Erneut && erneutKeys.Contains(zeile.Key)).ToList();
        var ersetzt = abgleich.Zeilen.Where(zeile => zeile.Ersetzbar && ersetzen.Contains(zeile.Key)).ToList();
        var verschoben = abgleich.Zeilen.Where(zeile => zeile.Status == UebernahmeZeilenStatus.Verschoben).ToList();
        var plan = PlanZuordnung([.. neu, .. erneut], eingabe, stamm, fehler);
        if (fehler.Count > 0)
        {
            return UebernahmeResult.Invalid(fehler);
        }

        if (neu.Count == 0 && erneut.Count == 0 && ersetzt.Count == 0 && verschoben.Count == 0 && await LetzteDateiAsync(jahr, Pruefsumme(datei), cancellationToken))
        {
            return UebernahmeResult.Failed(UebernahmeFailure.NichtsNeues);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        UebernahmeResult? outcome;
        try
        {
            outcome = await context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
                HandInAsync(mandantId, stand, datei, abgleich, new Schritte(neu, erneut, ersetzt, verschoben), plan, durch, cancellationToken));
        }
        catch (DbUpdateConcurrencyException)
        {
            // A Vorschlag to replace was confirmed or changed at the same moment.
            outcome = UebernahmeResult.Failed(UebernahmeFailure.Concurrent);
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
            .OrderByDescending(uebernahme => uebernahme.EingereichtAm).ThenByDescending(uebernahme => uebernahme.Id)
            .ToListAsync(cancellationToken);
        var namen = await NamenAsync([.. uebernahmen.Select(uebernahme => uebernahme.EingereichtVon)], cancellationToken);
        var eintraege = uebernahmen
            .Select(uebernahme => new UebernahmeEintrag(uebernahme.Id, uebernahme.EingereichtAm, namen.GetValueOrDefault(uebernahme.EingereichtVon) ?? "–", uebernahme.Eingereicht, uebernahme.Ersetzt))
            .ToList();
        if (uebernahmen.Count == 0)
        {
            return new UebernahmeVergleich(jahr, eintraege, []);
        }

        // Per quarter the totals of the newest takeover that brought that quarter: quarters may come in separate files.
        var ids = uebernahmen.Select(uebernahme => uebernahme.Id).ToList();
        var alleSummen = await context.Set<UebernahmeKontrollsumme>().AsNoTracking().Where(summe => ids.Contains(summe.UebernahmeId)).ToListAsync(cancellationToken);
        var rang = uebernahmen.Select((uebernahme, index) => (uebernahme.Id, index)).ToDictionary(entry => entry.Id, entry => entry.index);
        var summen = alleSummen
            .GroupBy(summe => summe.Quartal)
            .SelectMany(group => group.Where(summe => summe.UebernahmeId == group.MinBy(candidate => rang[candidate.UebernahmeId])!.UebernahmeId))
            .ToList();

        var zeilen = await context.Set<UebernahmeZeile>().AsNoTracking().Where(zeile => zeile.Jahr == jahr).ToListAsync(cancellationToken);
        var buchungIds = zeilen.Select(zeile => zeile.BuchungId).ToList();
        var ausUebernahme = await context.Set<Buchung>().AsNoTracking().Where(buchung => buchungIds.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var gebucht = (await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31))
                .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
                .ToListAsync(cancellationToken))
            .Select(buchung => (Buchung: buchung, Stichtag: perioden.Stichtag(buchung)))
            .Where(entry => !entry.Stichtag.Vorlaeufig)
            .ToList();
        var partnerNamen = await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);
        var quartalsnummern = zeilen.Select(zeile => zeile.Quartal).Concat(summen.Select(summe => summe.Quartal)).Distinct().Order().ToList();

        var quartale = new List<UebernahmeVergleichQuartal>();
        foreach (var nummer in quartalsnummern)
        {
            quartale.Add(await QuartalAsync(jahr, nummer, new VergleichsDaten(summen, zeilen, ausUebernahme, perioden, gebucht, partnerNamen), cancellationToken));
        }

        return new UebernahmeVergleich(jahr, eintraege, quartale);
    }

    private async Task<UebernahmeVergleichQuartal> QuartalAsync(int jahr, int nummer, VergleichsDaten daten, CancellationToken cancellationToken)
    {
        var zeitraum = Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Quartal, nummer);

        // Each Buchung counts where the UVA counts it: on the day of its period, which for an Ausgabe caught up under the
        // earlier rules is the period its Vorsteuer was caught up in.
        var buchungen = daten.Gebucht.Where(entry => zeitraum.Contains(entry.Stichtag.PeriodenTag)).Select(entry => entry.Buchung).ToList();
        var auswertung = await uva.GetAsync(zeitraum.Kennung, cancellationToken);
        // The figure as calculated: the workbook knows nothing of a negative Bemessungsgrundlage reported as zero (U 30a).
        decimal? Kennzahl(string kz) => auswertung?.Kennzahlen.FirstOrDefault(kennzahl => kennzahl.Nummer == kz) is { } wert ? wert.RechnerischBetrag ?? wert.Betrag : null;

        var einnahmen = buchungen.Where(buchung => buchung.Art == BuchungArt.Einnahme).SelectMany(buchung => buchung.Positionen).Sum(position => position.Netto);
        var ausgaben = buchungen.Where(buchung => buchung.Art == BuchungArt.Ausgabe).SelectMany(buchung => buchung.Positionen).ToList();
        var werte = new List<UebernahmeVergleichsZeile>
        {
            Wert(UebernahmeBedeutung.EinnahmenNetto, "Einnahmen netto", daten.Summen, nummer, einnahmen, "000", Kennzahl("000")),
            Wert(UebernahmeBedeutung.AusgabenNetto, "Ausgaben netto", daten.Summen, nummer, ausgaben.Sum(position => position.Netto), null, null),
            Wert(UebernahmeBedeutung.Vorsteuer, "Vorsteuer", daten.Summen, nummer, ausgaben.Sum(position => position.Umsatzsteuer), "060", Kennzahl("060")),
        };

        var imQuartal = buchungen.Select(buchung => buchung.Id).ToHashSet();
        var eigene = daten.Zeilen.Where(zeile => zeile.Quartal == nummer).OrderBy(zeile => UebernahmeAbgleich.Ordnung(zeile.Quelle)).ToList();
        var erklaerungen = new List<UebernahmeErklaerung>();

        // Nothing is refused any more because its period is reported (docs/AENDERN-STATT-STORNO.md): the count stays at zero.
        const int offenImGemeldeten = 0;
        foreach (var zeile in eigene)
        {
            if (!daten.AusUebernahme.TryGetValue(zeile.BuchungId, out var buchung))
            {
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, "Abgelehnt oder gelöscht; zählt nicht.", zeile.Netto, zeile.Umsatzsteuer));
                continue;
            }

            var stichtag = daten.Perioden.Stichtag(buchung);
            if (buchung.Status == BuchungStatus.Vorschlag)
            {
                var text = daten.Perioden.Einordnen(stichtag, [.. buchung.Positionen.Select(position => position.ToData())]).Gemeldet is not null
                    ? "Noch nicht bestätigt; zählt nach dem Bestätigen im Eingang in diesem schon gemeldeten Quartal und zeigt sich auf der Seite UVA als Unterschied zur Meldung."
                    : "Noch nicht bestätigt; zählt erst nach dem Bestätigen im Eingang.";
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, text, zeile.Netto, zeile.Umsatzsteuer));
                continue;
            }

            var (netto, ust) = Betraege(buchung);
            if (!imQuartal.Contains(buchung.Id))
            {
                var text = stichtag.Vorlaeufig ? "Noch nicht bezahlt; zählt erst mit dem Zahlungsdatum."
                    : stichtag.Nachgeholt ? $"Vorsteuer nachgeholt im {daten.Perioden.ZeitraumOf(stichtag.PeriodenTag)?.Label ?? Label(stichtag.PeriodenTag)}, weil dieses Quartal beim Bestätigen schon gemeldet war."
                    : $"Zählt laut Datum im {Label(stichtag.PeriodenTag)}, nicht in diesem Quartal.";
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, text, netto, ust));
                continue;
            }

            if (netto != zeile.Netto || ust != zeile.Umsatzsteuer)
            {
                erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, "Beim Bestätigen geändert; gezeigt ist der Unterschied gebucht minus Mappe.", netto - zeile.Netto, ust - zeile.Umsatzsteuer));
            }

            Privatanteil(zeile.Quelle, buchung, erklaerungen);
        }

        var uebernommen = daten.Zeilen.Select(zeile => zeile.BuchungId).ToHashSet();
        foreach (var zeile in daten.Zeilen.Where(zeile => zeile.Quartal != nummer && imQuartal.Contains(zeile.BuchungId)).OrderBy(zeile => UebernahmeAbgleich.Ordnung(zeile.Quelle)))
        {
            var buchung = daten.AusUebernahme[zeile.BuchungId];
            var (netto, ust) = Betraege(buchung);
            var text = daten.Perioden.Stichtag(buchung).Nachgeholt
                ? $"Aus der Mappe des {UebernahmeRegeln.QuartalLabel(zeile.Quartal)}s; die Vorsteuer ist hier nachgeholt."
                : $"Aus der Mappe des {UebernahmeRegeln.QuartalLabel(zeile.Quartal)}s; zählt laut Datum in diesem Quartal.";
            erklaerungen.Add(new UebernahmeErklaerung(zeile.Quelle, text, netto, ust));
            Privatanteil(zeile.Quelle, buchung, erklaerungen);
        }

        foreach (var buchung in buchungen.Where(buchung => !uebernommen.Contains(buchung.Id)).OrderBy(buchung => buchung.Belegnummer, StringComparer.Ordinal))
        {
            var (netto, ust) = Betraege(buchung);
            var partner = daten.PartnerNamen.GetValueOrDefault(buchung.GeschaeftspartnerId) ?? "–";
            var text = buchung.IsStorno
                ? $"Storno, von Hand gebucht ({partner}); nicht aus der Mappe."
                : $"Von Hand gebucht ({partner}); nicht aus der Mappe.";
            erklaerungen.Add(new UebernahmeErklaerung(buchung.Belegnummer, text, netto, ust));
        }

        return new UebernahmeVergleichQuartal(
            nummer,
            zeitraum.Kennung,
            Bezeichnung(jahr, nummer),
            auswertung?.Zeitraum.Status,
            eigene.Count,
            eigene.Count(zeile => daten.AusUebernahme.TryGetValue(zeile.BuchungId, out var buchung) && buchung.Status == BuchungStatus.Vorschlag),
            offenImGemeldeten,
            eigene.Count(zeile => daten.AusUebernahme.TryGetValue(zeile.BuchungId, out var buchung) && buchung.Status != BuchungStatus.Vorschlag),
            eigene.Count(zeile => !daten.AusUebernahme.ContainsKey(zeile.BuchungId)),
            werte,
            erklaerungen);
    }

    /// <summary>A Privatanteil a person gave when confirming lowers the deductible Vorsteuer (Kennzahl 060) against the workbook.</summary>
    private static void Privatanteil(string quelle, Buchung buchung, List<UebernahmeErklaerung> erklaerungen)
    {
        foreach (var position in buchung.Positionen.Where(position => buchung.Art == BuchungArt.Ausgabe && position.PrivatanteilProzent is > 0))
        {
            var gekuerzt = position.Umsatzsteuer - Domain.Regelwerk.Privatanteil.BusinessShare(position.Umsatzsteuer, position.PrivatanteilProzent!.Value);
            erklaerungen.Add(new UebernahmeErklaerung(
                quelle,
                string.Create(Austrian, $"Privatanteil {position.PrivatanteilProzent:0.##} % kürzt die abziehbare Vorsteuer (Kennzahl 060) um diesen Betrag."),
                0m,
                gekuerzt));
        }
    }

    private static string Label(DateOnly tag) => Voranmeldungszeitraum.Containing(tag, UvaZeitraum.Quartal).Label;

    private static UebernahmeVergleichsZeile Wert(UebernahmeBedeutung bedeutung, string bezeichnung, List<UebernahmeKontrollsumme> summen, int quartal, decimal buchungen, string? kennzahl, decimal? uvaWert)
    {
        var mappe = summen.Where(summe => summe.Quartal == quartal && summe.Bedeutung == bedeutung).OrderBy(summe => summe.Zelle is null ? 1 : 0).FirstOrDefault();
        var stimmt = mappe is not null && mappe.Wert == buchungen && (uvaWert is null || uvaWert == mappe.Wert);
        decimal? differenz = mappe is null || stimmt ? null : mappe.Wert != buchungen ? mappe.Wert - buchungen : mappe.Wert - uvaWert;
        return new UebernahmeVergleichsZeile(bedeutung, bezeichnung, mappe?.Wert, mappe is null ? null : mappe.Zelle ?? Zeilensumme, buchungen, kennzahl, uvaWert, stimmt, differenz);
    }

    /// <summary>
    /// Partners, Vorschläge, replacements, moved rows and the record of the takeover, in one transaction; the refusal, or the
    /// result when all is stored. <paramref name="stand"/> is the state of the year <paramref name="abgleich"/> was made against.
    /// </summary>
    private async Task<UebernahmeResult> HandInAsync(
        Guid mandantId,
        int stand,
        UebernahmeDatei datei,
        Abgleich abgleich,
        Schritte schritte,
        Zuordnung plan,
        Confirmation durch,
        CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var jahr = datei.Jahr!.Value;

        // One hand-in per Mandant and year at a time. The one that waited finds the year changed and is refused: its
        // comparison would take the rows just handed in for rows no longer in the workbook and move them out of the way.
        if (!await SperrenAsync(mandantId, jahr, cancellationToken) || await StandAsync(jahr, cancellationToken) != stand)
        {
            return UebernahmeResult.Failed(UebernahmeFailure.Concurrent);
        }

        // New partners first: the Vorschläge refer to them.
        var partnerIds = new Dictionary<string, Guid>(plan.PartnerIds, StringComparer.Ordinal);
        var neuePartner = new List<string>();
        foreach (var (normalisiert, anlegen) in plan.NeuAnlegen)
        {
            var created = await stammdaten.CreateAsync<Geschaeftspartner, GeschaeftspartnerData>(anlegen, cancellationToken);
            if (created.Value is not { } stored)
            {
                var grund = created.Errors.FirstOrDefault();
                return UebernahmeResult.Invalid([new UebernahmeFehler(null, $"partner:{normalisiert}.name", grund?.Code ?? FieldErrorCode.InvalidValue, grund?.Limit)]);
            }

            partnerIds[normalisiert] = stored.Id;
            neuePartner.Add(anlegen.Name!);
        }

        var uebernahmeId = Guid.CreateVersion7();
        var buchungIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var quartal in schritte.Neu.Concat(schritte.Erneut).GroupBy(zeile => zeile.Quartal).OrderBy(group => group.Key))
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
        foreach (var zeile in schritte.Ersetzt)
        {
            var vorschlag = await context.Set<Buchung>().SingleOrDefaultAsync(buchung => buchung.Id == zeile.Bestehend!.BuchungId && buchung.Status == BuchungStatus.Vorschlag, cancellationToken);
            if (vorschlag is null)
            {
                return UebernahmeResult.Failed(UebernahmeFailure.Concurrent);
            }

            var data = Ersatz(zeile, vorschlag);
            var errors = await checks.ShapeAndReferencesAsync(data, [], cancellationToken);
            if (errors.Count > 0)
            {
                return UebernahmeResult.Refused([new UebernahmeVorschlagFehler(zeile.Ort, BuchungResult.Invalid(errors, []))]);
            }

            vorschlag.ChangeVorschlag(data);
        }

        // Rows taken over before that change their key: first out of the way, then to their new keys (keys are unique per year).
        var tracked = await context.Set<UebernahmeZeile>().Where(zeile => zeile.Jahr == jahr).ToDictionaryAsync(zeile => zeile.Id, cancellationToken);
        var neueKeys = schritte.Neu.Select(zeile => zeile.Key).Concat(schritte.Verschoben.Select(zeile => zeile.Key)).ToHashSet(StringComparer.Ordinal);
        var bleibend = schritte.Verschoben.Select(zeile => zeile.Bestehend!.Id).ToHashSet();
        var weichen = tracked.Values.Where(zeile => !bleibend.Contains(zeile.Id) && neueKeys.Contains(zeile.Key)).ToList();
        if (schritte.Verschoben.Count > 0 || weichen.Count > 0)
        {
            schritte.Verschoben.ForEach(zeile => tracked[zeile.Bestehend!.Id].VorlaeufigerKey());

            // A row no longer in the workbook whose place another row takes keeps a key of its own; it stays missing.
            weichen.ForEach(zeile => zeile.VorlaeufigerKey());
            await context.SaveChangesAsync(cancellationToken);
            foreach (var zeile in schritte.Verschoben)
            {
                tracked[zeile.Bestehend!.Id].Verschieben(zeile.Key, zeile.Quelle, uebernahmeId);
            }
        }

        context.Add(Uebernahme.Create(uebernahmeId, mandantId, jahr, Pruefsumme(datei), datei.Werkzeug, durch, schritte.Neu.Count + schritte.Erneut.Count, schritte.Ersetzt.Count));
        foreach (var (quartal, bedeutung, zelle, wert) in Kontrollsummen(datei))
        {
            context.Add(UebernahmeKontrollsumme.Create(Guid.CreateVersion7(), mandantId, uebernahmeId, quartal, bedeutung, zelle, wert));
        }

        foreach (var zeile in schritte.Neu)
        {
            var (netto, ust) = Betraege(zeile.Buchung);
            context.Add(UebernahmeZeile.Create(Guid.CreateVersion7(), mandantId, jahr, zeile.Key, zeile.Quartal, zeile.Quelle, buchungIds[zeile.Key], uebernahmeId, zeile.Buchung.Art!.Value, netto, ust, zeile.Fingerabdruck, zeile.Hinweise));
        }

        foreach (var zeile in schritte.Erneut)
        {
            var (netto, ust) = Betraege(zeile.Buchung);
            tracked[zeile.Bestehend!.Id].ErneutUebernommen(buchungIds[zeile.Key], uebernahmeId, zeile.Buchung.Art!.Value, netto, ust, zeile.Fingerabdruck, zeile.Hinweise);
        }

        foreach (var zeile in schritte.Ersetzt)
        {
            var (netto, ust) = Betraege(zeile.Buchung);
            tracked[zeile.Bestehend!.Id].Ersetzen(uebernahmeId, zeile.Buchung.Art!.Value, netto, ust, zeile.Fingerabdruck, zeile.Hinweise);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var alle = abgleich.Zeilen;
        return UebernahmeResult.Ok(new UebernahmeErgebnis(
            uebernahmeId,
            jahr,
            schritte.Neu.Count,
            schritte.Ersetzt.Count,
            schritte.Erneut.Count,
            schritte.Verschoben.Count,
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.SchonUebernommen) - schritte.Erneut.Count(zeile => zeile.Status == UebernahmeZeilenStatus.SchonUebernommen),
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Geaendert) - schritte.Ersetzt.Count - schritte.Erneut.Count(zeile => zeile.Status == UebernahmeZeilenStatus.Geaendert),
            alle.Count(zeile => zeile.Status == UebernahmeZeilenStatus.NichtUebernommen),
            abgleich.Fehlend.Count,
            neuePartner));
    }

    /// <summary>
    /// The replacement of an unconfirmed Vorschlag by its changed row: what the workbook says (dates, numbers, texts,
    /// amounts, tax keys) from the row; what a person assigned (partner, Kategorien, Anlage, Zahlungsweg, Begründung,
    /// Privatanteil) stays as it is in the Eingang.
    /// </summary>
    private static BuchungData Ersatz(AbgleichZeile zeile, Buchung vorschlag)
    {
        var buchung = zeile.Buchung;
        var bisher = vorschlag.Positionen;
        return new BuchungData(
            vorschlag.Art,
            vorschlag.GeschaeftspartnerId,
            vorschlag.Belegnummer,
            buchung.Belegdatum,
            buchung.Leistungsdatum,
            buchung.Zahlungsdatum,
            vorschlag.Zahlungsweg,
            vorschlag.TechnischeAnlageId,
            vorschlag.Begruendung,
            [.. buchung.Positionen!.Select((position, index) =>
            {
                var vorbild = bisher[Math.Min(index, bisher.Count - 1)];
                return new BuchungPositionData(
                    string.IsNullOrWhiteSpace(position.Bezeichnung) ? null : position.Bezeichnung.Trim(),
                    vorbild.KategorieId,
                    position.Steuerschluessel,
                    position.Netto,
                    position.Umsatzsteuer,
                    position.Brutto,
                    vorbild.PrivatanteilProzent);
            })]);
    }

    /// <summary>
    /// Checks the assignments for the rows to hand in and resolves them: partner IDs by name, partners
    /// to create, the Kategorie per name and Art, the Anlage per heading. Adds what is wrong to <paramref name="fehler"/>.
    /// </summary>
    private static Zuordnung PlanZuordnung(List<AbgleichZeile> zeilen, UebernahmeEinreichen eingabe, Stamm stamm, List<UebernahmeFehler> fehler)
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

        foreach (var gruppe in zeilen.GroupBy(zeile => zeile.Normalisiert, StringComparer.Ordinal))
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
            if (zuordnung?.Anlage is not { } anlage || !ueberschriften.Contains(anlage))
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
    private static BuchungData Data(AbgleichZeile zeile, Dictionary<string, Guid> partnerIds, Zuordnung plan)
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

    /// <summary>The file's rows against the rows taken over before, with the state of their Vorschläge and Buchungen.</summary>
    private async Task<Abgleich> AbgleichAsync(UebernahmeDatei datei, CancellationToken cancellationToken)
    {
        var jahr = datei.Jahr!.Value;
        var bestehend = await context.Set<UebernahmeZeile>().AsNoTracking().Where(zeile => zeile.Jahr == jahr).ToListAsync(cancellationToken);
        var ids = bestehend.Select(zeile => zeile.BuchungId).ToList();
        var buchungen = await context.Set<Buchung>().AsNoTracking().Where(buchung => ids.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var abgeschlossen = await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken);
        return UebernahmeAbgleich.Abgleichen(
            datei,
            bestehend,
            zeile => !buchungen.TryGetValue(zeile.BuchungId, out var buchung) ? UebernahmeVorschlagStand.Entfernt
                : buchung.Status == BuchungStatus.Vorschlag ? UebernahmeVorschlagStand.Vorschlag
                : buchung.IsLocked || JahresabschlussRegel.ErstesAbgeschlossenes(JahresabschlussRegel.Jahre(buchung, perioden), abgeschlossen) is not null
                    || perioden.GemeldetIn(perioden.Stichtag(buchung)) is not null ? UebernahmeVorschlagStand.Gemeldet
                : UebernahmeVorschlagStand.Bestaetigt,
            buchung => UebernahmeTexte.Periode(perioden, buchung));
    }

    private async Task<Dictionary<Guid, string>> BelegnummernAsync(Abgleich abgleich, CancellationToken cancellationToken)
    {
        var ids = abgleich.Fehlend.Select(fehlend => fehlend.Zeile.BuchungId).ToList();
        return ids.Count == 0
            ? []
            : await context.Set<Buchung>().AsNoTracking().Where(buchung => ids.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, buchung => buchung.Belegnummer, cancellationToken);
    }

    /// <summary>
    /// The state of the year's takeover: every hand-in that changes its rows stores a record of the takeover, and records are
    /// never removed, so their number changes with every hand-in.
    /// </summary>
    private Task<int> StandAsync(int jahr, CancellationToken cancellationToken) =>
        context.Set<Uebernahme>().CountAsync(uebernahme => uebernahme.Jahr == jahr, cancellationToken);

    /// <summary>
    /// Takes the lock on the takeover of this Mandant and year, held until the transaction ends. False when another
    /// hand-in holds it for longer than a request should wait.
    /// </summary>
    private async Task<bool> SperrenAsync(Guid mandantId, int jahr, CancellationToken cancellationToken)
    {
        var resource = string.Create(CultureInfo.InvariantCulture, $"uebernahme/{mandantId:N}/{jahr}");
        var granted = await context.Database.SqlQuery<int>($"""
            DECLARE @granted int;
            EXEC @granted = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {SperreWartezeitMs};
            SELECT @granted AS Value;
            """).ToListAsync(cancellationToken);
        return granted.Single() >= 0;
    }

    /// <summary>Whether the newest takeover of the year was this very file: then a hand-in without rows stores nothing.</summary>
    private async Task<bool> LetzteDateiAsync(int jahr, string pruefsumme, CancellationToken cancellationToken) =>
        await context.Set<Uebernahme>().AsNoTracking()
            .Where(uebernahme => uebernahme.Jahr == jahr)
            .OrderByDescending(uebernahme => uebernahme.EingereichtAm).ThenByDescending(uebernahme => uebernahme.Id)
            .Select(uebernahme => uebernahme.DateiPruefsumme)
            .FirstOrDefaultAsync(cancellationToken) == pruefsumme;

    private async Task<Stamm> StammAsync(CancellationToken cancellationToken) =>
        new(
            await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Standort>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<Vorlage>().AsNoTracking().ToListAsync(cancellationToken));

    /// <summary>
    /// Each partner name once. The same normalised name suggests that partner; otherwise partners whose names are alike
    /// (one contains the other, or they begin with the same word) are offered to choose from, and nothing is chosen.
    /// </summary>
    private static List<UebernahmePartnerVorschlag> PartnerVorschlaege(List<AbgleichZeile> zeilen, Stamm stamm)
    {
        var normalisiert = stamm.Partner.Select(partner => (Partner: partner, Name: UebernahmeRegeln.Normalisieren(partner.Name))).ToList();
        var nachName = normalisiert.GroupBy(entry => entry.Name, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Partner, StringComparer.Ordinal);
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
                    var aehnliche = partner is not null ? [] : normalisiert
                        .Where(entry => Aehnlich(group.Key, entry.Name))
                        .OrderBy(entry => entry.Partner.Name, StringComparer.Create(Austrian, ignoreCase: true))
                        .Take(10)
                        .Select(entry => new UebernahmePartnerTreffer(entry.Partner.Id, entry.Partner.Name))
                        .ToList();
                    return new UebernahmePartnerVorschlag(
                        group.First().Buchung.Partner!.Name!.Trim(),
                        group.Key,
                        einnahmen,
                        ausgaben,
                        partner?.Id,
                        einnahmen > 0 ? UeblicheKategorie(partner, BuchungArt.Einnahme, stamm) : null,
                        ausgaben > 0 ? UeblicheKategorie(partner, BuchungArt.Ausgabe, stamm) : null,
                        aehnliche);
                }),
        ];
    }

    /// <summary>Two normalised names that probably name the same partner: one contains the other as whole words, or they start with the same word of at least three letters.</summary>
    private static bool Aehnlich(string datei, string stamm)
    {
        if (datei.Length == 0 || stamm.Length == 0)
        {
            return false;
        }

        if (Enthaelt(datei, stamm) || Enthaelt(stamm, datei))
        {
            return true;
        }

        var erstes = datei.Split(' ')[0];
        return erstes.Length >= 3 && stamm.Split(' ')[0] == erstes;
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
    private static List<UebernahmeAnlageVorschlag> AnlagenVorschlaege(List<AbgleichZeile> zeilen, Stamm stamm) =>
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

    private static UebernahmeProbeZeile ToProbeZeile(AbgleichZeile zeile)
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
            zeile.Erneut,
            zeile.Status == UebernahmeZeilenStatus.Verschoben ? zeile.Bestehend!.Quelle : null,
            zeile.Hinweise);
    }

    private static UebernahmeNichtZugeordnet ToNichtZugeordnet(UebernahmeDateiNichtZugeordnet zeile) =>
        new(zeile.Quelle?.ToString() ?? "–", UebernahmeTexte.Kurz(zeile.Text ?? zeile.Grund ?? string.Empty), [.. (zeile.Zellen ?? new Dictionary<string, string>()).Select(zelle => UebernahmeTexte.Kurz($"{zelle.Key}={zelle.Value}"))]);

    private static (decimal Netto, decimal Umsatzsteuer) Betraege(UebernahmeDateiBuchung buchung) =>
        ((buchung.Positionen ?? []).Sum(position => position?.Netto ?? 0m), (buchung.Positionen ?? []).Sum(position => position?.Umsatzsteuer ?? 0m));

    /// <summary>Net and tax of a booked Buchung as the comparison counts them: tax only for an Ausgabe (Vorsteuer).</summary>
    private static (decimal Netto, decimal Umsatzsteuer) Betraege(Buchung buchung) =>
        (buchung.Positionen.Sum(position => position.Netto), buchung.Art == BuchungArt.Ausgabe ? buchung.Positionen.Sum(position => position.Umsatzsteuer) : 0m);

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
                    yield return (nummer, UebernahmeBedeutung.EinnahmenNetto, null, MoneyRounding.ToCents(einnahmen));
                }

                if (berechnet.AusgabenNetto is { } ausgaben)
                {
                    yield return (nummer, UebernahmeBedeutung.AusgabenNetto, null, MoneyRounding.ToCents(ausgaben));
                }

                if (berechnet.Vorsteuer is { } vorsteuer)
                {
                    yield return (nummer, UebernahmeBedeutung.Vorsteuer, null, MoneyRounding.ToCents(vorsteuer));
                }
            }
        }
    }

    private static UebernahmeMappenSummen MappenSummen(UebernahmeDateiQuartal quartal)
    {
        decimal? Erste(string bedeutung) =>
            (quartal.Kontrollsummen ?? []).FirstOrDefault(summe => summe?.Art == "Quartalssumme" && summe.Bedeutung == bedeutung)?.Wert;
        return new UebernahmeMappenSummen(
            Erste(nameof(UebernahmeBedeutung.EinnahmenNetto)) ?? quartal.Berechnet?.EinnahmenNetto,
            Erste(nameof(UebernahmeBedeutung.AusgabenNetto)) ?? quartal.Berechnet?.AusgabenNetto,
            Erste(nameof(UebernahmeBedeutung.Vorsteuer)) ?? quartal.Berechnet?.Vorsteuer);
    }

    /// <summary>A fingerprint of the whole file as read: the keys and fingerprints of its rows and its totals, in order.</summary>
    private static string Pruefsumme(UebernahmeDatei datei)
    {
        var teile = datei.Quartale!.OrderBy(quartal => quartal.Quartal).SelectMany(quartal =>
            (quartal.Buchungen ?? []).Select(buchung => $"{buchung.Key}={UebernahmeRegeln.Fingerabdruck(buchung)}")
                .Concat((quartal.Kontrollsummen ?? []).Select(summe => string.Create(CultureInfo.InvariantCulture, $"{summe?.Zelle}={summe?.Wert}")))
                .Prepend(string.Create(CultureInfo.InvariantCulture, $"Q{quartal.Quartal}")));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', teile))));
    }

    private static string Bezeichnung(int jahr, int quartal) => Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Quartal, quartal).Label;

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

    private sealed record Schritte(List<AbgleichZeile> Neu, List<AbgleichZeile> Erneut, List<AbgleichZeile> Ersetzt, List<AbgleichZeile> Verschoben);

    private sealed record VergleichsDaten(
        List<UebernahmeKontrollsumme> Summen,
        List<UebernahmeZeile> Zeilen,
        Dictionary<Guid, Buchung> AusUebernahme,
        BuchungPerioden Perioden,
        List<(Buchung Buchung, BuchungStichtag Stichtag)> Gebucht,
        Dictionary<Guid, string> PartnerNamen);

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
