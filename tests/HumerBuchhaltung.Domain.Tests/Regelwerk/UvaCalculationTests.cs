using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>Fictitious, but built like a quarter of the PV-Firma: credit notes for electricity, a few sales and expenses.</summary>
[TestClass]
public sealed class UvaCalculationTests
{
    private static readonly Guid StromJuli = Guid.NewGuid();
    private static readonly Guid StromAugust = Guid.NewGuid();
    private static readonly Guid StromSeptember = Guid.NewGuid();
    private static readonly Guid Wechselrichter = Guid.NewGuid();
    private static readonly Guid Verpflegung = Guid.NewGuid();
    private static readonly Guid StornoVerkauf = Guid.NewGuid();
    private static readonly Guid Wartung = Guid.NewGuid();
    private static readonly Guid Mobilfunk = Guid.NewGuid();
    private static readonly Guid Speisen = Guid.NewGuid();
    private static readonly Guid Versicherung = Guid.NewGuid();
    private static readonly Guid StornoWartung = Guid.NewGuid();

    private static readonly UvaPosition[] Quartal =
    [
        new(StromJuli, "RC", 812.40m, 0m),
        new(StromAugust, "RC", 934.17m, 0m),
        new(StromSeptember, "RC", 701.55m, 0m),
        new(Wechselrichter, "USt20", 250.00m, 50.00m),
        new(Verpflegung, "USt10", 45.45m, 4.55m),
        new(StornoVerkauf, "USt20", -120.00m, -24.00m),
        new(Wartung, "VSt20", 380.00m, 76.00m),
        new(Mobilfunk, "VSt20", 59.85m, 11.97m, PrivatanteilPercent: 40m),
        new(Speisen, "VSt10", 38.18m, 3.82m),
        new(Versicherung, "VSt0", 89.40m, 0m),
        new(StornoWartung, "VSt20", -25.00m, -5.00m),
    ];

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void CalculateUva_WorkedQuarter_GivesEveryFigureToTheCent(int jahr)
    {
        var uva = Regelwerke.ForJahr(jahr).CalculateUva(Quartal);

        Assert.AreEqual(jahr, uva.Jahr);
        Assert.AreEqual(2623.57m, uva.Get("000").Amount);
        Assert.AreEqual(2448.12m, uva.Get("021").Amount);
        Assert.AreEqual(130.00m, uva.Get("022").Amount);
        Assert.AreEqual(26.00m, uva.Get("022").Steuer);
        Assert.AreEqual(45.45m, uva.Get("029").Amount);
        Assert.AreEqual(4.55m, uva.Get("029").Steuer);
        Assert.AreEqual(82.00m, uva.Get("060").Amount);
        Assert.AreEqual(-51.45m, uva.Get("095").Amount);
        Assert.AreEqual(new UvaErgebnis(UvaErgebnisArt.Guthaben, 51.45m), uva.Ergebnis);
        Assert.AreEqual("Guthaben 51,45 €", uva.Ergebnis.Display);
    }

    [TestMethod]
    public void CalculateUva_WorkedQuarter_BalancesLikeTheForm()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(Quartal);

