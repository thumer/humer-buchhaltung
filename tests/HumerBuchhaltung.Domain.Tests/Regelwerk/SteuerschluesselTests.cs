using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class SteuerschluesselTests
{
    [TestMethod]
    [DataRow(2025, "USt20", KategorieKind.Einnahme, "20", "000:Net,022:Net,022:Umsatzsteuer")]
    [DataRow(2025, "USt10", KategorieKind.Einnahme, "10", "000:Net,029:Net,029:Umsatzsteuer")]
    [DataRow(2025, "USt0", KategorieKind.Einnahme, "0", "000:Net")]
    [DataRow(2025, "RC", KategorieKind.Einnahme, "0", "000:Net,021:Net")]
    [DataRow(2025, "EVohneUSt", KategorieKind.Einnahme, "0", "")]
    [DataRow(2025, "EVUSt20", KategorieKind.Einnahme, "20", "001:Net,022:Net,022:Umsatzsteuer")]
    [DataRow(2025, "VSt20", KategorieKind.Ausgabe, "20", "060:AbziehbareVorsteuer")]
    [DataRow(2025, "VSt10", KategorieKind.Ausgabe, "10", "060:AbziehbareVorsteuer")]
    [DataRow(2025, "VSt0", KategorieKind.Ausgabe, "0", "")]
    [DataRow(2026, "USt20", KategorieKind.Einnahme, "20", "000:Net,022:Net,022:Umsatzsteuer")]
    [DataRow(2026, "USt10", KategorieKind.Einnahme, "10", "000:Net,029:Net,029:Umsatzsteuer")]
    [DataRow(2026, "RC", KategorieKind.Einnahme, "0", "000:Net,021:Net")]
    [DataRow(2025, "KU", KategorieKind.Einnahme, "0", "")]
    [DataRow(2026, "KU", KategorieKind.Einnahme, "0", "")]
    [DataRow(2026, "EVohneUSt", KategorieKind.Einnahme, "0", "")]
    [DataRow(2026, "EVUSt20", KategorieKind.Einnahme, "20", "001:Net,022:Net,022:Umsatzsteuer")]
    [DataRow(2026, "VSt20", KategorieKind.Ausgabe, "20", "060:AbziehbareVorsteuer")]
    [DataRow(2026, "VSt10", KategorieKind.Ausgabe, "10", "060:AbziehbareVorsteuer")]
    [DataRow(2026, "VSt0", KategorieKind.Ausgabe, "0", "")]
    public void Steuerschluessel_FeedsItsKennzahlen(int jahr, string code, KategorieKind kind, string rate, string zuordnungen)
    {
        var key = Regelwerke.ForJahr(jahr).GetSteuerschluessel(code);

        Assert.AreEqual(kind, key.Kind);
        Assert.AreEqual(decimal.Parse(rate, CultureInfo.InvariantCulture), key.RatePercent);
        Assert.AreEqual(zuordnungen, string.Join(",", key.UvaZuordnungen));
        Assert.IsFalse(string.IsNullOrWhiteSpace(key.Label));
        Assert.IsTrue(key.Explanation.EndsWith('.'), key.Explanation);
    }

    [TestMethod]
    public void Steuerschluessel_2025_HasExactlyTheAcceptedCodesInPickerOrder()
    {
        var codes = Regelwerke.ForJahr(2025).Steuerschluessel.Select(key => key.Code).ToArray();

        CollectionAssert.AreEqual(new[] { "USt20", "USt10", "USt0", "RC", "KU", "EVohneUSt", "EVUSt20", "VSt20", "VSt10", "VSt0", "IGE20" }, codes);
    }

    [TestMethod]
    public void Steuerschluessel_2026_HasNoNullsteuersatz()
    {
        var regelwerk = Regelwerke.ForJahr(2026);

        CollectionAssert.AreEqual(new[] { "USt20", "USt10", "RC", "KU", "EVohneUSt", "EVUSt20", "VSt20", "VSt10", "VSt0", "IGE20" }, regelwerk.Steuerschluessel.Select(key => key.Code).ToArray());
        Assert.IsFalse(regelwerk.TryGetSteuerschluessel("USt0", out _));
        var exception = Assert.ThrowsExactly<KeyNotFoundException>(() => regelwerk.GetSteuerschluessel("USt0"));
        Assert.Contains("2026", exception.Message);
    }

    [TestMethod]
    [DataRow("ust20")]
    [DataRow("MwSt20")]
    [DataRow("")]
    public void GetSteuerschluessel_FailsForAnUnknownCode(string code)
    {
        Assert.ThrowsExactly<KeyNotFoundException>(() => Regelwerke.ForJahr(2026).GetSteuerschluessel(code));
    }

    [TestMethod]
    public void SteuerschluesselFor_SplitsEinnahmenAndAusgaben()
    {
        var regelwerk = Regelwerke.ForJahr(2026);

        CollectionAssert.AreEqual(new[] { "USt20", "USt10", "RC", "KU", "EVohneUSt", "EVUSt20" }, regelwerk.SteuerschluesselFor(KategorieKind.Einnahme).Select(key => key.Code).ToArray());
        CollectionAssert.AreEqual(new[] { "VSt20", "VSt10", "VSt0", "IGE20" }, regelwerk.SteuerschluesselFor(KategorieKind.Ausgabe).Select(key => key.Code).ToArray());
    }

    [TestMethod]
    [DataRow("VSt20", true)]
    [DataRow("VSt10", true)]
    [DataRow("VSt0", false)]
    [DataRow("RC", false)]
    public void AllowsVorsteuerabzug_OnlyForKeysWithVorsteuer(string code, bool expected)
    {
        Assert.AreEqual(expected, Regelwerke.ForJahr(2026).GetSteuerschluessel(code).AllowsVorsteuerabzug);
    }

    [TestMethod]
    [DataRow("USt20", "126.05", "25.21")]
    [DataRow("USt10", "45.45", "4.55")]
    [DataRow("RC", "812.40", "0.00")]
    [DataRow("VSt20", "-25.00", "-5.00")]
    public void CalculateUmsatzsteuer_ProposesTheTaxRoundedToCents(string code, string net, string expected)
    {
        var key = Regelwerke.ForJahr(2026).GetSteuerschluessel(code);

        Assert.AreEqual(Parse(expected), key.CalculateUmsatzsteuer(Parse(net)));
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
