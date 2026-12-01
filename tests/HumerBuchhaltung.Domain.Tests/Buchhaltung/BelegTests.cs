using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class BelegTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
    private static readonly Guid Mandant = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private static readonly Confirmation ByAnna = new(Guid.NewGuid(), Now);

    private static Beleg Upload(Guid? mandant = null) =>
        Beleg.Create(Guid.NewGuid(), mandant ?? Mandant, Guid.NewGuid().ToString("N"), "IMG_2041.jpg", "image/jpeg", 123_456, Hash, Herkunft.Foto, null, Now);

    private static Buchung Buchung(Guid? mandant = null) =>
        Domain.Buchhaltung.Buchung.Record(
            Guid.NewGuid(),
            mandant ?? Mandant,
            new BuchungData(
                BuchungArt.Ausgabe,
                Guid.NewGuid(),
                "K-881",
                new DateOnly(2026, 11, 28),
                null,
                new DateOnly(2026, 11, 28),
                Zahlungsweg.Bar,
                null,
                null,
                [new BuchungPositionData("Schrauben", Guid.NewGuid(), "VSt20", 10.00m, 2.00m, 12.00m, null)]),
            Herkunft.Foto,
            ByAnna);

    [TestMethod]
    [DataRow("9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08", DisplayName = "capitals")]
    [DataRow("9f86d081", DisplayName = "too short")]
    [DataRow("", DisplayName = "empty")]
    public void Create_WithAHashOfAnotherShape_IsRefused(string hash)
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            Beleg.Create(Guid.NewGuid(), Mandant, "doc-1", "a.pdf", "application/pdf", 10, hash, Herkunft.Upload, null, Now));
    }

    [TestMethod]
    public void Create_WithoutDocumentIdOrMediaType_OrWithNegativeSize_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Beleg.Create(Guid.NewGuid(), Mandant, " ", null, "application/pdf", 10, Hash, Herkunft.Upload, null, Now));
        Assert.ThrowsExactly<ArgumentException>(() => Beleg.Create(Guid.NewGuid(), Mandant, "doc-1", null, "", 10, Hash, Herkunft.Upload, null, Now));
        Assert.ThrowsExactly<ArgumentException>(() => Beleg.Create(Guid.NewGuid(), Mandant, "doc-1", null, "application/pdf", -1, Hash, Herkunft.Upload, null, Now));
    }

    [TestMethod]
    public void LinkTo_ProvesTheBuchung_AlsoAReportedOne()
    {
        var beleg = Upload();
        var buchung = Buchung();
        buchung.MarkGemeldet(Guid.NewGuid());

        beleg.LinkTo(buchung);

        Assert.AreEqual(buchung.Id, beleg.BuchungId);
    }

    [TestMethod]
    public void LinkTo_AnotherBuchung_WhileLaidToOne_IsRefused()
    {
        var beleg = Upload();
        var first = Buchung();
        beleg.LinkTo(first);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => beleg.LinkTo(Buchung()));

        Assert.AreEqual(RuleViolation.BelegLinked, refused.Violation);
        Assert.AreEqual(first.Id, beleg.BuchungId);
    }

    [TestMethod]
    public void LinkTo_BuchungOfAnotherMandant_IsRefused()
    {
        var refused = Assert.ThrowsExactly<RuleViolationException>(() => Upload().LinkTo(Buchung(Guid.NewGuid())));

        Assert.AreEqual(RuleViolation.OtherMandant, refused.Violation);
    }

    [TestMethod]
    public void LinkTo_WhileDiscarded_IsRefused()
    {
        var beleg = Upload();
        beleg.Discard(Now);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => beleg.LinkTo(Buchung()));

        Assert.AreEqual(RuleViolation.BelegDiscarded, refused.Violation);
        Assert.IsNull(beleg.BuchungId);
    }

    [TestMethod]
    public void Discard_WhileItProvesABuchung_IsRefused()
    {
        var beleg = Upload();
        beleg.LinkTo(Buchung());

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => beleg.Discard(Now));

        Assert.AreEqual(RuleViolation.BelegLinked, refused.Violation);
        Assert.IsNull(beleg.VerworfenAm);
    }

    [TestMethod]
    public void Restore_TakesTheDiscardBack_AndIsRefusedWhenNothingWasDiscarded()
    {
        var beleg = Upload();
        beleg.Discard(Now);

        beleg.Restore();

        Assert.IsNull(beleg.VerworfenAm);
        Assert.AreEqual(RuleViolation.BelegNotDiscarded, Assert.ThrowsExactly<RuleViolationException>(beleg.Restore).Violation);
    }

    [TestMethod]
    public void Unlink_LetsTheBelegWaitAgain_AndRaisesTheVersion()
    {
        var beleg = Upload();
        beleg.LinkTo(Buchung());
        var version = beleg.Version;

        beleg.Unlink();

        Assert.IsNull(beleg.BuchungId);
        Assert.IsGreaterThan(version, beleg.Version);
    }
}
