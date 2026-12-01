using System.Globalization;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>Amounts and days in the sentences of the hints, as the screens show them: „1.234,56 €“ and „29.11.2026“.</summary>
internal static class PruefText
{
    private static readonly CultureInfo Deutsch = CreateDeutsch();

    public static string Euro(decimal betrag) => betrag.ToString("#,##0.00", Deutsch) + " €";

    public static string Datum(DateOnly tag) => tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Zahl(decimal zahl) => zahl.ToString("#,##0.##", Deutsch);

    /// <summary>A price per kWh in Cent: 0,0712 € → „7,12 Cent“.</summary>
    public static string Cent(decimal euroJeKwh) => (euroJeKwh * 100m).ToString("0.0##", Deutsch) + " Cent";

    public static string Anzahl(int anzahl, string einzahl, string mehrzahl) =>
        anzahl.ToString(CultureInfo.InvariantCulture) + " " + (anzahl == 1 ? einzahl : mehrzahl);

    private static CultureInfo CreateDeutsch()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-AT").Clone();

        // As on bank statements and in FinanzOnline: a dot between the thousands, not a blank.
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.NumberFormat.NumberDecimalSeparator = ",";
        return CultureInfo.ReadOnly(culture);
    }
}
