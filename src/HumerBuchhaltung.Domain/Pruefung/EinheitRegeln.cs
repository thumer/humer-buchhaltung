using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// Cent for euro or the other way round (T4c): a Position whose net amount is about a hundred times larger or smaller than what
/// the same partner usually has in the same Kategorie, or – only a hint – about ten times (a slipped decimal point).
/// </summary>
/// <remarks>
/// <para>
/// Compared with the Positionen of the same Kategorie in at least <see cref="MindestVergleich"/> other Buchungen of the partner,
/// the same Art, neither Storno nor cancelled nor Vorschlag, of the scope and the year before; the usual amount is their median.
/// </para>
/// <para>
/// Factor 100: at least <see cref="Faktor100"/> times the median (or at most its fiftieth) and ten times beyond the largest
/// (smallest) amount compared, so that the seasons of feed-in credits – a summer month ten times a winter one – are no finding;
/// „bitte ansehen“ only where the amounts are halfway fixed (<see cref="HalbwegsFest"/>), otherwise only a hint.
/// Factor 10: between <see cref="Faktor10Von"/> and <see cref="Faktor10Bis"/> times the median, three times beyond the range,
/// and only where the partner's amounts are fixed (largest at most <see cref="Stetig"/> times the smallest, a fee or an
/// instalment); an annual bill is twelve monthly ones and stays out.
/// </para>
/// </remarks>
public sealed class BetragFaktorRegel() : Pruefregel("BetragFaktor", "Betrag ungewöhnlich hoch oder niedrig")
{
    public const int MindestVergleich = 3;

    public const decimal Faktor100 = 50m;

    public const decimal Faktor10Von = 8.5m;

    public const decimal Faktor10Bis = 11.5m;

    public const decimal Stetig = 1.5m;

    /// <summary>Factor 100 is „bitte ansehen“ only where the partner's amounts are halfway fixed (largest at most three times the smallest), else a hint.</summary>
    public const decimal HalbwegsFest = 3m;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var vergleich = grundlagen.AlleBuchungen.Where(buchung => buchung.Zaehlt && !buchung.IstVorschlag).ToList();
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt))
        {
            // Like with like: a Position against the Positionen of the same Kategorie in the other Buchungen of the partner.
            foreach (var position in buchung.Positionen.Where(position => position.Netto != 0m))
            {
                var andere = vergleich
                    .Where(other => other.Id != buchung.Id && other.GeschaeftspartnerId == buchung.GeschaeftspartnerId && other.Art == buchung.Art)
                    .ToList();
                var betraege = andere
                    .SelectMany(other => other.Positionen.Where(entry => entry.KategorieId == position.KategorieId && entry.Netto != 0m))
                    .Select(entry => Math.Abs(entry.Netto))
                    .Order()
                    .ToList();
                var buchungen = andere.Count(other => other.Positionen.Any(entry => entry.KategorieId == position.KategorieId && entry.Netto != 0m));
                if (buchungen < MindestVergleich || Befund(Math.Abs(position.Netto), betraege) is not { } befund)
                {
                    continue;
                }

                var kategorie = grundlagen.KategorieVon(position.KategorieId)?.Name ?? "dieser Kategorie";
                yield return Hinweis(
                    befund.Schwere,
                    $"{grundlagen.Bezeichnung(buchung)}{PositionText(buchung, position)}: {PruefText.Euro(position.Netto)} netto in „{kategorie}“, bei {grundlagen.PartnerName(buchung.GeschaeftspartnerId)} sonst meist um {PruefText.Euro(Median(betraege))} ({PruefText.Anzahl(buchungen, "Buchung", "Buchungen")}) – {befund.Satz}",
                    [grundlagen.Verweis(buchung)],
                    PositionZusatz(position));
            }
        }
    }

    private static (PruefSchwere Schwere, string Satz)? Befund(decimal betrag, IReadOnlyList<decimal> betraege)
    {
        var median = Median(betraege);
        var groesster = betraege[^1];
        var kleinster = betraege[0];
        var faktor = betrag / median;

        // Where the partner's amounts vary widely (small parts, then a device), even a hundredfold amount may be right.
        var schwere = groesster <= kleinster * HalbwegsFest ? PruefSchwere.BitteAnsehen : PruefSchwere.Hinweis;
        if (faktor >= Faktor100 && betrag >= groesster * 10m)
        {
            return (schwere, $"rund das {PruefText.Zahl(Math.Round(faktor))}-Fache. Wurde ein Betrag in Cent als Euro eingetragen, oder fehlt ein Komma? Bitte mit dem Beleg vergleichen.");
        }

        if (faktor <= 1m / Faktor100 && betrag * 10m <= kleinster)
        {
            return (schwere, $"nur rund 1/{PruefText.Zahl(Math.Round(1m / faktor))} davon. Wurde ein Betrag in Euro als Cent eingetragen? Bitte mit dem Beleg vergleichen.");
        }

        var stetig = groesster <= kleinster * Stetig;
        if (stetig && faktor >= Faktor10Von && faktor <= Faktor10Bis && betrag >= groesster * 3m)
        {
            return (PruefSchwere.Hinweis, "rund das Zehnfache. Ist das Komma an der richtigen Stelle? Bitte mit dem Beleg vergleichen.");
        }

        if (stetig && faktor <= 1m / Faktor10Von && faktor >= 1m / Faktor10Bis && betrag * 3m <= kleinster)
        {
            return (PruefSchwere.Hinweis, "rund ein Zehntel davon. Ist das Komma an der richtigen Stelle? Bitte mit dem Beleg vergleichen.");
        }

        return null;
    }

    internal static decimal Median(IReadOnlyList<decimal> sortiert) =>
        sortiert.Count % 2 == 1 ? sortiert[sortiert.Count / 2] : (sortiert[(sortiert.Count / 2) - 1] + sortiert[sortiert.Count / 2]) / 2m;
}

