using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Stammdaten;

[TestClass]
public sealed class BeteiligungTests
{
    private static readonly Guid MandantId = Guid.NewGuid();
    private static readonly Guid FirstPerson = Guid.NewGuid();
    private static readonly Guid SecondPerson = Guid.NewGuid();
    private static readonly Guid ThirdPerson = Guid.NewGuid();

    [TestMethod]
    public void GroupIntoVerteilungen_GroupsByStartDate_NewestKeyFirst_LargestShareFirst()
    {
        var since2024 = new DateOnly(2024, 1, 1);
        var since2026 = new DateOnly(2026, 7, 1);
        Beteiligung[] stored =
        [
            Of(FirstPerson, since2024, 50m),
            Of(SecondPerson, since2026, 25m),
            Of(SecondPerson, since2024, 50m),
            Of(FirstPerson, since2026, 41.6667m),
            Of(ThirdPerson, since2026, 33.3333m),
        ];

        var verteilungen = Beteiligung.GroupIntoVerteilungen(stored);

        Assert.HasCount(2, verteilungen);
        Assert.AreEqual(since2026, verteilungen[0].ValidFrom);
        CollectionAssert.AreEqual(
            new[] { new Anteil(FirstPerson, 41.6667m), new Anteil(ThirdPerson, 33.3333m), new Anteil(SecondPerson, 25m) },
            verteilungen[0].Anteile!.ToArray());
        Assert.AreEqual(since2024, verteilungen[1].ValidFrom);
        CollectionAssert.AreEqual(
            new[] { new Anteil(FirstPerson, 50m), new Anteil(SecondPerson, 50m) },
            verteilungen[1].Anteile!.ToArray(),
            "Equal shares keep the order they were stored in.");
    }

    [TestMethod]
    public void GroupIntoVerteilungen_WithoutBeteiligungen_IsEmpty()
    {
        Assert.IsEmpty(Beteiligung.GroupIntoVerteilungen([]));
    }

    private static Beteiligung Of(Guid personId, DateOnly validFrom, decimal sharePercent) =>
        Beteiligung.Create(Guid.NewGuid(), MandantId, personId, validFrom, sharePercent);
}
