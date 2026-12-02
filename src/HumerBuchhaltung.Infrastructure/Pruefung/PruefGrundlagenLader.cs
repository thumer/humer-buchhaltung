using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Sozialversicherung;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Sozialversicherung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>A scope as asked for: the year, and the Voranmeldungszeitraum when one was named.</summary>
internal sealed record PruefAnfrage(PruefUmfang Umfang, IReadOnlyList<PruefZeitraumWahl> Zeitraeume);

/// <summary>
/// Prepares what the rules of the Prüflauf read, for the open Mandant and one scope, in a fixed number of queries whatever the
/// number of Buchungen: the Buchungen of the scope and the year before (with the Vorschläge of the Eingang) in the shape the
/// Buchungsliste reads them, the master data, the Belege and their recognitions, the rows of the takeover, and what the services
/// that own them say (missing Buchungen of the Vorlagen, the UVA, and for a year the Einnahmen-Ausgaben-Rechnung, the counters of
/// the limits and the Eigenverbrauch). It decides nothing itself.
/// </summary>
internal sealed class PruefGrundlagenLader(
    AppDbContext context,
    TimeProvider time,
    IVorlagenService vorlagen,
    IUvaService uva,
    IEinnahmenAusgabenService einnahmenAusgaben,
    IRechnungService rechnungen,
    IGsvgAusnahmeService gsvgAusnahme,
    IEigenverbrauchService eigenverbrauch)
{
    /// <summary>The feed-in credit notes of these books: electricity sold to a reseller (Übergang der Steuerschuld).</summary>
    private const string EinspeisungSchluessel = "RC";

    /// <summary>The scope of <paramref name="jahr"/> and <paramref name="zeitraum"/>, or the field that is wrong.</summary>
    public async Task<(PruefAnfrage? Anfrage, FieldError? Fehler)> AnfrageAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken)
    {
        if (jahr is not { } year || year is < 2000 or > 2100)
        {
            return (null, new FieldError("jahr", FieldErrorCode.InvalidYear));
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var wahl = perioden.ZeitraeumeOf(year).Select(entry => new PruefZeitraumWahl(entry.Kennung, entry.Label)).ToList();
        if (string.IsNullOrWhiteSpace(zeitraum))
        {
            return (new PruefAnfrage(PruefUmfang.FuerJahr(year), wahl), null);
        }

        var kennung = zeitraum.Trim();
        return Voranmeldungszeitraum.TryParse(kennung, out var gewaehlt) && gewaehlt.Jahr == year && wahl.Any(entry => entry.Kennung == gewaehlt.Kennung)
            ? (new PruefAnfrage(PruefUmfang.FuerZeitraum(gewaehlt), wahl), null)
            : (null, new FieldError("zeitraum", FieldErrorCode.InvalidValue));
    }

    public async Task<PruefGrundlagen> LadenAsync(PruefUmfang umfang, CancellationToken cancellationToken)
    {
        var jahr = umfang.Jahr;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);

        // The scope and the year before: a duplicate across the turn of the year and what is usual for a partner.
        var kandidaten = await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), new DateOnly(jahr - 1, 1, 1), umfang.Bis).ToListAsync(cancellationToken);
        var views = await BuchungViews.ToViewsAsync(context, kandidaten, perioden, cancellationToken);
        var imUmfang = views.Where(view => ImUmfang(view, umfang)).ToList();
        var ids = imUmfang.Select(view => view.Id).ToList();
        var erwartet = await ErwarteteZeitraeumeAsync(ids, cancellationToken);
        PruefBuchung Buchung(BuchungView view) => Map(view, erwartet.GetValueOrDefault(view.Id));
        var buchungen = imUmfang.Select(Buchung).ToList();
        var vergleich = views.Where(view => view.Stichtag.Year >= jahr - 1).Select(Buchung).ToList();

        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken);
        var belege = await BelegeAsync(ids, cancellationToken);
        var heute = BuchungenQuery.Today(time);
        var regelwerk = Regelwerke.Exists(jahr) ? Regelwerke.ForJahr(jahr) : null;

        var grundlagen = new PruefGrundlagen
        {
            Umfang = umfang,
            Heute = heute,
            Regelwerk = regelwerk,
            Buchungen = buchungen,
            Vergleich = vergleich,
            Partner = [.. partner.Select(entry => new PruefPartner(entry.Id, entry.Name, entry.Uid, entry.Country, entry.Ibans, entry.DefaultSteuerschluessel))],
            Kategorien = [.. kategorien.Select(entry => new PruefKategorie(entry.Id, entry.Name, entry.Kind, entry.AuswertungszeileFor(jahr), entry.NichtAnsetzbar))],
            Steuerprofile = await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken),
            Belege = belege,
            Erkennungen = await ErkennungenAsync([.. belege.Select(beleg => beleg.Id)], cancellationToken),
            FehlendeVorlagen =
            [
                .. (await vorlagen.ListFehlendeAsync(jahr, cancellationToken))
                    .Where(fehlt => fehlt.Von <= umfang.Bis && fehlt.Bis >= umfang.Von)
                    .Select(fehlt => new PruefFehlendeVorlage(fehlt.VorlageId, fehlt.Bezeichnung, fehlt.Zeitraum, fehlt.Von, fehlt.Bis, fehlt.ErwartetBrutto)),
            ],
            UvaAbweichungen = await UvaAbweichungenAsync(umfang, cancellationToken),
        };

        return umfang.GanzesJahr ? await MitJahrAsync(grundlagen, views, kategorien, cancellationToken) : grundlagen;
    }

    /// <summary>
    /// The Buchungen of the scope as the Buchungsliste reads them: for a year those whose Stichtag lies in it; for a period those
    /// counting in it, and the unpaid ones dated in it (they belong to no period yet and are shown with the period of their date).
    /// </summary>
    private static bool ImUmfang(BuchungView view, PruefUmfang umfang) =>
        umfang.GanzesJahr
            ? view.Stichtag.Year == umfang.Jahr
            : view.PeriodenTag is { } tag ? umfang.Enthaelt(tag) : view.StichtagVorlaeufig && umfang.Enthaelt(view.Stichtag);

    private static PruefBuchung Map(BuchungView view, PruefZeitraum? erwartet) =>
        new()
        {
            Id = view.Id,
            Art = view.Art,
            Status = view.Status,
            Herkunft = view.Herkunft,
            GeschaeftspartnerId = view.GeschaeftspartnerId,
            Belegnummer = view.Belegnummer,
            Belegdatum = view.Belegdatum,
            Leistungsdatum = view.Leistungsdatum,
            Zahlungsdatum = view.Zahlungsdatum,
            TechnischeAnlageId = view.TechnischeAnlageId,
            EaJahr = view.EaJahr,
            Stichtag = view.Stichtag,
            StichtagVorlaeufig = view.StichtagVorlaeufig,
            Zeitraum = view.Zeitraum,
            GemeldetIn = view.GemeldetIn,
            NachgeholtIn = view.NachgeholtIn,
            NachgeholtAus = view.NachgeholtAus,
            IstStorno = view.StornoVonId is not null,
            IstStorniert = view.StorniertDurch is not null,
            Belege = view.BelegIds.Count,
            BestaetigtAm = view.ConfirmedAt is { } bestaetigt ? BuchungenQuery.InAustria(bestaetigt) : null,
            Positionen = [.. view.Positionen.Select(position => new PruefPosition(position.Nr, position.Bezeichnung, position.KategorieId, position.Steuerschluessel, position.Netto, position.Umsatzsteuer, position.Brutto, position.PrivatanteilProzent))],
            ErwarteterZeitraum = erwartet,
        };

    /// <summary>The quarter of the workbook each row of the takeover stood in, by the Buchung it became (its current row only).</summary>
    private async Task<Dictionary<Guid, PruefZeitraum>> ErwarteteZeitraeumeAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        var zeilen = await context.Set<UebernahmeZeile>().AsNoTracking()
            .Where(zeile => zeile.ErsetztDurchUebernahmeId == null && ids.Contains(zeile.BuchungId))
            .Select(zeile => new { zeile.BuchungId, zeile.Jahr, zeile.Quartal })
            .ToListAsync(cancellationToken);
        return zeilen
            .Where(zeile => zeile.Quartal is >= 1 and <= 4 && zeile.Jahr is >= 2000 and <= 2100)
            .GroupBy(zeile => zeile.BuchungId)
            .ToDictionary(gruppe => gruppe.Key, gruppe =>
            {
                var quartal = Voranmeldungszeitraum.Create(gruppe.First().Jahr, UvaZeitraum.Quartal, gruppe.First().Quartal);
                return new PruefZeitraum(quartal.Label, quartal.Von, quartal.Bis);
            });
    }

    /// <summary>The Belege waiting for the Belegprüfung and those of the Buchungen of the scope.</summary>
    private async Task<List<PruefBeleg>> BelegeAsync(List<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var belege = await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => (beleg.BuchungId == null && beleg.VerworfenAm == null) || (beleg.BuchungId != null && buchungIds.Contains(beleg.BuchungId.Value)))
            .Select(beleg => new { beleg.Id, beleg.FileName, beleg.EingegangenAm, beleg.BuchungId, beleg.VerworfenAm })
            .ToListAsync(cancellationToken);
        return
        [
            .. belege.Select(beleg =>
            {
                var eingegangen = BuchungenQuery.InAustria(beleg.EingegangenAm);
                var name = beleg.FileName ?? string.Create(CultureInfo.InvariantCulture, $"Beleg vom {eingegangen:dd.MM.yyyy}");
                return new PruefBeleg(beleg.Id, name, eingegangen, beleg.BuchungId, beleg.VerworfenAm is not null);
            }),
        ];
    }

    /// <summary>What the Belegerkennung read off these Belege: the partner it found, else the name it read, and the number.</summary>
    private async Task<List<PruefErkennung>> ErkennungenAsync(List<Guid> belegIds, CancellationToken cancellationToken)
    {
        var rows = await context.Set<BelegErkennung>().AsNoTracking()
            .Where(erkennung => belegIds.Contains(erkennung.BelegId))
            .Select(erkennung => new { erkennung.BelegId, erkennung.Ergebnis })
            .ToListAsync(cancellationToken);
        var erkennungen = new List<PruefErkennung>();
        foreach (var row in rows)
        {
            BelegErkennungVorbereitung? vorbereitung;
            try
            {
                vorbereitung = JsonSerializer.Deserialize<BelegErkennungVorbereitung>(row.Ergebnis, BelegerkennungService.Json);
            }
            catch (JsonException)
            {
                // A result of an older shape says nothing the rules could use.
                continue;
            }

            if (vorbereitung?.Buchung is not { } buchung)
            {
                continue;
            }

            var gelesen = vorbereitung.NichtGefunden?.FirstOrDefault(feld => feld.Feld == "partnerId")?.Gelesen;
            erkennungen.Add(new PruefErkennung(row.BelegId, buchung.GeschaeftspartnerId, gelesen, buchung.Belegnummer));
        }

        return erkennungen;
    }

    /// <summary>The reported periods of the scope whose figures differ today, with the figures from the UVA.</summary>
    private async Task<List<PruefUvaAbweichung>> UvaAbweichungenAsync(PruefUmfang umfang, CancellationToken cancellationToken)
    {
        var jahr = await uva.ListAsync(umfang.Jahr, cancellationToken);
        var abweichend = (jahr?.Zeitraeume ?? [])
            .Where(zeitraum => zeitraum.Abweichung && zeitraum.Status != UvaZeitraumStatus.Offen && (umfang.GanzesJahr || zeitraum.Kennung == umfang.Zeitraum))
            .ToList();
        var ergebnis = new List<PruefUvaAbweichung>();
        foreach (var zeitraum in abweichend)
        {
            var auswertung = await uva.GetAsync(zeitraum.Kennung, cancellationToken);
            var kennzahlen = (auswertung?.Abweichungen ?? []).Select(abweichung => new PruefKennzahlAbweichung(abweichung.Nummer, abweichung.Label, abweichung.Gemeldet, abweichung.Heute)).ToList();
            ergebnis.Add(new PruefUvaAbweichung(zeitraum.Kennung, zeitraum.Bezeichnung, kennzahlen));
        }

        return ergebnis;
    }

    /// <summary>
    /// What a run of the whole year adds: the items of the Einnahmen-Ausgaben-Rechnung the rules speak about, the limits of the
    /// year as their counters see them, and the electricity of each Standort with an Eigenverbrauch.
    /// </summary>
    private async Task<PruefGrundlagen> MitJahrAsync(PruefGrundlagen grundlagen, List<BuchungView> views, List<Kategorie> kategorien, CancellationToken cancellationToken)
    {
        var jahr = grundlagen.Umfang.Jahr;
        var ea = await einnahmenAusgaben.GetAsync(jahr, cancellationToken);
        var positionen = views.SelectMany(view => view.Positionen.Select(position => (view.Id, position.Nr, position.KategorieId))).ToDictionary(entry => (entry.Id, entry.Nr), entry => entry.KategorieId);
        var kategorieNachName = kategorien.GroupBy(kategorie => kategorie.Name, StringComparer.Ordinal).Where(gruppe => gruppe.Count() == 1).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.Single().Id, StringComparer.Ordinal);

        return grundlagen with
        {
            Auswertungsposten =
            [
                .. (ea?.Zeilen ?? [])
                    .SelectMany(zeile => zeile.Posten.SelectMany(posten => posten.Hinweise
                        .Where(hinweis => hinweis is PostenHinweis.UeberGwgGrenze or PostenHinweis.AnschaffungAlsAusgabe)
                        .Select(hinweis => new PruefAuswertungsposten(posten.BuchungId, posten.Nr, posten.WirtschaftsgutId, hinweis, posten.Netto, posten.Text, zeile.Code)))),
            ],
            NichtZugeordnet =
            [
                .. (ea?.NichtZugeordnet ?? []).Select(entry => new PruefNichtZugeordnet(
                    entry.Posten.BuchungId,
                    entry.Posten.Nr,
                    entry.Posten is { BuchungId: { } id, Nr: { } nr } && positionen.TryGetValue((id, nr), out var kategorieId) ? kategorieId
                        : entry.Posten.Kategorie is { } name && kategorieNachName.TryGetValue(name, out var nachName) ? nachName : null,
                    entry.Posten.Kategorie ?? "ohne Kategorie",
                    entry.Grund)),
            ],
            Jahreswechsel = [.. (ea?.Jahreswechsel ?? []).Select(entry => new PruefJahreswechsel(entry.BuchungId, entry.Zahlungsdatum, entry.Leistungsdatum, entry.Zieljahr, entry.Zugeordnet))],
            Anlagenergebnisse =
            [
                .. (ea?.NachAnlage ?? []).Where(anlage => anlage.TechnischeAnlageId is not null)
                    .Select(anlage => new PruefAnlagenergebnis(anlage.TechnischeAnlageId!.Value, anlage.Anlage ?? "Anlage", anlage.Einnahmen, anlage.Abschreibung)),
            ],
            Grenzen = await GrenzenAsync(jahr, cancellationToken),
            Strom = await StromAsync(jahr, grundlagen, cancellationToken),
        };
    }

    private async Task<List<PruefGrenze>> GrenzenAsync(int jahr, CancellationToken cancellationToken)
    {
        var grenzen = new List<PruefGrenze>();
        if (await rechnungen.KleinunternehmerAsync(jahr, nurFuerKleinunternehmer: true, cancellationToken) is { } zaehler && zaehler.Stufe != KleinunternehmerStufe.ImRahmen)
        {
            var ueber = zaehler.Stufe == KleinunternehmerStufe.Ueberschritten;
            var text = !ueber
                ? $"Der Umsatz liegt bei {Euro(zaehler.Umsatz)} und nähert sich der Grenze von {Euro(zaehler.Umsatzgrenze)}. Bitte im Blick behalten; wird sie überschritten, endet die Befreiung."
                : zaehler.Folge == KleinunternehmerFolge.EndetSofort
                    ? $"Der Umsatz von {Euro(zaehler.Umsatz)} liegt über der Toleranzgrenze von {Euro(zaehler.Toleranzgrenze)}: Die Befreiung endet sofort. Bitte mit der Steuerberatung klären, ab wann Umsatzsteuer zu verrechnen ist."
                    : $"Der Umsatz von {Euro(zaehler.Umsatz)} liegt über der Grenze von {Euro(zaehler.Umsatzgrenze)}, aber innerhalb der Toleranz: Die Befreiung endet mit Jahresende. Bitte das Steuerprofil für das nächste Jahr anpassen.";
            grenzen.Add(new PruefGrenze(PruefGrenzeArt.Kleinunternehmer, ueber, zaehler.Umsatz, zaehler.Umsatzgrenze, text));
        }

        if (await gsvgAusnahme.GetAsync(jahr, cancellationToken) is { Ausgenommen: true, Stufe: GsvgStufe.NaehertSich or GsvgStufe.Ueberschritten } gsvg)
        {
            var grenze = new[] { gsvg.Einkuenfte, gsvg.Umsatz }.FirstOrDefault(entry => entry?.Stufe == gsvg.Stufe);
            grenzen.Add(new PruefGrenze(
                PruefGrenzeArt.Gsvg,
                gsvg.Stufe == GsvgStufe.Ueberschritten,
                grenze?.Betrag ?? 0m,
                grenze?.Grenze ?? 0m,
                gsvg.Hinweis ?? "Eine Grenze der Ausnahme ist nahe oder überschritten; bitte auf der Startseite ansehen."));
        }

        return grenzen;
    }

    /// <summary>
    /// The value per kWh of the Eigenverbrauch of each Standort that has one in the year, the kWh sold there, and the net income
    /// of the feed-in credit notes of the Anlagen at that Standort (Positionen with the key of electricity sold to a reseller).
    /// </summary>
    private async Task<List<PruefStrom>> StromAsync(int jahr, PruefGrundlagen grundlagen, CancellationToken cancellationToken)
    {
        var standorte = await context.Set<EigenverbrauchJahr>().AsNoTracking().Where(entry => entry.Jahr == jahr).Select(entry => entry.StandortId).Distinct().ToListAsync(cancellationToken);
        if (standorte.Count == 0)
        {
            return [];
        }

        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().Select(anlage => new { anlage.Id, anlage.StandortId }).ToListAsync(cancellationToken);
        var strom = new List<PruefStrom>();
        foreach (var standortId in standorte)
        {
            if (await eigenverbrauch.GetAsync(jahr, standortId, cancellationToken) is not { Value: { } view })
            {
                continue;
            }

            var berechnung = view.Berechnung;
            var wert = berechnung.Methode == Bewertungsmethode.EigenerWert ? berechnung.EigenerWert?.Cent / 100m : berechnung.Preis.Gerundet;
            var anlagenHier = anlagen.Where(anlage => anlage.StandortId == standortId).Select(anlage => anlage.Id).ToHashSet();
            var erloese = grundlagen.Buchungen
                .Where(buchung => !buchung.IstVorschlag && buchung.Art == BuchungArt.Einnahme && buchung.TechnischeAnlageId is { } anlage && anlagenHier.Contains(anlage))
                .SelectMany(buchung => buchung.Positionen.Where(position => position.Steuerschluessel == EinspeisungSchluessel))
                .Sum(position => position.Netto);
            strom.Add(new PruefStrom(standortId, view.StandortName, wert, berechnung.Menge(EigenverbrauchMenge.Verkauf).Kwh, erloese));
        }

        return strom;
    }

    private static string Euro(decimal betrag) => PruefText.Euro(betrag);
}
