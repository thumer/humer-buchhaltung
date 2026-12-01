using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class KilometergeldTests
{
    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void Kilometergeld_HasTheRatesOfTheYear(int jahr)
    {
        var kilometergeld = Regelwerke.ForJahr(jahr).Kilometergeld;

        Assert.AreEqual(0.50m, kilometergeld.RatePerKm);
        Assert.AreEqual(0.15m, kilometergeld.MitfahrerSurchargePerKm);
        Assert.AreEqual(30_000, kilometergeld.MaxKmPerJahr);
    }

    [TestMethod]
    [DataRow("42", 0, "21.00")]
    [DataRow("42", 1, "27.30")]
    [DataRow("42", 2, "33.60")]
    [DataRow("12.33", 1, "8.01")]
    [DataRow("0.7", 0, "0.35")]
    [DataRow("0", 3, "0.00")]
    public void CalculateFahrt_AddsTheSurchargePerPassengerAndRoundsPerTrip(string km, int mitfahrer, string expected)
    {
        var amount = Regelwerke.ForJahr(2026).Kilometergeld.CalculateFahrt(Parse(km), mitfahrer);

        Assert.AreEqual(Parse(expected), amount);
    }

    [TestMethod]
    public void CalculateFahrt_RejectsNegativeInput()
    {
        var kilometergeld = Regelwerke.ForJahr(2026).Kilometergeld;

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => kilometergeld.CalculateFahrt(-1m, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => kilometergeld.CalculateFahrt(10m, -1));
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
