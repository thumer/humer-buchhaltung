using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>
/// Negative totals in a Voranmeldung (<see cref="NegativeBetraege"/>), by the BMF note „Entgeltsänderungen in der
/// Umsatzsteuervoranmeldung“: changes of the Entgelt are netted in their Kennzahl; what stays negative is reported as zero, the
/// tax in 090, the Vorsteuer in 067; a total takes the changes only as far as its parts absorb them; 095 never changes. The
/// two examples of the note are calculated as printed there; the rest are fictitious figures of the PV-Firma.
/// </summary>
[TestClass]
public sealed class NegativeBemessungsgrundlageTests
{
    private static readonly Jahresregelwerk R2026 = Regelwerke.ForJahr(2026);

    private static UvaPosition Position(string schluessel, decimal netto, decimal steuer) => new(Guid.NewGuid(), schluessel, netto, steuer);

    private static UvaMeldung Report(IReadOnlyList<Meldungen.UvaKennzahlWert> kennzahlen, decimal ergebnis) =>
        UvaMeldung.Create(Guid.NewGuid(), Guid.NewGuid(), 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10), kennzahlen, ergebnis, "Regelwerk 2026", new Confirmation(Guid.NewGuid(), DateTimeOffset.UnixEpoch));

    [TestMethod]
    public void BmfExample_ACorrectionThatMakes029Negative_Gives029Zero_ItsTaxIn090_And000OnlyWhat029Absorbs()
    {
        // „Gesamter Umsatz 200.000, davon 190.000 mit 20% und 10.000 mit 10%, Entgeltsberichtigung der 20%-Umsätze 8.000 und
        // Entgeltsberichtigung der 10%-Umsätze 15.000.“
        var uva = R2026.CalculateUva(
        [
            Position("USt20", 190_000.00m, 38_000.00m), Position("USt20", -8_000.00m, -1_600.00m),
            Position("USt10", 10_000.00m, 1_000.00m), Position("USt10", -15_000.00m, -1_500.00m),
        ]);

        Assert.AreEqual(182_000.00m, uva.Get("000").Amount, "„182.000 (200.000 – 8.000 – 10.000)“");
        Assert.AreEqual(177_000.00m, uva.Get("000").RechnerischBetrag);
        Assert.AreEqual((182_000.00m, (decimal?)36_400.00m), (uva.Get("022").Amount, uva.Get("022").Steuer));
        Assert.AreEqual((0m, (decimal?)0m), (uva.Get("029").Amount, uva.Get("029").Steuer));
        Assert.AreEqual((-5_000.00m, -500.00m), (uva.Get("029").RechnerischBetrag!.Value, uva.Get("029").RechnerischSteuer!.Value));
        Assert.AreEqual(-500.00m, uva.Get("090").Amount, "„-500 (10.000 – 15.000) = -5.000 * 10%“");
        Assert.AreEqual(35_900.00m, uva.Get("095").Amount, "The tax of all positions: 36.400 − 500.");
    }

    [TestMethod]
    public void BmfExample_AReverseChargeCorrectionBeyond021_Gives021Zero_AndTheRestIsReportedNowhere()
    {
        // „Gesamter Umsatz 80.000, davon 1.000 Bauleistungen, Entgeltsberichtigung Bauleistungen 3.000“ – for the PV-Firma the
        // feed-in credits under reverse charge, which also go into 021.
        var uva = R2026.CalculateUva([Position("USt20", 79_000.00m, 15_800.00m), Position("RC", 1_000.00m, 0m), Position("RC", -3_000.00m, 0m)]);

        Assert.AreEqual(79_000.00m, uva.Get("000").Amount, "„79.000 (80.000 – 1.000)“");
        Assert.AreEqual((0m, -2_000.00m), (uva.Get("021").Amount, uva.Get("021").RechnerischBetrag!.Value), "„(1.000 – 3.000) < 0 daher 0“");
        Assert.AreEqual(0m, uva.Get("090").Amount, "No tax, nothing to correct.");
        Assert.AreEqual(15_800.00m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void ACancelledFeedInCredit_Alone_Gives000And021Zero_AndTouchesNoPayment()
    {
        var uva = R2026.CalculateUva([Position("RC", -112.37m, 0m)]);

        Assert.AreEqual((0m, -112.37m), (uva.Get("021").Amount, uva.Get("021").RechnerischBetrag!.Value));
        Assert.AreEqual((0m, -112.37m), (uva.Get("000").Amount, uva.Get("000").RechnerischBetrag!.Value), "Raised by what 021 could not absorb.");
        Assert.AreEqual((0m, 0m, 0m), (uva.Get("090").Amount, uva.Get("067").Amount, uva.Get("095").Amount));
    }

    [TestMethod]
    public void ASupplierCredit_IsNettedIn060_AsLongAs060StaysPositive()
    {
        // The credit of an annual grid settlement (2,41 € Vorsteuer) in a quarter with other Vorsteuer: netted, as always done.
        var uva = R2026.CalculateUva([Position("VSt20", 100.00m, 20.00m), Position("VSt20", -12.05m, -2.41m)]);

        Assert.AreEqual(17.59m, uva.Get("060").Amount);
        Assert.IsFalse(uva.Get("060").Angepasst);
        Assert.AreEqual(0m, uva.Get("067").Amount);
        Assert.AreEqual(-17.59m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void ANegativeTotalOf060_Gives060Zero_AndTheAmountWithAPlusIn067()
    {
        // Only the credit of the grid operator falls into the quarter.
        var uva = R2026.CalculateUva([Position("VSt20", -80.00m, -16.00m)]);

        Assert.AreEqual((0m, -16.00m), (uva.Get("060").Amount, uva.Get("060").RechnerischBetrag!.Value));
        Assert.AreEqual(16.00m, uva.Get("067").Amount, "A plus lowers the Vorsteuer: „Berichtigung der Vorsteuer“ with „+“.");
        Assert.AreEqual(16.00m, uva.Get("067").Posten.Sum(posten => posten.Amount), "Its items are those of 060 with the sign turned.");
        Assert.AreEqual(16.00m, uva.Get("095").Amount, "A Zahllast of 16,00 €, as before.");
    }

    [TestMethod]
    public void AStornoOfAnErwerb_Alone_Gives070072065Zero_TheErwerbsteuerIn090_ItsVorsteuerIn067()
    {
        var uva = R2026.CalculateUva([Position("IGE20", -200.00m, 0m)]);

        Assert.AreEqual((0m, 0m, (decimal?)0m, 0m), (uva.Get("070").Amount, uva.Get("072").Amount, uva.Get("072").Steuer, uva.Get("065").Amount));
        Assert.AreEqual((-40.00m, 40.00m), (uva.Get("090").Amount, uva.Get("067").Amount));
        Assert.AreEqual(0m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void Anwenden_ASecondTime_ChangesNothing()
    {
        var einmal = R2026.CalculateUva([Position("USt10", 10_000.00m, 1_000.00m), Position("USt10", -15_000.00m, -1_500.00m), Position("VSt20", -80.00m, -16.00m)]);

        var zweimal = NegativeBetraege.Anwenden(einmal.Kennzahlen);

        CollectionAssert.AreEqual(einmal.Kennzahlen.Select(wert => (wert.Nummer, wert.Amount, wert.Steuer)).ToArray(), zweimal.Select(wert => (wert.Nummer, wert.Amount, wert.Steuer)).ToArray());
    }

    [TestMethod]
    public void Compare_AReportStoredBeforeTheRule_WithNegativeFigures_ShowsNoDifference()
    {
        // Arrange: stored as the application then showed it – 029 and 060 negative, 000 with the full correction.
        var alt = Report(
            [
                new("000", -5_000.00m), new("001", 0m), new("021", 0m), new("022", 0m, 0m), new("029", -5_000.00m, -500.00m),
                new("070", 0m), new("072", 0m, 0m), new("060", -16.00m), new("065", 0m), new("095", -484.00m),
            ],
            -484.00m);
        var heute = R2026.CalculateUva([Position("USt10", 10_000.00m, 1_000.00m), Position("USt10", -15_000.00m, -1_500.00m), Position("VSt20", -80.00m, -16.00m)]);

        // Act
        var abweichungen = UvaVergleich.Compare(alt, heute);
        var neu = UvaVergleich.Compare(Report(UvaVergleich.Snapshot(heute), heute.Ergebnis.SignedAmount), heute);

        // Assert
        Assert.IsEmpty(abweichungen, string.Join("; ", abweichungen));
        Assert.IsEmpty(neu, "A report stored with the rule compares the same way.");
        CollectionAssert.IsSubsetOf(new[] { "067: 16.00", "090: -500.00" }, UvaVergleich.Snapshot(heute).Select(wert => wert.ToString()).ToArray(), "New reports store the corrections.");
    }
}
