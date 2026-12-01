using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

[TestClass]
public sealed class RechnungsbetraegeTests
{
    [TestMethod]
    public void Berechnen_RoundsEveryPosition_AndSumsTheRoundedPositions()
    {
        // Three lines of 0,03 € at 20 %: each tax is 0,006 €, rounded 0,01 €. Rounding the sum would give 0,02 €.
        var betraege = Rechnungsbetraege.Berechnen([new(1m, 0.03m, 20m), new(1m, 0.03m, 20m), new(1m, 0.03m, 20m)]);

        Assert.AreEqual(0.09m, betraege.Netto);
        Assert.AreEqual(0.03m, betraege.Umsatzsteuer, "The sum of the rounded positions, not the rounded sum.");
        Assert.AreEqual(0.12m, betraege.Brutto);
        Assert.IsTrue(betraege.Positionen.All(position => position.Umsatzsteuer == 0.01m));
    }

    [TestMethod]
    public void Berechnen_QuantityTimesPrice_IsRoundedToTheCentBeforeTheTax()
    {
        var position = Rechnungsbetraege.Berechnen([new(2.5m, 33.33m, 20m)]).Positionen.Single();

        Assert.AreEqual(83.33m, position.Netto, "2,5 × 33,33 = 83,325, commercially 83,33.");
        Assert.AreEqual(16.67m, position.Umsatzsteuer, "16,666 → 16,67.");
        Assert.AreEqual(100.00m, position.Brutto);
    }

    [TestMethod]
    public void Berechnen_GroupsPerRate_HighestFirst()
    {
        var betraege = Rechnungsbetraege.Berechnen([new(1m, 100m, 10m), new(1m, 250m, 20m), new(2m, 25m, 20m)]);

        CollectionAssert.AreEqual(new[] { 20m, 10m }, betraege.JeSteuersatz.Select(satz => satz.SteuersatzProzent).ToArray());
        Assert.AreEqual(new RechnungsSteuersatzSumme(20m, 300m, 60m, 360m), betraege.JeSteuersatz[0]);
        Assert.AreEqual(new RechnungsSteuersatzSumme(10m, 100m, 10m, 110m), betraege.JeSteuersatz[1]);
        Assert.AreEqual(470m, betraege.Brutto);
    }

    [TestMethod]
    public void Berechnen_ForAKleinunternehmer_HasNoTax()
    {
        var betraege = Rechnungsbetraege.Berechnen([new(1m, Provision.Berechnen(20_000m, 3m), 0m)]);

        Assert.AreEqual(600.00m, betraege.Brutto);
        Assert.AreEqual(0m, betraege.Umsatzsteuer);
        Assert.AreEqual(0m, betraege.JeSteuersatz.Single().SteuersatzProzent);
    }

    [TestMethod]
    public void Aus_NegatedPositions_GiveNegatedSums()
    {
        var original = Rechnungsbetraege.Berechnen([new(1m, 480m, 20m)]);
        var storno = Rechnungsbetraege.Aus([.. original.Positionen.Select(position => position with { Netto = -position.Netto, Umsatzsteuer = -position.Umsatzsteuer, Brutto = -position.Brutto })]);

        Assert.AreEqual((-480m, -96m, -576m), (storno.Netto, storno.Umsatzsteuer, storno.Brutto));
    }
}
