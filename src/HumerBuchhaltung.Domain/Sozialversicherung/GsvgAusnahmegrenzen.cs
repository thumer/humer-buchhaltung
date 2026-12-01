using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Sozialversicherung;

/// <summary>
/// The yearly limits of the exemption of small self-employed persons from the GSVG pension and health insurance
/// (§ 4 Abs. 1 Z 7 GSVG in the version of BGBl. I Nr. 100/2018, checked in the RIS on 1 December 2026): the person must make
/// credible that, per calendar year,
/// <list type="bullet">
/// <item>the turnover from all entrepreneurial activities does not exceed „die Umsatzgrenze des § 6 Abs. 1 Z 27 UStG 1994“
/// – since 2025 55.000 € (SVS, „Kleinunternehmer: Ausnahme von der Pflichtversicherung“; WKO: „Brutto-Umsatz“) – and</item>
/// <item>the income from this activity does not exceed twelve times the amount of § 25 Abs. 4 GSVG, which is the
/// Geringfügigkeitsgrenze of § 5 Abs. 2 ASVG of the year: 2025 and 2026 551,10 € a month, 6.613,20 € a year (SVS).</item>
/// </list>
/// If the conditions are found not to have been met after the year, the exemption falls away for that year in retrospect
/// (§ 4 Abs. 1 Z 7 GSVG, second sentence) and contributions are charged afterwards; a change that matters must be reported
/// within one month (§ 18 GSVG).
/// </summary>
/// <param name="Einkuenfte">The income limit of the year (twelve times the Geringfügigkeitsgrenze).</param>
/// <param name="Umsatz">The turnover limit of the year, the same amount as the Kleinunternehmer limit of the Umsatzsteuer.</param>
public sealed record GsvgAusnahmegrenzen(decimal Einkuenfte, decimal Umsatz)
{
    /// <summary>From this share of a limit on the figure „nähert sich“, as for the Kleinunternehmer counter.</summary>
    public const decimal WarnAnteil = 0.8m;
}

/// <summary>Where a figure stands against its limit.</summary>
public enum GsvgStufe
{
    /// <summary>Below 80 % of the limit.</summary>
    ImRahmen,

    /// <summary>From 80 % of the limit up to the limit itself (at the limit the exemption still holds).</summary>
    NaehertSich,

    /// <summary>Above the limit: the exemption falls away for the whole year.</summary>
    Ueberschritten,
}

/// <summary>One figure against its limit: the amount, the limit, where „nähert sich“ starts, what is left, the level.</summary>
public sealed record GsvgGrenzstand(decimal Betrag, decimal Grenze, decimal Warngrenze, decimal BisZurGrenze, GsvgStufe Stufe);

/// <summary>Both figures of a year; <see cref="Stufe"/> is the worse of the two.</summary>
public sealed record GsvgAusnahmeStand(int Jahr, GsvgGrenzstand Einkuenfte, GsvgGrenzstand Umsatz)
{
    public GsvgStufe Stufe => (GsvgStufe)Math.Max((int)Einkuenfte.Stufe, (int)Umsatz.Stufe);
}

/// <summary>Compares the income and turnover of a year with the limits of its rule set.</summary>
public static class GsvgAusnahmeRechner
{
    /// <param name="einkuenfte">
    /// The income of the year: the result of the Einnahmen-Ausgaben-Rechnung after the Grundfreibetrag, the figure the
    /// Einkommensteuerbescheid shows as Einkünfte from this business (the SVS checks against that Bescheid).
    /// </param>
    /// <param name="umsatz">The turnover of the year as the Kleinunternehmer counter counts it (gross, by the day of the service).</param>
    public static GsvgAusnahmeStand Berechnen(int jahr, GsvgAusnahmegrenzen grenzen, decimal einkuenfte, decimal umsatz)
    {
        ArgumentNullException.ThrowIfNull(grenzen);
        return new GsvgAusnahmeStand(jahr, Stand(einkuenfte, grenzen.Einkuenfte), Stand(umsatz, grenzen.Umsatz));
    }

    private static GsvgGrenzstand Stand(decimal betrag, decimal grenze)
    {
        var warngrenze = MoneyRounding.ToCents(grenze * GsvgAusnahmegrenzen.WarnAnteil);
        var stufe = betrag > grenze ? GsvgStufe.Ueberschritten
            : betrag >= warngrenze ? GsvgStufe.NaehertSich
            : GsvgStufe.ImRahmen;
        return new GsvgGrenzstand(betrag, grenze, warngrenze, grenze - betrag, stufe);
    }
}
