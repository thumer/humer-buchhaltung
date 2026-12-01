using System.Globalization;

namespace HumerBuchhaltung.Uebernahme.Tests;

/// <summary>
/// Invented quarterly workbooks laid out like the family's: a heading, a stray column caption,
/// income blocks per site without tax, the income total, the expenses with header, rate and
/// Umsatzsteuer, a tax total without label and a labelled one. All names and amounts are made up.
/// </summary>
internal static class Muster
{
    public const string Abnehmer = "Strom Muster AG";
    public const string Gemeinschaft = "Energiegemeinschaft Beispiel";
    public const string Netz = "Netz Muster GmbH";
    public const string Baumarkt = "Baumarkt Beispiel KG";
    public const string Gasthaus = "Gasthaus Muster";
    public const string Versicherung = "Versicherung Beispiel AG";
    public const string Wiese = "PV-Anlage Musterwiese";
    public const string Hang = "PV-Anlage Beispielhang";

    /// <summary>Income of a standard quarter: 120,40 + 230,15 + 310,05 + 15,20 + 4,80.</summary>
    public const decimal EinnahmenNetto = 680.60m;

    /// <summary>Expenses of a standard quarter: 12,00 + 45,50 + 30,00 + 80,00.</summary>
    public const decimal AusgabenNetto = 167.50m;

    /// <summary>2,40 + 9,10 + 3,00 + 0.</summary>
    public const decimal Vorsteuer = 14.50m;

    private static readonly string[] Abbreviations = ["Jän", "Feb", "März", "April", "Mai", "Juni", "Juli", "Aug", "Sept", "Okt", "Nov", "Dez"];

    public static string FileName(int quartal, int jahr = 2026) =>
        string.Create(CultureInfo.InvariantCulture, $"USTVoranmeldung {quartal}.Quartal {jahr % 100:00}.xlsx");

    /// <summary>The first day of month <paramref name="offset"/> (0 to 2) of the quarter.</summary>
    public static DateOnly Day(int quartal, int offset, int day, int jahr = 2026) => new(jahr, ((quartal - 1) * 3) + 1 + offset, day);

    /// <summary>"Stromerzeugung Dez 25": the month before the payment, as the credit notes name it.</summary>
    public static string Strom(DateOnly paid)
    {
        var month = paid.AddMonths(-1);
        return string.Create(CultureInfo.InvariantCulture, $"Stromerzeugung {Abbreviations[month.Month - 1]} {month.Year % 100:00}");
    }

    public static TestWorkbook Quartal(int quartal, int jahr = 2026, int? headingQuartal = null)
    {
        var first = Day(quartal, 0, 28, jahr);
        var second = Day(quartal, 1, 26, jahr);
        var third = Day(quartal, 2, 28, jahr);
        var previousQuarter = quartal == 1 ? 4 : quartal - 1;
        var previousYear = quartal == 1 ? jahr - 1 : jahr;
        return new TestWorkbook()
            .Text("B1", string.Create(CultureInfo.InvariantCulture, $"Umsatzsteuervoranmeldung {headingQuartal ?? quartal}.Quartal {jahr}"))
            .Text("E4", "MWst")
            .Text("A6", Wiese)
            .Income(7, first, Abnehmer, Strom(first), 120.40)
            .Income(8, second, Abnehmer, Strom(second), 230.15)
            .Income(9, third, Abnehmer, Strom(third), 310.05)
            .Text("A12", Hang)
            .Income(13, first, Abnehmer, Strom(first), 15.20)
            .Income(14, second, Gemeinschaft, string.Create(CultureInfo.InvariantCulture, $"Stromerzeugung Qu{previousQuarter}{previousYear % 100:00}"), 4.80)
            .Formula("G16", "D16+D17")
            .Text("A18", "Einnahmen netto").Formula("D18", "SUM(D5:D17)").Formula("F18", "F16+F17")
            .Text("A21", "Ausgaben:")
            .Text("A22", "Datum").Text("B22", "Name").Text("C22", "Art").Text("D22", "netto").Text("E22", "MWSt-Satz").Text("F22", "MWSt")
            .Expense(23, Day(quartal, 0, 5, jahr), Netz, "Netzkosten Musterwiese", 12.00, 20, 2.40)
            .Expense(24, Day(quartal, 1, 9, jahr), Baumarkt, "Befestigungsmaterial", 45.50, 20, 9.10)
            .Expense(25, Day(quartal, 2, 14, jahr), Gasthaus, "Essen", 30.00, 10, 3.00)
            .Expense(26, Day(quartal, 2, 20, jahr), Versicherung, "Haftpflicht", 80.00, 0, 0)
            .Formula("F30", "SUM(F23:F29)")
            .Text("A31", "FA Zahllast: ").Formula("B31", "SUM(F23:F29)");
    }

    public static UebernahmeDatei Read(TempFolder folder, int jahr = 2026) =>
        YearReader.Read(folder.Path, jahr, new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero)).Datei;

    public static UebernahmeQuartal ReadOne(TestWorkbook workbook, int quartal = 1)
    {
        using var folder = new TempFolder();
        workbook.Save(folder.Path, FileName(quartal));
        return Read(folder).Quartale.Single();
    }

    public static UebernahmeBuchung At(this UebernahmeQuartal quartal, int zeile) =>
        quartal.Buchungen.Single(buchung => buchung.Quelle.Zeile == zeile);

    public static bool Has(this UebernahmeBuchung buchung, HinweisCode code) => buchung.Hinweise.Any(hinweis => hinweis.Code == code);
}
