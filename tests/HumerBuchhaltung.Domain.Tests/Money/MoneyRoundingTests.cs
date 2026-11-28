using System.Globalization;
using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Tests.Money;

[TestClass]
public sealed class MoneyRoundingTests
{
    [TestMethod]
    [DataRow("10.004", "10.00")]
    [DataRow("10.005", "10.01")]
    [DataRow("10.015", "10.02")]
    [DataRow("-10.005", "-10.01")]
    [DataRow("0", "0.00")]
    public void ToCents_RoundsHalfAwayFromZero(string input, string expected)
    {
        var result = MoneyRounding.ToCents(Parse(input));

        Assert.AreEqual(Parse(expected), result);
    }

    [TestMethod]
    [DataRow("126.05", "20", "25.21")]
    [DataRow("11.00", "20", "2.20")]
    [DataRow("97.55", "10", "9.76")]
    [DataRow("100.00", "0", "0.00")]
    public void Umsatzsteuer_IsRoundedToCentsPerLineItem(string netAmount, string ratePercent, string expected)
    {
        var result = MoneyRounding.Umsatzsteuer(Parse(netAmount), Parse(ratePercent));

        Assert.AreEqual(Parse(expected), result);
    }

    [TestMethod]
    public void Umsatzsteuer_RejectsNegativeRate()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => MoneyRounding.Umsatzsteuer(100m, -1m));
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
