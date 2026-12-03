using HumerBuchhaltung.Application.Regelwerk;

namespace HumerBuchhaltung.Infrastructure.Tests.Buchhaltung;

/// <summary>The amounts the Buchung form shows while typing, from the rule set. Fictitious invoices.</summary>
[TestClass]
public sealed class BetragsvorschlagTests
{
    [TestMethod]
    public void Brutto_IsSplitByTheRateOfTheYear_NetRoundedAndTheTaxTheRest()
    {
        var antwort = Betragsvorschlag.Berechne(2026, [new BetragsEingabe("VSt20", Betragsart.Brutto, 278.40m, null, null)])!;

        Assert.AreEqual(new PositionsBetraege(232.00m, 46.40m, 278.40m, 46.40m, null, null), antwort.Positionen[0]);
    }

    [TestMethod]
    public void Netto_GetsItsTaxPerPosition_AndTheTotalIsMadeOfRoundedPositions()
    {
        var antwort = Betragsvorschlag.Berechne(2026,
        [
            new BetragsEingabe("VSt20", Betragsart.Netto, 10.005m, null, null),
            new BetragsEingabe("VSt10", Betragsart.Netto, 38.18m, null, null),
        ])!;

        Assert.AreEqual(new PositionsBetraege(10.01m, 2.00m, 12.01m, 2.00m, null, null), antwort.Positionen[0]);
        Assert.AreEqual(new PositionsBetraege(38.18m, 3.82m, 42.00m, 3.82m, null, null), antwort.Positionen[1]);
        Assert.AreEqual(new Betraege(48.19m, 5.82m, 54.01m), antwort.Summe);
    }

    [TestMethod]
    public void TaxTypedFromTheBeleg_Counts_AndTheCalculatedOneStaysAsCheck()
    {
        var brutto = Betragsvorschlag.Berechne(2026, [new BetragsEingabe("VSt20", Betragsart.Brutto, 120.00m, 20.01m, null)])!;
        var netto = Betragsvorschlag.Berechne(2026, [new BetragsEingabe("VSt20", Betragsart.Netto, 100.00m, 19.99m, null)])!;

        Assert.AreEqual(new PositionsBetraege(99.99m, 20.01m, 120.00m, 20.00m, null, null), brutto.Positionen[0]);
        Assert.AreEqual(new PositionsBetraege(100.00m, 19.99m, 119.99m, 20.00m, null, null), netto.Positionen[0]);
    }

    [TestMethod]
    public void KeyWithoutRate_CarriesNoTax_EvenWhenOneIsTyped()
    {
        var antwort = Betragsvorschlag.Berechne(2026, [new BetragsEingabe("RC", Betragsart.Brutto, 158.59m, 5.00m, null)])!;

        Assert.AreEqual(new PositionsBetraege(158.59m, 0m, 158.59m, 0m, null, null), antwort.Positionen[0]);
    }

    [TestMethod]
    public void Privatanteil_GivesTheBusinessShareOfNetAndVorsteuer_ButNoVorsteuerWithoutDeduction()
    {
        var antwort = Betragsvorschlag.Berechne(2026,
        [
            new BetragsEingabe("VSt10", Betragsart.Brutto, 42.00m, null, 40m),
            new BetragsEingabe("VSt0", Betragsart.Brutto, 50.00m, null, 50m),
        ])!;

        Assert.AreEqual(22.91m, antwort.Positionen[0]!.BetrieblichNetto);
        Assert.AreEqual(2.29m, antwort.Positionen[0]!.AbziehbareVorsteuer);
        Assert.AreEqual(25.00m, antwort.Positionen[1]!.BetrieblichNetto);
        Assert.AreEqual(0m, antwort.Positionen[1]!.AbziehbareVorsteuer);
    }

    [TestMethod]
    public void Privatanteil_GivesTheShareOfTheGrossAmount_RoundedOnce()
    {
        // 33.33 net and 6.67 tax: the halves round to 16.67 and 3.34, together 20.01; the half of 40.00 is 20.00.
        var antwort = Betragsvorschlag.Berechne(2026, [new BetragsEingabe("VSt20", Betragsart.Brutto, 40.00m, null, 50m)])!;

        Assert.AreEqual(20.00m, antwort.Positionen[0]!.BetrieblichBrutto);
        Assert.AreEqual(16.67m, antwort.Positionen[0]!.BetrieblichNetto);
        Assert.AreEqual(3.34m, antwort.Positionen[0]!.AbziehbareVorsteuer);
    }

    [TestMethod]
    public void IncompletePositions_AndKeysTheYearLacks_GiveNoAmounts_AndAYearWithoutRulesNothing()
    {
        var antwort = Betragsvorschlag.Berechne(2026,
        [
            new BetragsEingabe("USt0", Betragsart.Brutto, 10m, null, null),
            new BetragsEingabe(null, Betragsart.Brutto, 10m, null, null),
            new BetragsEingabe("VSt20", Betragsart.Brutto, null, null, null),
            new BetragsEingabe("VSt20", Betragsart.Brutto, 12m, null, null),
        ])!;

        CollectionAssert.AreEqual(new PositionsBetraege?[] { null, null, null, new(10m, 2m, 12m, 2m, null, null) }, antwort.Positionen.ToArray());
        Assert.AreEqual(new Betraege(10m, 2m, 12m), antwort.Summe);
        Assert.IsNull(Betragsvorschlag.Berechne(2023, []));
    }
}
