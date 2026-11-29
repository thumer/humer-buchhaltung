using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class HalbjahresregelTests
{
    [TestMethod]
    [DataRow("2026-01-01", false)]
    [DataRow("2026-06-30", false)]
    [DataRow("2026-07-01", true)]
    [DataRow("2026-12-31", true)]
    public void IsHalfInFirstYear_WhenPutIntoOperationInTheSecondHalf(string inbetriebnahme, bool expected)
    {
        Assert.AreEqual(expected, Halbjahresregel.IsHalfInFirstYear(D(inbetriebnahme)));
    }

    [TestMethod]
    [DataRow(2025, "2026-03-01", null, AbschreibungAnteil.Keiner)]
    [DataRow(2026, "2026-06-30", null, AbschreibungAnteil.Ganz)]
    [DataRow(2026, "2026-07-01", null, AbschreibungAnteil.Halb)]
    [DataRow(2027, "2026-07-01", null, AbschreibungAnteil.Ganz)]
    [DataRow(2030, "2026-07-01", "2030-06-30", AbschreibungAnteil.Halb)]
    [DataRow(2030, "2026-07-01", "2030-07-01", AbschreibungAnteil.Ganz)]
    [DataRow(2031, "2026-07-01", "2030-07-01", AbschreibungAnteil.Keiner)]
    [DataRow(2026, "2026-02-01", "2026-09-15", AbschreibungAnteil.Ganz)]
    [DataRow(2026, "2026-03-01", "2026-08-31", AbschreibungAnteil.Halb)]
    public void AnteilForJahr_GivesFullOnlyForMoreThanSixMonthsOfUse(int jahr, string inbetriebnahme, string? ausscheiden, AbschreibungAnteil expected)
    {
        var anteil = Halbjahresregel.AnteilForJahr(jahr, D(inbetriebnahme), ausscheiden is null ? null : D(ausscheiden));

        Assert.AreEqual(expected, anteil);
    }

    [TestMethod]
    public void AnteilForJahr_RejectsLeavingBeforeOperation()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Halbjahresregel.AnteilForJahr(2026, D("2026-05-01"), D("2026-04-30")));
    }

    [TestMethod]
    [DataRow("1234.57", AbschreibungAnteil.Ganz, "1234.57")]
    [DataRow("1234.57", AbschreibungAnteil.Halb, "617.29")]
    [DataRow("1234.57", AbschreibungAnteil.Keiner, "0")]
    public void Apply_HalvesAndRoundsToCents(string jahresbetrag, AbschreibungAnteil anteil, string expected)
    {
        Assert.AreEqual(Parse(expected), Halbjahresregel.Apply(Parse(jahresbetrag), anteil));
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void Abschreibung_GeringwertigeWirtschaftsgueterUpTo1000(int jahr)
    {
        var regeln = Regelwerke.ForJahr(jahr).Abschreibung;

        Assert.AreEqual(1_000m, regeln.GeringwertigeWirtschaftsgueterGrenze);
        Assert.IsTrue(regeln.IsGeringwertig(1_000.00m));
        Assert.IsFalse(regeln.IsGeringwertig(1_000.01m));
    }

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
