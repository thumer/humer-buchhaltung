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

    [TestMethod]
    [DataRow(-1)]
    [DataRow(13)]
    public void Constructor_MonthsOutsideTheYear_AreRefused(int monate)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Halbjahresregel(monate));
    }
}