        // 000 minus 021 is what is taxed at 20 % and 10 %.
        Assert.AreEqual(uva.Get("000").Amount - uva.Get("021").Amount, uva.Get("022").Amount + uva.Get("029").Amount);
        Assert.AreEqual(uva.Get("022").Steuer!.Value + uva.Get("029").Steuer!.Value - uva.Get("060").Amount, uva.Get("095").Amount);
    }

    [TestMethod]
    public void CalculateUva_WorkedQuarter_ShowsThePositionsBehindEachFigure()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(Quartal);

        CollectionAssert.AreEqual(new[] { StromJuli, StromAugust, StromSeptember }, uva.Get("021").Posten.Select(posten => posten.PositionId).ToArray());
        CollectionAssert.AreEqual(new[] { Wechselrichter, StornoVerkauf }, uva.Get("022").SteuerPosten.Select(posten => posten.PositionId).ToArray());
        CollectionAssert.AreEqual(
            new[] { new UvaPosten(Wartung, 76.00m), new UvaPosten(Mobilfunk, 7.18m), new UvaPosten(Speisen, 3.82m), new UvaPosten(StornoWartung, -5.00m) },
            uva.Get("060").Posten.ToArray());
        CollectionAssert.AreEqual(
            new[] { Wechselrichter, Verpflegung, StornoVerkauf, Wartung, Mobilfunk, Speisen, StornoWartung },
            uva.Get("095").Posten.Select(posten => posten.PositionId).ToArray());
        foreach (var wert in uva.Kennzahlen)
        {
            Assert.AreEqual(wert.Amount, wert.Posten.Sum(posten => posten.Amount), wert.Nummer);
            Assert.AreEqual(wert.Steuer ?? 0m, wert.SteuerPosten.Sum(posten => posten.Amount), wert.Nummer);
        }
    }

    [TestMethod]
    public void CalculateUva_ExpenseWithoutVorsteuer_EntersNoKennzahl()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(Quartal);

        Assert.IsFalse(uva.Kennzahlen.Any(wert => wert.Posten.Concat(wert.SteuerPosten).Any(posten => posten.PositionId == Versicherung)));
    }

    [TestMethod]
    public void CalculateUva_OnlyReverseChargeAndVorsteuer_IsAGuthaben()
    {
        var uva = Regelwerke.ForJahr(2025).CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "RC", 7800.00m, 0m),
            new UvaPosition(Guid.NewGuid(), "VSt20", 1400.00m, 280.00m),
        ]);

        Assert.AreEqual(7800.00m, uva.Get("000").Amount);
        Assert.AreEqual(7800.00m, uva.Get("021").Amount);
        Assert.AreEqual(0m, uva.Get("022").Amount);
        Assert.AreEqual(280.00m, uva.Get("060").Amount);
        Assert.AreEqual(-280.00m, uva.Get("095").Amount);
        Assert.AreEqual(UvaErgebnisArt.Guthaben, uva.Ergebnis.Art);
        Assert.AreEqual(280.00m, uva.Ergebnis.Amount);
        Assert.AreEqual("Guthaben 280,00 €", uva.Ergebnis.Display);
    }

    [TestMethod]
    public void CalculateUva_MoreTaxThanVorsteuer_IsAZahllast()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "USt20", 6400.00m, 1280.00m),
            new UvaPosition(Guid.NewGuid(), "VSt20", 230.00m, 46.00m),
        ]);

        Assert.AreEqual(1234.00m, uva.Get("095").Amount);
        Assert.AreEqual(new UvaErgebnis(UvaErgebnisArt.Zahllast, 1234.00m), uva.Ergebnis);
        Assert.AreEqual("Zahllast 1.234,00 €", uva.Ergebnis.Display);
    }

    [TestMethod]
    public void CalculateUva_NoPositions_IsAZahllastOfZeroWithAllKennzahlen()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva([]);

        Assert.HasCount(12, uva.Kennzahlen);
        Assert.IsTrue(uva.Kennzahlen.All(wert => wert.Amount == 0m));
        Assert.AreEqual("Zahllast 0,00 €", uva.Ergebnis.Display);
    }

    [TestMethod]
    public void CalculateUva_RoundsThePrivatanteilPerPositionNotOnTheSum()
    {
        // 30 % private: 3.35 × 70 % = 2.345 → 2.35 per position, 4.70 together.
        // Rounding the sum instead would give 6.70 × 70 % = 4.69.
        var uva = Regelwerke.ForJahr(2026).CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "VSt20", 16.75m, 3.35m, PrivatanteilPercent: 30m),
            new UvaPosition(Guid.NewGuid(), "VSt20", 16.75m, 3.35m, PrivatanteilPercent: 30m),
        ]);

        Assert.AreEqual(4.70m, uva.Get("060").Amount);
        Assert.AreEqual(-4.70m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void CalculateUva_RoundsAmountsWithAFloatingRestToCents()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Guid.NewGuid(), "USt20", 100.004m, 20.005m)]);

        Assert.AreEqual(100.00m, uva.Get("022").Amount);
        Assert.AreEqual(20.01m, uva.Get("022").Steuer);
    }

    [TestMethod]
    public void CalculateUva_StornoOfAPrivateShareRoundsSymmetrically()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "VSt20", 59.85m, 11.97m, PrivatanteilPercent: 40m),
            new UvaPosition(Guid.NewGuid(), "VSt20", -59.85m, -11.97m, PrivatanteilPercent: 40m),
        ]);

        Assert.AreEqual(0m, uva.Get("060").Amount);
    }

    [TestMethod]
    public void CalculateUva_RejectsAPrivatanteilOnAnEinnahme()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Regelwerke.ForJahr(2026).CalculateUva(
            [new UvaPosition(Guid.NewGuid(), "USt20", 100m, 20m, PrivatanteilPercent: 10m)]));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(101)]
    public void CalculateUva_RejectsAPrivatanteilOutsideZeroToHundred(int percent)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Regelwerke.ForJahr(2026).CalculateUva(
            [new UvaPosition(Guid.NewGuid(), "VSt20", 100m, 20m, PrivatanteilPercent: percent)]));
    }

    [TestMethod]
    [DataRow("RC")]
    [DataRow("VSt0")]
    public void CalculateUva_RejectsUmsatzsteuerOnAKeyWithoutOne(string code)
    {
        // The tax would otherwise fall silently out of every figure.
        Assert.ThrowsExactly<ArgumentException>(() => Regelwerke.ForJahr(2026).CalculateUva(
            [new UvaPosition(Guid.NewGuid(), code, 100m, 20m)]));
    }

    [TestMethod]
    public void CalculateUva_RejectsAKeyUnknownInThatYear()
    {
        Assert.ThrowsExactly<KeyNotFoundException>(() => Regelwerke.ForJahr(2026).CalculateUva(
            [new UvaPosition(Guid.NewGuid(), "USt0", 100m, 0m)]));
    }

    [TestMethod]
    public void CalculateUva_2025_PutsTheNullsteuersatzIntoKennzahl000Only()
    {
        var uva = Regelwerke.ForJahr(2025).CalculateUva([new UvaPosition(Guid.NewGuid(), "USt0", 4100.00m, 0m)]);

        Assert.AreEqual(4100.00m, uva.Get("000").Amount);
        Assert.AreEqual(0m, uva.Get("021").Amount);
        Assert.AreEqual(0m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void UvaErgebnis_RejectsANegativeAmount()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new UvaErgebnis(UvaErgebnisArt.Guthaben, -1m));
    }

    [TestMethod]
    [DataRow("0", UvaErgebnisArt.Zahllast, "0")]
    [DataRow("0.01", UvaErgebnisArt.Zahllast, "0.01")]
    [DataRow("-0.01", UvaErgebnisArt.Guthaben, "0.01")]
    public void UvaErgebnis_FromKennzahl095_NamesTheDirection(string signed, UvaErgebnisArt art, string amount)
    {
        var ergebnis = UvaErgebnis.FromKennzahl095(decimal.Parse(signed, System.Globalization.CultureInfo.InvariantCulture));

        Assert.AreEqual(art, ergebnis.Art);
        Assert.AreEqual(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), ergebnis.Amount);
        Assert.AreEqual(decimal.Parse(signed, System.Globalization.CultureInfo.InvariantCulture), ergebnis.SignedAmount);
    }

    [TestMethod]
    public void StornoOfA2025Position_WithAKey2026NoLongerHas_MirrorsItsOriginalInTheKennzahlenOf2026()
    {
        // Arrange: a fictitious supply at 0 % (USt0, 2025 only) of 2.400 € net, cancelled in February 2026.
        var storno = new UvaPosition(Guid.NewGuid(), "USt0", -2_400.00m, 0m, SchluesselJahr: 2025);

        // Act
        var uva = Regelwerke.ForJahr(2026).CalculateUva([storno]);

        // Assert: the original went into 000 only; the Storno takes it out of 000 in 2026 and touches nothing else. Alone in
        // its period it makes 000 negative, which is reported as zero (no tax, so nothing in 090).
        Assert.AreEqual((0m, -2_400.00m), (uva.Get("000").Amount, uva.Get("000").RechnerischBetrag));
        Assert.AreEqual(0m, uva.Get("090").Amount);
        Assert.AreEqual(0m, uva.Get("022").Amount);
        Assert.AreEqual(0m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void PositionWithA2025Key_WithoutTheYearOfItsOriginal_IsStillRefusedIn2026()
    {
        Assert.ThrowsExactly<KeyNotFoundException>(() => Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Guid.NewGuid(), "USt0", 100m, 0m)]));
    }

    [TestMethod]
    public void KannStornoAbbilden_IsTrueWhenEveryKennzahlOfTheKeyIsInTheForm()
    {
        Assert.IsTrue(Regelwerke.ForJahr(2026).KannStornoAbbilden(Regelwerke.ForJahr(2025).GetSteuerschluessel("USt0")));
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void InnergemeinschaftlicherErwerb_Reports070And072AndDeductsTheSameTaxIn065_TheZahllastStays(int jahr)
    {
        // Arrange: parts from a fictitious supplier in Germany, 640,00 € net, no Umsatzsteuer on the invoice.
        var erwerb = new UvaPosition(Guid.NewGuid(), "IGE20", 640.00m, 0m);

        // Act
        var uva = Regelwerke.ForJahr(jahr).CalculateUva([erwerb]);

        // Assert
        Assert.AreEqual(640.00m, uva.Get("070").Amount);
        Assert.AreEqual(640.00m, uva.Get("072").Amount);
        Assert.AreEqual(128.00m, uva.Get("072").Steuer);
        Assert.AreEqual(128.00m, uva.Get("065").Amount);
        Assert.AreEqual(0m, uva.Get("060").Amount);
        Assert.AreEqual(0m, uva.Get("095").Amount, "Fully deductible: nothing to pay, but reported.");
    }

    [TestMethod]
    public void InnergemeinschaftlicherErwerb_RoundsTheErwerbsteuerPerPosition_ToTheCent()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Guid.NewGuid(), "IGE20", 333.33m, 0m), new UvaPosition(Guid.NewGuid(), "IGE20", 0.03m, 0m)]);

        // 66,666 → 66,67 and 0,006 → 0,01: the sum of the rounded positions, not 66,67 of 333,36.
        Assert.AreEqual(333.36m, uva.Get("070").Amount);
        Assert.AreEqual(66.68m, uva.Get("072").Steuer);
        Assert.AreEqual(66.68m, uva.Get("065").Amount);
    }

    [TestMethod]
    public void InnergemeinschaftlicherErwerb_WithAPrivatanteil_ReducesOnly065_AndThatRemainsToPay()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Guid.NewGuid(), "IGE20", 333.33m, 0m, PrivatanteilPercent: 40m)]);

        // Erwerbsteuer 66,67 owed in full; deductible 60 % = 40,002 → 40,00; Zahllast 26,67.
        Assert.AreEqual(333.33m, uva.Get("072").Amount);
        Assert.AreEqual(66.67m, uva.Get("072").Steuer);
        Assert.AreEqual(40.00m, uva.Get("065").Amount);
        Assert.AreEqual(26.67m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void InnergemeinschaftlicherErwerb_TogetherWithOtherVorsteuer_AndAStorno_KeepsEachKennzahl()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "VSt20", 380.00m, 76.00m),
            new UvaPosition(Guid.NewGuid(), "IGE20", 640.00m, 0m),
            new UvaPosition(Guid.NewGuid(), "IGE20", -150.00m, 0m),
        ]);

        Assert.AreEqual(76.00m, uva.Get("060").Amount);
        Assert.AreEqual(490.00m, uva.Get("070").Amount);
        Assert.AreEqual(98.00m, uva.Get("072").Steuer, "128,00 less the cancelled 30,00.");
        Assert.AreEqual(98.00m, uva.Get("065").Amount);
        Assert.AreEqual(-76.00m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void InnergemeinschaftlicherErwerb_WithUmsatzsteuerOnTheBeleg_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Guid.NewGuid(), "IGE20", 640.00m, 128.00m)]));
    }

    [TestMethod]
    public void KannVorsteuerNachholen_OnlyAPositiveVorsteuerWithoutOtherKennzahlen()
    {
        var regelwerk = Regelwerke.ForJahr(2026);
        UvaPosition P(string code, decimal net, decimal ust) => new(Guid.NewGuid(), code, net, ust);

        Assert.IsTrue(regelwerk.KannVorsteuerNachholen([P("VSt20", 100.00m, 20.00m), P("VSt0", 10.00m, 0m)]), "Vorsteuer only.");
        Assert.IsFalse(regelwerk.KannVorsteuerNachholen([P("VSt20", -100.00m, -20.00m)]), "A credit note reduces the Vorsteuer: money owed.");
        Assert.IsTrue(regelwerk.KannVorsteuerNachholen([P("VSt20", 100.00m, 20.00m), P("VSt20", -40.00m, -8.00m)]), "In total still a Vorsteuer.");
        Assert.IsFalse(regelwerk.KannVorsteuerNachholen([P("IGE20", 100.00m, 0m)]), "Creates Erwerbsteuer.");
        Assert.IsFalse(regelwerk.KannVorsteuerNachholen([P("USt20", 100.00m, 20.00m)]), "An Einnahme feeds a Bemessungsgrundlage.");
        Assert.IsFalse(regelwerk.KannVorsteuerNachholen([P("VSt0", 10.00m, 0m)]), "Feeds nothing: nothing to catch up.");
        Assert.IsFalse(regelwerk.KannVorsteuerNachholen([P("USt0", 10.00m, 0m)]), "Unknown in 2026.");
    }

    [TestMethod]
    public void Steuerschluessel_AnErwerbWithARateOnTheBeleg_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new Steuerschluessel("X", Domain.Stammdaten.KategorieKind.Ausgabe, 20m, "X", "Erfundener Schlüssel.", [], erwerbsteuerProzent: 20m));
        Assert.ThrowsExactly<ArgumentException>(() => new Steuerschluessel("X", Domain.Stammdaten.KategorieKind.Einnahme, 0m, "X", "Erfundener Schlüssel.", [], erwerbsteuerProzent: 20m));
    }

    [TestMethod]
    [DataRow("DE", true)]
    [DataRow("gr", true)]
    [DataRow("AT", false)]
    [DataRow("CH", false)]
    [DataRow(null, false)]
    public void EuMitgliedstaaten_KnowsTheOtherMemberStates(string? land, bool expected)
    {
        Assert.AreEqual(expected, EuMitgliedstaaten.IstAndererMitgliedstaat(land));
    }
}
