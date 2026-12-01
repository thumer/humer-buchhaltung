using System.Globalization;

namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class CellTextTests
{
    [TestMethod]
    [DataRow("Stromerzeugung Dez 25", "2026-01-26", "2025-12-01", "2025-12-31", false)]
    [DataRow("Stromerzeugung März 26", "2026-04-22", "2026-03-01", "2026-03-31", false)]
    [DataRow("Stromerzeugung JUNI 26", "2026-07-21", "2026-06-01", "2026-06-30", false)]
    [DataRow("LieferungJuni 26", "2026-07-14", "2026-06-01", "2026-06-30", false)]
    [DataRow("Stromerzeugung Okt26", "2026-11-20", "2026-10-01", "2026-10-31", false)]
    [DataRow("Stromerzeugung Juli 26 Storno", "2026-10-07", "2026-07-01", "2026-07-31", false)]
    [DataRow("Stromerzeugung Jän", "2024-02-19", "2024-01-01", "2024-01-31", false)]
    [DataRow("Stromerzeugung Dez", "2026-01-12", "2025-12-01", "2025-12-31", false)]
    [DataRow("Stromerzeugung Qu324", "2024-11-04", "2024-07-01", "2024-09-30", false)]
    [DataRow("Einspeisung Okto-Dez23", "2024-01-22", "2023-10-01", "2023-12-31", false)]
    [DataRow("Jän - März 2024", "2024-04-23", "2024-01-01", "2024-03-31", false)]
    [DataRow("Stromerzeugung Juli-Sept24", "2024-10-15", "2024-07-01", "2024-09-30", false)]
    [DataRow("Stromerzeugung Nov - Feb 26", "2026-03-17", "2025-11-01", "2026-02-28", false)]
    [DataRow("Strom NZ 24 und Feb25", "2025-03-19", "2025-02-01", "2025-02-28", true)]
    public void Leistungszeitraum_IsReadFromTheText(string text, string paid, string from, string to, bool unclear)
    {
        var zeitraum = Leistungszeitraum.From(text, DateOnly.Parse(paid, CultureInfo.InvariantCulture));

        Assert.IsNotNull(zeitraum);
        Assert.AreEqual(DateOnly.Parse(from, CultureInfo.InvariantCulture), zeitraum.Von);
        Assert.AreEqual(DateOnly.Parse(to, CultureInfo.InvariantCulture), zeitraum.Bis);
        Assert.AreEqual(unclear, zeitraum.Unklar);
    }

    [TestMethod]
    [DataRow("Netzkosten Musterwiese")]
    [DataRow("Marmelade")]
    [DataRow("Septum")]
    [DataRow("")]
    public void Leistungszeitraum_WithoutMonthIsNull(string text)
    {
        Assert.IsNull(Leistungszeitraum.From(text, new DateOnly(2026, 1, 21)));
    }

    [TestMethod]
    [DataRow("1.234,56", "1234.56")]
    [DataRow("1234,56", "1234.56")]
    [DataRow("12,5 €", "12.5")]
    [DataRow("€ 3,20", "3.20")]
    [DataRow("-13,40", "-13.40")]
    [DataRow("13,40-", "-13.40")]
    [DataRow("1.234", "1234")]
    [DataRow("12.34", "12.34")]
    [DataRow("1 234,00 EUR", "1234.00")]
    public void Amount_IsReadFromText(string text, string expected)
    {
        Assert.IsTrue(CellValues.TryParseAmount(text, out var value));
        Assert.AreEqual(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [TestMethod]
    [DataRow("ca. 5")]
    [DataRow("12,5,3")]
    [DataRow("abc")]
    [DataRow("")]
    public void Amount_ThatIsNoNumberIsRefused(string text)
    {
        Assert.IsFalse(CellValues.TryParseAmount(text, out _));
    }

    [TestMethod]
    [DataRow(0.1 + 0.2, "0.30000000000000004")]
    [DataRow(2.8, "2.8")]
    [DataRow(1.1 * 3, "3.3000000000000003")]
    public void Double_BecomesTheDecimalExcelShows(double value, string expected)
    {
        Assert.AreEqual(decimal.Parse(expected, CultureInfo.InvariantCulture), CellValues.ToDecimal(value));
    }

    [TestMethod]
    [DataRow("Muster  GmbH,", "muster gmbh")]
    [DataRow(" Gasthaus Müller-Öß ", "gasthaus mueller oess")]
    [DataRow("Beispiel,Handel", "beispiel handel")]
    [DataRow("A & B Muster", "a & b muster")]
    public void PartnerName_IsNormalisedForMatching(string name, string expected)
    {
        Assert.AreEqual(expected, PartnerName.Normalize(name));
    }

    [TestMethod]
    [DataRow("Umsatzsteuervoranmeldung 2.Quartal 2026", 2, 2026)]
    [DataRow("USTVoranmeldung 3.Quartal 26", 3, 2026)]
    [DataRow("4. Quartal 25", 4, 2025)]
    public void Quarter_IsReadFromHeadingAndFileName(string text, int quartal, int jahr)
    {
        Assert.AreEqual<(int, int?)?>((quartal, jahr), SheetParser.QuarterIn(text));
    }

    [TestMethod]
    [DataRow("SUM(D5:D17)", 3, 5, 17)]
    [DataRow("sum($F$23:$F$29)", 5, 23, 29)]
    public void SumFormula_IsReadAsRange(string formula, int column, int first, int last)
    {
        Assert.AreEqual(new SumRange(column, first, last), SheetParser.ParseSum(formula));
    }

    [TestMethod]
    [DataRow("D16+D17")]
    [DataRow("SUM(D5:E17)")]
    [DataRow("SUM(D5,D7)")]
    public void OtherFormula_IsNoRange(string formula)
    {
        Assert.IsNull(SheetParser.ParseSum(formula));
    }
}
