using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Auswertung;

/// <remarks>
/// Loads what the statement is made from, hands it to the domain (<see cref="EinnahmenAusgabenRechnung"/>)
/// and puts names beside the domain's items. The depreciation comes from the asset register of the year
/// (<see cref="IAnlagenverzeichnisService"/>); of the Wirtschaftsgüter only their facts are read here
/// (plant, purchase and sale Buchung). Every query is limited to the open Mandant by the context itself.
/// </remarks>
internal sealed class EinnahmenAusgabenService(AppDbContext context, MandantScope scope, IAnlagenverzeichnisService anlagenverzeichnis) : IEinnahmenAusgabenService
{
    public async Task<EinnahmenAusgabenView?> GetAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        if (!Regelwerke.Exists(jahr))
        {
            return null;
        }

        var register = await anlagenverzeichnis.GetVerzeichnisAsync(jahr, cancellationToken);
        if (register.Value is not { } verzeichnis)
        {
            return null;
        }

        var buchungen = await BuchungenAsync(jahr, cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken);
        var gueter = await context.Set<Wirtschaftsgut>().AsNoTracking().ToDictionaryAsync(gut => gut.Id, cancellationToken);
        var beteiligungen = await context.Set<Beteiligung>().AsNoTracking().ToListAsync(cancellationToken);
        var personen = await context.Set<Person>().AsNoTracking().ToDictionaryAsync(person => person.Id, person => person.DisplayLabel, cancellationToken);
        var profile = await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken);

        var grundlagen = new EinnahmenAusgabenGrundlagen(
            [.. buchungen.SelectMany(buchung => EinnahmenAusgabenPosition.From(buchung, profile))],
            [.. kategorien.Values.Select(EinnahmenAusgabenKategorie.From)],
            [.. verzeichnis.Zeilen.Where(eintrag => gueter.ContainsKey(eintrag.Id)).Select(eintrag => AbschreibungImJahr.From(gueter[eintrag.Id], eintrag.Zeile))],
            [.. gueter.Values.Where(gut => gut.BuchungId is not null).Select(gut => new Anschaffung(gut.Id, gut.BuchungId!.Value, gut.Anschaffungskosten))],
            Geordnet(beteiligungen, personen, jahr));
        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(jahr), grundlagen);

        var namen = new Namen(
            buchungen.ToDictionary(buchung => buchung.Id),
            await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(partner => partner.Id, partner => partner.DisplayLabel, cancellationToken),
            kategorien,
            gueter,
            await AnlagenAsync(cancellationToken));
        return View(rechnung, namen, personen, await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken), VorsteuerabzugRegel.ImJahr(profile, jahr));
    }

    /// <summary>
    /// What may count in the year or be open at its end, Vorschläge included, oldest payment first:
    /// paid from December before to January after (the 15-day rule reaches that far), paid later but
    /// dated up to the end of the year, or not paid and dated up to the end of the year.
    /// </summary>
    private async Task<List<Buchung>> BuchungenAsync(int jahr, CancellationToken cancellationToken)
    {
        var von = new DateOnly(jahr - 1, 12, 1);
        var bis = new DateOnly(jahr + 1, 1, 31);
        var ende = new DateOnly(jahr, 12, 31);
        var buchungen = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => (buchung.Zahlungsdatum == null && buchung.Belegdatum <= ende)
                || (buchung.Zahlungsdatum >= von && (buchung.Zahlungsdatum <= bis || buchung.Belegdatum <= ende)))
            .ToListAsync(cancellationToken);
        return
        [
            .. buchungen
                .OrderBy(buchung => buchung.Zahlungsdatum ?? buchung.Belegdatum)
                .ThenBy(buchung => buchung.Belegdatum)
                .ThenBy(buchung => buchung.Belegnummer, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(buchung => buchung.StornoVonId is null ? 0 : 1),
        ];
    }

    /// <summary>
    /// The Beteiligungen with the persons in the order they are named: by their share at the end of the
    /// year, largest first, then by name. On a tie this order decides who gets an odd cent.
    /// </summary>
    private static List<BeteiligungsAnteil> Geordnet(List<Beteiligung> beteiligungen, Dictionary<Guid, string> personen, int jahr)
    {
        var ende = new DateOnly(jahr, 12, 31);
        var amJahresende = beteiligungen.Where(beteiligung => beteiligung.ValidFrom <= ende).GroupBy(beteiligung => beteiligung.ValidFrom).MaxBy(group => group.Key);
        var anteilAmEnde = amJahresende?.ToDictionary(beteiligung => beteiligung.PersonId, beteiligung => beteiligung.SharePercent) ?? [];
        var reihenfolge = beteiligungen
            .Select(beteiligung => beteiligung.PersonId)
            .Distinct()
            .OrderByDescending(person => anteilAmEnde.GetValueOrDefault(person))
            .ThenBy(person => personen.GetValueOrDefault(person) ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(person => person)
            .Select((person, index) => (person, index))
            .ToDictionary(entry => entry.person, entry => entry.index);
        return [.. beteiligungen.OrderBy(beteiligung => reihenfolge[beteiligung.PersonId]).ThenBy(beteiligung => beteiligung.ValidFrom).Select(BeteiligungsAnteil.From)];
    }

    /// <summary>The technische Anlagen with their site, as people tell them apart: "PV Tracker, Musterwiese".</summary>
    private async Task<Dictionary<Guid, string>> AnlagenAsync(CancellationToken cancellationToken)
    {
        var standorte = await context.Set<Standort>().AsNoTracking().ToDictionaryAsync(standort => standort.Id, standort => standort.DisplayLabel, cancellationToken);
        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken);
        return anlagen.ToDictionary(
            anlage => anlage.Id,
            anlage => standorte.TryGetValue(anlage.StandortId, out var standort) ? $"{anlage.DisplayLabel}, {standort}" : anlage.DisplayLabel);
    }

    private sealed record Namen(
        Dictionary<Guid, Buchung> Buchungen,
        Dictionary<Guid, string> Partner,
        Dictionary<Guid, Kategorie> Kategorien,
        Dictionary<Guid, Wirtschaftsgut> Gueter,
        Dictionary<Guid, string> Anlagen)
    {
        public string? Anlage(Guid? id) => id is { } anlageId ? Anlagen.GetValueOrDefault(anlageId) : null;
    }

    private static EinnahmenAusgabenView View(EinnahmenAusgabenRechnung rechnung, Namen namen, Dictionary<Guid, string> personen, IReadOnlySet<int> abgeschlossen, Vorsteuerabzug vorsteuerabzug)
    {
        var verteilung = rechnung.Verteilung;
        string Person(Guid id) => personen.GetValueOrDefault(id) ?? "Unbekannte Person";

        return new EinnahmenAusgabenView(
            rechnung.Jahr,
            rechnung.Vollstaendig,
            rechnung.SummeEinnahmen,
            rechnung.SummeAusgaben,
            rechnung.SummeAbschreibung,
            rechnung.Ergebnis,
            [
                .. rechnung.Zeilen.Select(zeile => new EinnahmenAusgabenZeileView(
                    zeile.Zeile.Code,
                    zeile.Zeile.Kind,
                    zeile.Zeile.Label,
                    zeile.Zeile.Explanation,
                    zeile.Summe,
                    [.. zeile.Posten.Select(posten => Posten(posten, namen))],
                    [.. zeile.NachAnlage.Select(anteil => new AnlageBetragView(anteil.TechnischeAnlageId, namen.Anlage(anteil.TechnischeAnlageId), anteil.Betrag))])),
            ],
            [.. rechnung.NachAnlage.Select(anlage => new AnlagenErgebnisView(anlage.TechnischeAnlageId, namen.Anlage(anlage.TechnischeAnlageId), anlage.Einnahmen, anlage.Ausgaben, anlage.Abschreibung, anlage.Ergebnis))],
            [.. rechnung.NichtZugeordnet.Select(entry => new NichtZugeordnetView(Posten(entry.Posten, namen), entry.Grund))],
            [.. rechnung.Anlagenzugaenge.Select(posten => Posten(posten, namen))],
            [.. rechnung.NichtBezahlt.Select(posten => Posten(posten, namen))],
            [.. rechnung.Vorschlaege.Select(posten => Posten(posten, namen))],
            new GewinnverteilungView(
                verteilung.TageImJahr,
                verteilung.TageVerteilt,
                verteilung.Unterjaehrig,
                [
                    .. verteilung.Abschnitte.Select(abschnitt => new VerteilungsAbschnittView(
                        abschnitt.Von,
                        abschnitt.Bis,
                        abschnitt.Tage,
                        [.. abschnitt.Anteile.Select(anteil => new AnteilView(anteil.PersonId, Person(anteil.PersonId), anteil.Prozent))])),
                ],
                [.. verteilung.Anteile.Select(anteil => new GewinnanteilView(anteil.PersonId, Person(anteil.PersonId), anteil.Betrag, anteil.Grundfreibetrag, anteil.NachGrundfreibetrag))],
                verteilung.Grundfreibetrag),
            new GrundfreibetragView(
                rechnung.Grundfreibetrag.Regel.Prozent,
                rechnung.Grundfreibetrag.Regel.HoechstBemessungsgrundlage,
                rechnung.Grundfreibetrag.Bemessungsgrundlage,
                rechnung.Grundfreibetrag.Betrag),
            rechnung.ErgebnisNachGrundfreibetrag,
            [.. rechnung.Jahreswechsel.Select(posten => Jahreswechsel(posten, namen, abgeschlossen))],
            [.. rechnung.NichtAngesetzt.Select(posten => new NichtAngesetztView(Posten(posten, namen), Kostenart(posten, namen, rechnung.Jahr)))],
            vorsteuerabzug);
    }

    /// <summary>The kind of cost of a Position not entered: the general one of the rule set its Kategorie names, else the Kategorie.</summary>
    private static string Kostenart(EinnahmenAusgabenPosten posten, Namen namen, int jahr)
    {
        var kategorie = posten.KategorieId is { } id ? namen.Kategorien.GetValueOrDefault(id) : null;
        return kategorie?.NichtAnsetzbareKostenart is { } code && Regelwerke.Exists(jahr) && Regelwerke.ForJahr(jahr).TryGetNichtAnsetzbareKostenart(code, out var kostenart)
            ? kostenart.Label
            : kategorie?.Name ?? string.Empty;
    }

    private static JahreswechselView Jahreswechsel(JahreswechselPosten posten, Namen namen, IReadOnlySet<int> abgeschlossen)
    {
        var buchung = namen.Buchungen[posten.BuchungId];
        var erste = buchung.Positionen.FirstOrDefault();
        var text = erste?.Bezeichnung ?? (erste is null ? null : namen.Kategorien.GetValueOrDefault(erste.KategorieId)?.Name) ?? buchung.Belegnummer;
        return new JahreswechselView(
            posten.BuchungId,
            posten.Seite,
            posten.Zahlungsdatum,
            posten.Leistungsdatum,
            posten.Zahlungsjahr,
            posten.Zieljahr,
            posten.Zugeordnet,
            posten.Betrag,
            buchung.Belegnummer,
            namen.Partner.GetValueOrDefault(buchung.GeschaeftspartnerId),
            buchung.Positionen.Count > 1 ? $"{text} und {buchung.Positionen.Count - 1} weitere" : text,
            buchung.Status != BuchungStatus.Festgeschrieben && !abgeschlossen.Contains(posten.Zahlungsjahr) && !abgeschlossen.Contains(posten.Zieljahr) && Regelwerke.Exists(posten.Zieljahr),
            buchung.Version);
    }

    private static EinnahmenAusgabenPostenView Posten(EinnahmenAusgabenPosten posten, Namen namen)
    {
        var anlage = namen.Anlage(posten.TechnischeAnlageId);
        if (posten.Quelle != PostenQuelle.Buchung)
        {
            var gut = posten.WirtschaftsgutId is { } gutId ? namen.Gueter.GetValueOrDefault(gutId) : null;
            var bezeichnung = gut?.Bezeichnung ?? "Wirtschaftsgut";
            return new EinnahmenAusgabenPostenView(
                posten.Quelle,
                posten.Seite,
                null,
                null,
                posten.WirtschaftsgutId,
                null,
                null,
                null,
                null,
                posten.Quelle == PostenQuelle.Restbuchwert ? $"Restbuchwert {bezeichnung}" : bezeichnung,
                null,
                posten.TechnischeAnlageId,
                anlage,
                posten.Netto,
                null,
                posten.Betrag,
                false,
                posten.Hinweise);
        }

        var buchung = namen.Buchungen[posten.BuchungId!.Value];
        var position = buchung.Positionen.FirstOrDefault(entry => entry.Nr == posten.Nr);
        var kategorie = posten.KategorieId is { } kategorieId ? namen.Kategorien.GetValueOrDefault(kategorieId)?.Name : null;
        return new EinnahmenAusgabenPostenView(
            posten.Quelle,
            posten.Seite,
            buchung.Id,
            posten.Nr,
            posten.WirtschaftsgutId,
            posten.Zahlungsdatum,
            buchung.Belegdatum,
            buchung.Belegnummer,
            namen.Partner.GetValueOrDefault(buchung.GeschaeftspartnerId),
            position?.Bezeichnung ?? kategorie ?? buchung.Belegnummer,
            kategorie,
            posten.TechnischeAnlageId,
            anlage,
            posten.Netto,
            posten.PrivatanteilProzent,
            posten.Betrag,
            posten.Storno,
            posten.Hinweise);
    }
}
