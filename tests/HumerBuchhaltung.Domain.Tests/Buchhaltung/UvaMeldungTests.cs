using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class UvaMeldungTests
{
    private static readonly Guid Mandant = Guid.NewGuid();
    private static readonly Confirmation ByAnna = new(Guid.NewGuid(), new DateTimeOffset(2026, 11, 14, 18, 0, 0, TimeSpan.Zero));

    /// <summary>Fictitious figures of a quarter: income at 20 %, a little Vorsteuer, Zahllast 095.</summary>
    private static readonly UvaKennzahlWert[] Figures =
    [
        new("000", 4_210.40m),
        new("022", 4_210.40m, 842.08m),
        new("060", 120.50m),
        new("095", 721.58m),
    ];

    private static UvaMeldung Quarter(int periode = 3, IReadOnlyList<UvaKennzahlWert>? figures = null, decimal ergebnis = 721.58m) =>
        UvaMeldung.Create(Guid.NewGuid(), Mandant, 2026, MeldezeitraumArt.Quartal, periode, new DateOnly(2026, 11, 14), figures ?? Figures, ergebnis, "2026.1", ByAnna);

    [TestMethod]
    public void Create_KeepsTheFiguresAsReported_AndKnowsItsPeriod()
    {
        var meldung = Quarter();

        CollectionAssert.AreEqual(Figures, meldung.Kennzahlen.ToArray());
        Assert.AreEqual(new DateOnly(2026, 7, 1), meldung.Von);
        Assert.AreEqual(new DateOnly(2026, 9, 30), meldung.Bis);
        Assert.AreEqual("UVA 3. Quartal 2026", meldung.DisplayLabel);
        Assert.AreEqual(ByAnna.UserId, meldung.RecordedBy);
    }

    [TestMethod]
    public void Month_KnowsItsDaysAndGermanName()
    {
        var meldung = UvaMeldung.Create(Guid.NewGuid(), Mandant, 2028, MeldezeitraumArt.Monat, 2, new DateOnly(2028, 4, 15), Figures, 721.58m, null, ByAnna);

        Assert.AreEqual(new DateOnly(2028, 2, 29), meldung.Bis);
        Assert.AreEqual("Februar 2028", meldung.Bezeichnung);
    }

    [TestMethod]
    [DataRow(MeldezeitraumArt.Quartal, 5)]
    [DataRow(MeldezeitraumArt.Quartal, 0)]
    [DataRow(MeldezeitraumArt.Monat, 13)]
    public void Create_PeriodThatDoesNotExist_IsRefused(MeldezeitraumArt art, int periode)
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            UvaMeldung.Create(Guid.NewGuid(), Mandant, 2026, art, periode, new DateOnly(2026, 11, 14), Figures, 0m, null, ByAnna));
    }

    [TestMethod]
    public void Create_WithoutFigures_OrWithAKennzahlTwice_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Quarter(figures: []));
        Assert.ThrowsExactly<ArgumentException>(() => Quarter(figures: [new("000", 1m), new("000", 2m)]));
    }

    [TestMethod]
    public void Create_AmountWithFractionsOfACent_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Quarter(figures: [new("000", 1.005m)]));
        Assert.ThrowsExactly<ArgumentException>(() => Quarter(ergebnis: 0.001m));
    }

    [TestMethod]
    public void Create_WithoutThePersonWhoReported_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            UvaMeldung.Create(Guid.NewGuid(), Mandant, 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 14), Figures, 721.58m, null, default));
    }

    [TestMethod]
    public void Berichtigung_RefersToTheReport_KeepsItsPeriod_AndLeavesItAlone()
    {
        var first = Quarter();
        UvaKennzahlWert[] corrected = [new("000", 4_310.40m), new("022", 4_310.40m, 862.08m), new("060", 120.50m), new("095", 741.58m)];

        var berichtigung = UvaMeldung.Berichtigung(Guid.NewGuid(), first, new DateOnly(2026, 11, 28), corrected, 741.58m, "2026.1", ByAnna);

        Assert.AreEqual(first.Id, berichtigung.BerichtigtMeldungId);
        Assert.AreEqual((first.Jahr, first.ZeitraumArt, first.Periode), (berichtigung.Jahr, berichtigung.ZeitraumArt, berichtigung.Periode));
        Assert.AreEqual("Berichtigung UVA 3. Quartal 2026", berichtigung.DisplayLabel);
        CollectionAssert.AreEqual(Figures, first.Kennzahlen.ToArray());
        Assert.AreEqual(721.58m, first.Ergebnis);
    }
}
