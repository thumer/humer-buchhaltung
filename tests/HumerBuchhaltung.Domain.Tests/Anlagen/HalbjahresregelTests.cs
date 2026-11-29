using System.Globalization;
using HumerBuchhaltung.Domain.Anlagen;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class HalbjahresregelTests
{
    [TestMethod]
    [DataRow(2026, 6, 30, false)]
    [DataRow(2026, 7, 1, true)]
    [DataRow(2026, 1, 1, false)]
    [DataRow(2026, 12, 31, true)]
    public void NurHalbeJahresabschreibung_PutIntoOperation_HalfFrom1July(int jahr, int monat, int tag, bool halb)
    {
        var inbetriebnahme = new DateOnly(jahr, monat, tag);

        var result = Halbjahresregel.Estg.NurHalbeJahresabschreibung(inbetriebnahme, new DateOnly(jahr, 12, 31));

        Assert.AreEqual(halb, result);
    }

    [TestMethod]
    [DataRow(6, 30, true)]
    [DataRow(7, 1, false)]
    public void NurHalbeJahresabschreibung_Abgang_HalfUntil30June(int monat, int tag, bool halb)
    {
        var result = Halbjahresregel.Estg.NurHalbeJahresabschreibung(new DateOnly(2026, 1, 1), new DateOnly(2026, monat, tag));

        Assert.AreEqual(halb, result);
    }

    /// <summary>Put into operation and leaving in the same year: only the months of use count.</summary>
    [TestMethod]
    [DataRow("2026-02-01", "2026-09-15", false)]
    [DataRow("2026-03-01", "2026-08-31", true)]
    [DataRow("2026-03-01", "2026-09-01", false)]
    public void NurHalbeJahresabschreibung_InAndOutInOneYear_FullOnlyForMoreThanSixMonths(string von, string bis, bool halb)
    {
        var result = Halbjahresregel.Estg.NurHalbeJahresabschreibung(D(von), D(bis));

        Assert.AreEqual(halb, result);
    }

    [TestMethod]
    public void NurHalbeJahresabschreibung_Keine_AlwaysFull()
    {
        Assert.IsFalse(Halbjahresregel.Keine.NurHalbeJahresabschreibung(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31)));
    }

    [TestMethod]
    public void Berechnen_WithoutHalbjahresregel_FullFirstYear()
    {
        var regeln = Abschreibungsregeln.Standard with { Halbjahresregel = Halbjahresregel.Keine };

        var plan = Abschreibungsplan.Berechnen(Beispiele.Speicher(), regeln);

        Assert.IsFalse(plan.HalbeAbschreibungImErstenJahr);
        Assert.AreEqual(887.78m, plan.Jahre[0].Abschreibung);
        Assert.AreEqual(2031, plan.LetztesJahr);
    }

    /// <summary>Half of the rounded yearly amount, rounded again: 1.234,57 / 2 = 617,285 → 617,29.</summary>
    [TestMethod]
    public void Berechnen_HalfFirstYear_HalvesTheRoundedYearlyAmount_FullSecondYear_NothingBeforeOrAfterTheAbgang()
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(12_345.70m, D("2026-07-01"), 10, Abgangsdatum: D("2030-07-01")));

        Assert.AreEqual(1_234.57m, plan.Jahresbetrag);
        Assert.AreEqual(617.29m, plan.ZeileIm(2026).Abschreibung);
        Assert.AreEqual(1_234.57m, plan.ZeileIm(2027).Abschreibung);
        Assert.AreEqual(1_234.57m, plan.ZeileIm(2030).Abschreibung, "Used for more than six months in the year of the Abgang: full.");
        Assert.AreEqual(AnlageVerlauf.NochNichtInBetrieb, plan.VerlaufIm(2025));
        Assert.AreEqual(0m, plan.ZeileIm(2025).Abschreibung);
        Assert.AreEqual(AnlageVerlauf.Ausgeschieden, plan.VerlaufIm(2031));
        Assert.AreEqual(0m, plan.ZeileIm(2031).Abschreibung);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(13)]
    public void Constructor_MonthsOutsideTheYear_AreRefused(int monate)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Halbjahresregel(monate));
    }

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