/// <summary>
/// A price per kWh outside what electricity can cost (T4c): the value the Eigenverbrauch of a Standort is valued with, and the
/// average the feed-in credit notes of its Anlagen pay (their net income divided by the kWh sold). A factor of a hundred – cent
/// as euro – lands far outside. The bounds are plausibility, not tax rules.
/// </summary>
/// <remarks>
/// For the Eigenverbrauch the bounds of its own page (<see cref="EigenverbrauchRechner.PreisMin"/> to
/// <see cref="EigenverbrauchRechner.PreisMax"/>, 2 to 50 Cent net). For the feed-in <see cref="EinspeisungMin"/> to
/// <see cref="EigenverbrauchRechner.PreisMax"/>: market prices for fed-in electricity fell to around a cent in some months,
/// but no year's average is below a cent or above what electricity costs to buy.
/// </remarks>
public sealed class PreisJeKwhRegel() : Pruefregel("PreisJeKwh", "Preis je kWh ungewöhnlich")
{
    public const decimal EinspeisungMin = 0.01m;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var jahr = grundlagen.Umfang.Jahr;
        foreach (var strom in grundlagen.Strom)
        {
            var verweis = PruefVerweis.Of(PruefVerweisArt.Eigenverbrauch, strom.StandortId, $"Eigenverbrauch {jahr}, {strom.StandortName}", jahr: jahr);
            if (strom.WertJeKwh is { } wert && (wert < EigenverbrauchRechner.PreisMin || wert > EigenverbrauchRechner.PreisMax))
            {
                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"Der Eigenverbrauch {jahr} am Standort {strom.StandortName} ist mit {PruefText.Cent(wert)} je kWh bewertet; Strom kostet zwischen {PruefText.Cent(EigenverbrauchRechner.PreisMin)} und {PruefText.Cent(EigenverbrauchRechner.PreisMax)} netto. Ist der Wert in Cent und ohne Umsatzsteuer eingetragen?",
                    [verweis],
                    "Bewertung",
                    Inv($"{wert}"));
            }

            // The feed-in credit notes of the Anlagen at the Standort, net: electricity sold to a reseller.
            var erloese = grundlagen.Buchungen
                .Where(buchung => !buchung.IstVorschlag && buchung.Art == BuchungArt.Einnahme && buchung.TechnischeAnlageId is { } anlage && strom.Anlagen.Contains(anlage))
                .SelectMany(buchung => buchung.Positionen.Where(position => position.Steuerschluessel == RegelwerkBausteine.StromAnWiederverkaeufer))
                .Sum(position => position.Netto);
            if (strom.VerkaufKwh is { } kwh && kwh > 0m && erloese > 0m)
            {
                var preis = erloese / kwh;
                if (preis < EinspeisungMin || preis > EigenverbrauchRechner.PreisMax)
                {
                    yield return Hinweis(
                        PruefSchwere.BitteAnsehen,
                        $"Die Einspeisegutschriften {jahr} der Anlagen am Standort {strom.StandortName} ergeben {PruefText.Cent(preis)} je kWh ({PruefText.Euro(erloese)} netto für {PruefText.Zahl(kwh)} kWh verkauft laut Eigenverbrauch). Üblich sind einige Cent. Stimmt eine Gutschrift um den Faktor 100 nicht, oder die verkaufte Menge?",
                        [verweis],
                        "Einspeisung",
                        Inv($"{Math.Round(preis, 4)}"));
                }
            }
        }
    }
}
