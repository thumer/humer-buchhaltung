using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>What the rule set of a year says about the Abschreibung; the arithmetic itself is tested under Anlagen.</summary>
[TestClass]
public sealed class AbschreibungRegelwerkTests
{
    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void Abschreibung_HandsOutTheRulesOfTheArithmetic_TodaysRules(int jahr)
    {
        var regeln = Regelwerke.ForJahr(jahr).Abschreibung;

        Assert.AreEqual(Abschreibungsregeln.Standard, regeln);
        Assert.AreEqual(Halbjahresregel.Estg, regeln.Halbjahresregel);
        Assert.AreEqual(AbgangsAbschreibung.Halbjahresregel, regeln.Abgang);
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void GeringwertigeWirtschaftsgueter_UpTo1000(int jahr)
    {
        var gwg = Regelwerke.ForJahr(jahr).GeringwertigeWirtschaftsgueter;

        Assert.AreEqual(1_000m, gwg.Grenze);
        Assert.IsTrue(gwg.IsGeringwertig(1_000.00m));
        Assert.IsFalse(gwg.IsGeringwertig(1_000.01m));
    }
}
