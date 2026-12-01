namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class StornoTests
{
    [TestMethod]
    public void CancelledCreditNote_IsLinkedToItsOriginalAndToTheOneIssuedAgain()
    {
        using var folder = new TempFolder();

        // Q2 holds the May credit note (row 9); Q3 cancels it and issues it again with another amount.
        Muster.Quartal(2).Save(folder.Path, Muster.FileName(2));
        Muster.Quartal(3)
            .Income(10, new DateOnly(2026, 8, 5), Muster.Abnehmer, "Stromerzeugung Mai 26 Storno", -310.05)
            .Income(11, new DateOnly(2026, 9, 3), Muster.Abnehmer, "Stromerzeugung Mai 26", 320.00)
            .Save(folder.Path, Muster.FileName(3));

        var datei = Muster.Read(folder);

        var original = datei.Quartale[0].At(9);
        var storno = datei.Quartale[1].At(10);
        var again = datei.Quartale[1].At(11);
        Assert.AreEqual("2026-Q2/Tabelle1/9", original.Key);
        Assert.AreEqual(original.Key, storno.Storno!.StornoVon);
        Assert.AreEqual(storno.Key, original.Storno!.StorniertDurch);
        Assert.AreEqual(again.Key, original.Storno.ErsetztDurch);
        Assert.AreEqual(original.Key, again.Storno!.Ersetzt);
        Assert.IsTrue(storno.Has(HinweisCode.StornoErkannt));
        Assert.IsTrue(again.Has(HinweisCode.Neuausstellung));
        Assert.AreEqual(-310.05m, storno.Positionen[0].Netto);
        Assert.AreEqual("RC", storno.Positionen[0].Steuerschluessel);
        Assert.AreEqual(new DateOnly(2026, 5, 31), storno.Leistungsdatum);

        // The quarter's own income total includes the Storno, like the workbook does.
        Assert.AreEqual(Muster.EinnahmenNetto - 310.05m + 320.00m, datei.Quartale[1].Berechnet.EinnahmenNetto);
    }

    [TestMethod]
    public void NegativeRowWithoutClearOriginal_StaysAPlainTransactionWithANote()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(3)
            .Income(10, new DateOnly(2026, 8, 6), Muster.Abnehmer, "Stromerzeugung Feb 26 Storno", -99.99)
            .Expense(27, new DateOnly(2026, 8, 12), Muster.Netz, "Jahresabrechnung Gutschrift", -13.40, 20, -2.68),
            quartal: 3);

        var storno = quartal.At(10);
        Assert.IsNull(storno.Storno);
        Assert.IsTrue(storno.Has(HinweisCode.StornoOhneOriginal));
        var credit = quartal.At(27);
        Assert.IsNull(credit.Storno);
        Assert.IsTrue(credit.Has(HinweisCode.NegativerBetrag));
        Assert.AreEqual("VSt20", credit.Positionen[0].Steuerschluessel);
        Assert.AreEqual(-2.68m, credit.Positionen[0].Umsatzsteuer);
        Assert.AreEqual(-16.08m, credit.Positionen[0].Brutto);
    }

    [TestMethod]
    public void TwoPossibleOriginals_NoLinkIsGuessed()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1)
            .Income(10, new DateOnly(2026, 3, 28), Muster.Abnehmer, "Stromerzeugung Dez 25", 120.40)
            .Income(11, new DateOnly(2026, 3, 30), Muster.Abnehmer, "Stromerzeugung Dez 25 Storno", -120.40));

        Assert.IsNull(quartal.At(11).Storno);
        Assert.IsTrue(quartal.At(11).Has(HinweisCode.StornoOhneOriginal));
        Assert.IsNull(quartal.At(7).Storno);
    }

    [TestMethod]
    public void SameRowInTwoQuarters_IsMarkedAsPossibleDuplicateOnBoth()
    {
        using var folder = new TempFolder();
        Muster.Quartal(1).Expense(27, new DateOnly(2026, 2, 17), Muster.Baumarkt, "Abo", 18.00, 20, 3.60).Save(folder.Path, Muster.FileName(1));
        Muster.Quartal(2).Expense(27, new DateOnly(2026, 2, 17), Muster.Baumarkt, "Abo", 18.00, 20, 3.60).Save(folder.Path, Muster.FileName(2));

        var datei = Muster.Read(folder);

        var first = datei.Quartale[0].At(27);
        var second = datei.Quartale[1].At(27);
        CollectionAssert.AreEqual(new[] { second.Key }, first.Hinweise.Single(hinweis => hinweis.Code == HinweisCode.MoeglichesDuplikat).Bezug!.ToArray());
        CollectionAssert.AreEqual(new[] { first.Key }, second.Hinweise.Single(hinweis => hinweis.Code == HinweisCode.MoeglichesDuplikat).Bezug!.ToArray());
        Assert.IsTrue(second.Has(HinweisCode.DatumAusserhalbQuartal));
    }

    [TestMethod]
    public void SameDayAndPartner_IsNotedAsPossiblyOneBeleg()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Expense(27, new DateOnly(2026, 3, 14), Muster.Gasthaus, "Getränke", 8.00, 20, 1.60));

        Assert.IsTrue(quartal.At(25).Has(HinweisCode.GleicherTagUndPartner));
        Assert.IsTrue(quartal.At(27).Has(HinweisCode.GleicherTagUndPartner));
        Assert.AreEqual(Stufe.Info, quartal.At(27).Hinweise.Single(hinweis => hinweis.Code == HinweisCode.GleicherTagUndPartner).Stufe);
    }
}
