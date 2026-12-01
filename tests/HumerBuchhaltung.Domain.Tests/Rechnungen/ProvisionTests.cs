using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

[TestClass]
public sealed class ProvisionTests
{
    [TestMethod]
    public void Berechnen_T16_OrderSumTimesRate()
    {
        Assert.AreEqual(600.00m, Provision.Berechnen(20_000m, 3m));
    }

    [TestMethod]
    [DataRow("12345.67", "2.75", "339.51")]
    [DataRow("18450.00", "1.5", "276.75")]
    [DataRow("9999.99", "4.99", "499.00")]
    [DataRow("0.10", "5", "0.01")]
    public void Berechnen_RoundsOnce_Commercially(string summe, string satz, string erwartet)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        Assert.AreEqual(decimal.Parse(erwartet, inv), Provision.Berechnen(decimal.Parse(summe, inv), decimal.Parse(satz, inv)));
    }

    [TestMethod]
    public void Ermitteln_AnAmountSetByHand_WinsAndIsMarked()
    {
        var ergebnis = Provision.Ermitteln(20_000m, 3m, 550m);

        Assert.AreEqual(new ProvisionErgebnis(600m, 550m, true), ergebnis);
    }

    [TestMethod]
    public void Ermitteln_TheSameAmountByHand_IsNoOverride()
    {
        Assert.IsFalse(Provision.Ermitteln(20_000m, 3m, 600m).Ueberschrieben);
    }

    [TestMethod]
    public void Ermitteln_WithoutSumOrRate_HasNoCommission()
    {
        Assert.AreEqual(new ProvisionErgebnis(null, null, false), Provision.Ermitteln(null, 3m, null));
        Assert.AreEqual(new ProvisionErgebnis(null, 250m, true), Provision.Ermitteln(20_000m, null, 250m), "Set by hand without a calculation.");
    }
}
