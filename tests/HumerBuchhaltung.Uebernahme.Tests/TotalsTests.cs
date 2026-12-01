namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class TotalsTests
{
    [TestMethod]
    public void TypedTotalThatDoesNotMatch_IsReportedWithItsDifference()
    {
        // The income total was typed over with a number instead of the formula.
        var quartal = Muster.ReadOne(Muster.Quartal(1).Number("D18", 690.60));

        var einnahmen = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D18");
        Assert.IsNull(einnahmen.Formel);
        Assert.AreEqual(Bedeutung.EinnahmenNetto, einnahmen.Bedeutung);
        Assert.AreEqual(690.60m, einnahmen.Wert);
        Assert.AreEqual(Muster.EinnahmenNetto, einnahmen.Berechnet);
        Assert.AreEqual(10.00m, einnahmen.Differenz);
        Assert.IsFalse(einnahmen.Stimmt);
        Assert.IsTrue(einnahmen.Hinweise.Any(hinweis => hinweis.Code == HinweisCode.SummeWeichtAb));
    }

    [TestMethod]
    public void SumRangeThatMissesRows_IsReportedWithTheRowsLeftOut()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Formula("B31", "SUM(F23:F24)"));

        var zahllast = quartal.Kontrollsummen.Single(summe => summe.Zelle == "B31");
        Assert.AreEqual(11.50m, zahllast.Wert);
        Assert.AreEqual(-3.00m, zahllast.Differenz);
        CollectionAssert.AreEqual(
            new[] { "Tabelle1!25", "Tabelle1!26" },
            zahllast.Hinweise.Single(hinweis => hinweis.Code == HinweisCode.BereichUnvollstaendig).Bezug!.ToArray());
    }

    [TestMethod]
    public void RangeThatMissesRowsWithoutTax_StillMatchesButSaysSo()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Formula("B31", "SUM(F23:F25)"));

        var zahllast = quartal.Kontrollsummen.Single(summe => summe.Zelle == "B31");
        Assert.IsTrue(zahllast.Stimmt);
        CollectionAssert.AreEqual(
            new[] { "Tabelle1!26" },
            zahllast.Hinweise.Single(hinweis => hinweis.Code == HinweisCode.BereichUnvollstaendig).Bezug!.ToArray());
    }

    [TestMethod]
    public void StaleCachedFormulaValue_IsUsedAndFlagged()
    {
        // A net amount changed after the last calculation: the workbook still shows the old total.
        var quartal = Muster.ReadOne(Muster.Quartal(1).ChangeAfterCalculation("D7", 125.40));

        var einnahmen = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D18");
        Assert.AreEqual(Muster.EinnahmenNetto, einnahmen.Wert);
        Assert.AreEqual(Muster.EinnahmenNetto + 5.00m, einnahmen.Berechnet);
        Assert.IsTrue(einnahmen.Hinweise.Any(hinweis => hinweis.Code == HinweisCode.FormelNeuberechnungWeichtAb));
        Assert.IsFalse(quartal.Kontrollsummen.Single(summe => summe.Zelle == "F30").Hinweise.Any());
    }

    [TestMethod]
    public void AmountGivenAsFormula_UsesTheCachedResult()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Formula("D24", "54.60-9.10"));

        var materials = quartal.At(24);
        Assert.AreEqual(45.50m, materials.Positionen[0].Netto);
        Assert.IsTrue(materials.Has(HinweisCode.BetragAusFormel));
        Assert.IsFalse(materials.Has(HinweisCode.BetragGerundet));
    }

    [TestMethod]
    public void TotalOfUnknownMeaning_IsShownButNotCompared()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Text("A33", "Summe").Number("C33", 42));

        var unknown = quartal.Kontrollsummen.Single(summe => summe.Zelle == "C33");
        Assert.AreEqual(Bedeutung.Unbekannt, unknown.Bedeutung);
        Assert.IsNull(unknown.Stimmt);
        Assert.IsNull(unknown.Berechnet);
    }
}
