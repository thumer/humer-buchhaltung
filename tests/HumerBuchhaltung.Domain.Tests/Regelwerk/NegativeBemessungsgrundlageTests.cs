using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>
/// A negative Bemessungsgrundlage in a period (Ausfüllhilfe U 30a 2026, Version vom 20.08.2025): the Kennzahl is reported as
/// zero and its negative tax as a correction in Kennzahl 090; Kennzahl 095 never changes. What the Ausfüllhilfe does not
/// cover stays as it is. Fictitious figures of the PV-Firma.
/// </summary>
[TestClass]
public sealed class NegativeBemessungsgrundlageTests
{
    private static readonly Jahresregelwerk R2026 = Regelwerke.ForJahr(2026);

    private static UvaPosition Position(string schluessel, decimal netto, decimal steuer) => new(Guid.NewGuid(), schluessel, netto, steuer);

    [TestMethod]
    public void AStornoThatMakes022Negative_Reports022AsZero_AndItsTaxIn090_And095DoesNotChange()
    {
        // Arrange: only the Storno of a sale of September (260,00 € plus 20 %) and a feed-in credit fall into the quarter.
        var storno = Position("USt20", -260.00m, -52.00m);
        var gutschrift = Position("RC", 100.00m, 0m);

        // Act
        var uva = R2026.CalculateUva([storno, gutschrift]);

        // Assert
        var kz022 = uva.Get("022");
        Assert.AreEqual((0m, (decimal?)0m), (kz022.Amount, kz022.Steuer));
        Assert.AreEqual((-260.00m, -52.00m), (kz022.RechnerischBetrag!.Value, kz022.RechnerischSteuer!.Value), "What it is by its items.");
        Assert.AreEqual(-260.00m, kz022.Posten.Sum(posten => posten.Amount), "The items stay with the Kennzahl.");
        Assert.AreEqual(-52.00m, uva.Get("090").Amount);
        CollectionAssert.AreEqual(kz022.SteuerPosten.ToArray(), uva.Get("090").Posten.ToArray(), "090 consists of the tax items moved.");
        Assert.AreEqual(0m, uva.Get("000").Amount, "000 is −160,00 in total: reported as zero as well.");
        Assert.AreEqual(-160.00m, uva.Get("000").RechnerischBetrag);
        Assert.AreEqual(-52.00m, uva.Get("095").Amount, "The result stays what the tax gives: a Guthaben of 52,00 €.");
    }

    [TestMethod]
    public void AStornoNettedInsideAKennzahlThatStaysPositive_NeedsNoCorrection()
    {
        var uva = R2026.CalculateUva([Position("USt20", 300.00m, 60.00m), Position("USt20", -260.00m, -52.00m)]);

        Assert.AreEqual((40.00m, (decimal?)8.00m), (uva.Get("022").Amount, uva.Get("022").Steuer));
        Assert.IsFalse(uva.Get("022").AufNullGesetzt);
        Assert.AreEqual(0m, uva.Get("090").Amount);
        Assert.AreEqual(8.00m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void ACancelledFeedInCredit_Makes000And021Negative_WithoutTax_TheyAreReportedAsZero_WithNothingToCorrect()
    {
        // A feed-in credit of September (reverse charge) cancelled in the quarter, and nothing else.
        var uva = R2026.CalculateUva([Position("RC", -112.37m, 0m)]);

        Assert.AreEqual((0m, -112.37m), (uva.Get("000").Amount, uva.Get("000").RechnerischBetrag!.Value));
        Assert.AreEqual((0m, -112.37m), (uva.Get("021").Amount, uva.Get("021").RechnerischBetrag!.Value));
        Assert.IsNull(uva.Get("021").RechnerischSteuer, "No tax column: nothing to correct.");
        Assert.AreEqual(0m, uva.Get("090").Amount);
        Assert.AreEqual(0m, uva.Get("095").Amount);
    }

    [TestMethod]
    public void ANegativeVorsteuer_StaysAsItIs_TheAusfuellhilfeDoesNotCoverIt()
    {
        // A credit note of the grid operator for an earlier invoice: the Vorsteuer of the quarter is negative.
        var uva = R2026.CalculateUva([Position("VSt20", -80.00m, -16.00m)]);

        Assert.AreEqual(-16.00m, uva.Get("060").Amount);
        Assert.IsFalse(uva.Get("060").AufNullGesetzt);
        Assert.AreEqual(0m, uva.Get("090").Amount);
        Assert.AreEqual(16.00m, uva.Get("095").Amount, "A Zahllast of 16,00 €.");
    }

    [TestMethod]
    public void Compare_AReportStoredBeforeTheRule_WithANegative022_ShowsNoDifference()
    {
        // Arrange: the report as stored before negative Bemessungsgrundlagen were reported as zero.
        var alt = UvaMeldung.Create(
            Guid.NewGuid(), Guid.NewGuid(), 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10),
            [
                new("000", -160.00m), new("001", 0m), new("021", 100.00m), new("022", -260.00m, -52.00m), new("029", 0m, 0m),
                new("070", 0m), new("072", 0m, 0m), new("060", 0m), new("065", 0m), new("095", -52.00m),
            ],
            -52.00m,
            "Regelwerk 2026",
            new Confirmation(Guid.NewGuid(), new DateTimeOffset(2026, 11, 10, 17, 0, 0, TimeSpan.Zero)));
        var heute = R2026.CalculateUva([Position("USt20", -260.00m, -52.00m), Position("RC", 100.00m, 0m)]);

        // Act
        var abweichungen = UvaVergleich.Compare(alt, heute);
        var neu = UvaVergleich.Compare(UvaMeldung.Create(Guid.NewGuid(), Guid.NewGuid(), 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10), UvaVergleich.Snapshot(heute), heute.Ergebnis.SignedAmount, "Regelwerk 2026", new Confirmation(Guid.NewGuid(), DateTimeOffset.UnixEpoch)), heute);

        // Assert
        Assert.IsEmpty(abweichungen, string.Join("; ", abweichungen));
        Assert.IsEmpty(neu, "A report stored with the rule compares the same way.");
        CollectionAssert.Contains(UvaVergleich.Snapshot(heute).Select(wert => wert.ToString()).ToArray(), "090: -52.00", "New reports store the correction.");
    }
}
