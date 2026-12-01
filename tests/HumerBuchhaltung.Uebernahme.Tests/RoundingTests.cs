namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class RoundingTests
{
    [TestMethod]
    public void AmountWithMoreThanTwoDecimals_IsRoundedToCentsAndFlagged()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 4), Muster.Baumarkt, "Schrauben", 10.005, 20, 2.0049));

        var screws = quartal.At(27);
        Assert.AreEqual(10.01m, screws.Positionen[0].Netto);
        Assert.AreEqual(2.00m, screws.Positionen[0].Umsatzsteuer);
        Assert.AreEqual(12.01m, screws.Positionen[0].Brutto);
        Assert.IsTrue(screws.Has(HinweisCode.BetragGerundet));
    }

    [TestMethod]
    public void BinaryNoiseOfAFormula_IsNoRealDigit()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Formula("D24", "45.4+0.1").Formula("F24", "0.1+0.2+8.8"));

        var materials = quartal.At(24);
        Assert.AreEqual(45.50m, materials.Positionen[0].Netto);
        Assert.AreEqual(9.10m, materials.Positionen[0].Umsatzsteuer);
        Assert.IsFalse(materials.Has(HinweisCode.BetragGerundet));
    }

    [TestMethod]
    public void TaxOneCentOff_IsAcceptedWithANote()
    {
        // 36,45 × 10 % = 3,645, rounded 3,65; the Beleg says 3,64.
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 4), Muster.Gasthaus, "Essen", 36.45, 10, 3.64));

        var meal = quartal.At(27);
        Assert.AreEqual("VSt10", meal.Positionen[0].Steuerschluessel);
        Assert.AreEqual(3.64m, meal.Positionen[0].Umsatzsteuer);
        Assert.AreEqual(3.65m, meal.Positionen[0].UmsatzsteuerGerechnet);
        Assert.IsTrue(meal.Has(HinweisCode.UStCentDifferenz));
        Assert.AreEqual(Stufe.Info, meal.Hinweise.Single().Stufe);
    }

    [TestMethod]
    public void TaxThatFitsNoRate_IsFlaggedAndKeepsTheStatedRate()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 4), Muster.Baumarkt, "Werkzeug", 100.00, 20, 15.00));

        var tool = quartal.At(27);
        Assert.AreEqual("VSt20", tool.Positionen[0].Steuerschluessel);
        Assert.AreEqual(15.00m, tool.Positionen[0].Umsatzsteuer);
        Assert.AreEqual(20.00m, tool.Positionen[0].UmsatzsteuerGerechnet);
        Assert.IsTrue(tool.Has(HinweisCode.UStPasstZuKeinemSatz));
    }

    [TestMethod]
    public void RateColumnThatContradictsTheAmounts_TheAmountsDecide()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 4), Muster.Baumarkt, "Werkzeug", 100.00, 10, 20.00));

        var tool = quartal.At(27);
        Assert.AreEqual("VSt20", tool.Positionen[0].Steuerschluessel);
        Assert.AreEqual(10m, tool.Positionen[0].SatzLautMappe);
        Assert.IsTrue(tool.Has(HinweisCode.SatzspalteWeichtAb));
    }

    [TestMethod]
    public void RateWithoutTax_IsTakenOverWithoutVorsteuer()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 4), Muster.Baumarkt, "Versand", 6.40, 20, 0));

        var shipping = quartal.At(27);
        Assert.AreEqual("VSt0", shipping.Positionen[0].Steuerschluessel);
        Assert.IsTrue(shipping.Has(HinweisCode.SatzOhneUmsatzsteuer));
    }

    [TestMethod]
    public void IncomeWithTax_GetsAnOutputTaxKeyInsteadOfReverseCharge()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Number("F8", 46.03));

        var sale = quartal.At(8);
        Assert.AreEqual("USt20", sale.Positionen[0].Steuerschluessel);
        Assert.AreEqual(276.18m, sale.Positionen[0].Brutto);
        Assert.IsTrue(sale.Has(HinweisCode.UStBeiEinnahme));
    }
}
