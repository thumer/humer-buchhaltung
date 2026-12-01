using HumerBuchhaltung.Domain.Anlagen;
using static HumerBuchhaltung.Domain.Tests.Anlagen.Beispiele;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class AbgeschlosseneJahreTests
{
    private static readonly Dictionary<int, Abschreibungsregeln> Bis2026 = new()
    {
        [2025] = Abschreibungsregeln.Standard,
        [2026] = Abschreibungsregeln.Standard,
    };

    [TestMethod]
    public void GeaenderteJahre_NothingClosed_EverythingMayChange()
    {
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Speicher(), null, new Dictionary<int, Abschreibungsregeln>());

        Assert.IsEmpty(geaendert);
    }

    [TestMethod]
    public void GeaenderteJahre_SameLines_NothingChanges()
    {
        // Taken over with the calculated book value: the same sheet, though 2025 is now reconstructed.
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Speicher(), Speicher(new Anfangsbestand(2025, 5_770.55m)), Bis2026);

        Assert.IsEmpty(geaendert);
    }

    [TestMethod]
    public void GeaenderteJahre_AnotherUsefulLife_ChangesEveryYearItTouches()
    {
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Speicher(), Speicher() with { NutzungsdauerJahre = 10 }, Bis2026);

        CollectionAssert.AreEqual(new[] { 2025, 2026 }, geaendert.ToArray());
    }

    [TestMethod]
    public void GeaenderteJahre_AbgangInALaterYear_LeavesTheClosedYearsAsTheyAre()
    {
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Speicher(), Speicher(abgang: new DateOnly(2027, 3, 15)), Bis2026);

        Assert.IsEmpty(geaendert);
    }

    [TestMethod]
    public void GeaenderteJahre_AbgangInAClosedYear_ChangesThatYear()
    {
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Speicher(), Speicher(abgang: new DateOnly(2026, 3, 15)), Bis2026);

        CollectionAssert.AreEqual(new[] { 2026 }, geaendert.ToArray());
    }

    [TestMethod]
    public void GeaenderteJahre_DeletingOneOnTheSheet_ChangesTheYear_AlsoWhenFullyDepreciated()
    {
        var geaendert = AbgeschlosseneJahre.GeaenderteJahre(Wechselrichter(new Anfangsbestand(2025, 0m)), null, Bis2026);

        CollectionAssert.AreEqual(new[] { 2025, 2026 }, geaendert.ToArray(), "A fully depreciated line stays on the sheet with zero.");
    }

    [TestMethod]
    public void GeaenderteJahre_NewOneFromALaterYear_MayBeAdded_OneFromAClosedYearNot()
    {
        var spaeter = new AbschreibungInput(2_400.00m, new DateOnly(2027, 8, 5), 8);
        var frueher = new AbschreibungInput(2_400.00m, new DateOnly(2026, 8, 5), 8);

        Assert.IsEmpty(AbgeschlosseneJahre.GeaenderteJahre(null, spaeter, Bis2026));
        CollectionAssert.AreEqual(new[] { 2026 }, AbgeschlosseneJahre.GeaenderteJahre(null, frueher, Bis2026).ToArray());
    }

    [TestMethod]
    public void EndetBald_InTheYearOrTheYearAfter_NotWhenItLeaves()
    {
        var endet2026 = Abschreibungsplan.Berechnen(new AbschreibungInput(1_140.00m, new DateOnly(2022, 3, 10), 5));
        var verkauft = Abschreibungsplan.Berechnen(Speicher(abgang: new DateOnly(2026, 9, 20)));

        Assert.AreEqual(2026, endet2026.LetztesJahr);
        Assert.IsTrue(endet2026.EndetBald(2025));
        Assert.IsTrue(endet2026.EndetBald(2026));
        Assert.IsFalse(endet2026.EndetBald(2024), "Ends two years later.");
        Assert.IsFalse(endet2026.EndetBald(2027), "Fully depreciated already.");
        Assert.IsFalse(verkauft.EndetBald(2026), "It leaves with an Abgang.");
    }
}
