using HumerBuchhaltung.Domain.Geldwerte;

namespace HumerBuchhaltung.Domain.Tests.Geldwerte;

[TestClass]
public sealed class RundungTests
{
    [TestMethod]
    [DataRow("10.004", "10.00")]
    [DataRow("10.005", "10.01")]
    [DataRow("10.015", "10.02")]
    [DataRow("-10.005", "-10.01")]
    [DataRow("0", "0.00")]
    public void AufCent_RundetKaufmaennisch(string eingabe, string erwartet)
    {
        var ergebnis = Rundung.AufCent(Dezimal(eingabe));

        Assert.AreEqual(Dezimal(erwartet), ergebnis);
    }

    [TestMethod]
    [DataRow("126.05", "20", "25.21")]
    [DataRow("11.00", "20", "2.20")]
    [DataRow("97.55", "10", "9.76")]
    [DataRow("100.00", "0", "0.00")]
    public void Umsatzsteuer_WirdJePositionAufCentGerundet(string netto, string satz, string erwartet)
    {
        var ergebnis = Rundung.Umsatzsteuer(Dezimal(netto), Dezimal(satz));

        Assert.AreEqual(Dezimal(erwartet), ergebnis);
    }

    [TestMethod]
    public void Umsatzsteuer_LehntNegativenSteuersatzAb()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Rundung.Umsatzsteuer(100m, -1m));
    }

    private static decimal Dezimal(string wert) =>
        decimal.Parse(wert, System.Globalization.CultureInfo.InvariantCulture);
}
