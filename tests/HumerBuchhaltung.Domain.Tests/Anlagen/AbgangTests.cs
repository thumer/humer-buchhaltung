using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Anlagen.Beispiele;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class AbgangTests
{
    [TestMethod]
    public void Berechnen_SoldInTheFirstHalf_HalfYearlyAmount_RestLeaves_NothingAfterwards()
    {
        var plan = Abschreibungsplan.Berechnen(Speicher(abgang: new DateOnly(2027, 3, 15)));

        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2027, 3, 15), 443.89m, 4_438.88m), plan.Abgang);
        Assert.AreEqual(2027, plan.LetztesJahr);
        Assert.IsTrue(plan.EndetDurchAbgang);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2027, AnlageVerlauf.ScheidetAus, 7_990.00m, 4_882.77m, 0m, 443.89m, 4_438.88m, 0m, false), plan.ZeileIm(2027));
        Assert.AreEqual(AnlageVerlauf.Ausgeschieden, plan.VerlaufIm(2028));
        Assert.IsFalse(plan.ZeileIm(2028).ImVerzeichnis);
        Assert.AreEqual(0m, plan.ZeileIm(2028).Abschreibung);
    }

    [TestMethod]
    [DataRow(6, 30, "443.89", "4438.88")]
    [DataRow(7, 1, "887.78", "3994.99")]
    [DataRow(12, 31, "887.78", "3994.99")]
    public void Berechnen_HalbjahresregelMirrored_30JuneHalf_1JulyFull(int monat, int tag, string abschreibung, string restbuchwert)
    {
        var plan = Abschreibungsplan.Berechnen(Speicher(abgang: new DateOnly(2027, monat, tag)));

        Assert.AreEqual(Euro(abschreibung), plan.Abgang!.AbschreibungImJahr);
        Assert.AreEqual(Euro(restbuchwert), plan.Abgang.Restbuchwert);
    }

    [TestMethod]
    [DataRow(AbgangsAbschreibung.Halbjahresregel, "443.89")]
    [DataRow(AbgangsAbschreibung.VolleJahresabschreibung, "887.78")]
    [DataRow(AbgangsAbschreibung.Monatsgenau, "221.95")]
    public void Berechnen_RuleForTheYearOfTheAbgang_IsAParameter(AbgangsAbschreibung regel, string abschreibung)
    {
        var regeln = Abschreibungsregeln.Standard with { Abgang = regel };

        var plan = Abschreibungsplan.Berechnen(Speicher(abgang: new DateOnly(2027, 3, 15)), regeln);

        Assert.AreEqual(Euro(abschreibung), plan.Abgang!.AbschreibungImJahr, "Monatsgenau: three months of 887.78 / 12.");
        Assert.AreEqual(4_882.77m - Euro(abschreibung), plan.Abgang.Restbuchwert);
    }

    [TestMethod]
    [DataRow(10, 31, "300.00", "900.00")]
    [DataRow(6, 15, "150.00", "1050.00")]
    public void Berechnen_PutIntoOperationAndLeftInTheSameYear_CountsTheMonthsOfUse(int monat, int tag, string abschreibung, string restbuchwert)
    {
        var input = new AbschreibungInput(1_200.00m, new DateOnly(2026, 2, 1), 4, Abgangsdatum: new DateOnly(2026, monat, tag));

        var plan = Abschreibungsplan.Berechnen(input);

        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2026, monat, tag), Euro(abschreibung), Euro(restbuchwert)), plan.Abgang);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.ScheidetAus, 1_200.00m, 0m, 1_200.00m, Euro(abschreibung), Euro(restbuchwert), 0m, false), plan.ZeileIm(2026));
    }

    [TestMethod]
    public void Berechnen_LeftInTheLastYear_NeverMoreThanTheRest()
    {
        // The plan has 443.87 left for 2032; half of the yearly amount would be 443.89.
        var plan = Abschreibungsplan.Berechnen(Speicher(abgang: new DateOnly(2032, 2, 10)));

        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2032, 2, 10), 443.87m, 0.00m), plan.Abgang);
        Assert.AreEqual(7_990.00m, plan.SummeAbschreibung);
    }

    [TestMethod]
    public void Berechnen_LeftAfterBeingFullyDepreciated_NothingLeaves()
    {
        var plan = Abschreibungsplan.Berechnen(Wechselrichter(abgang: new DateOnly(2027, 5, 1)));

        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2027, 5, 1), 0m, 0m), plan.Abgang);
        Assert.AreEqual(2014, plan.LetztesJahr);
        Assert.IsFalse(plan.EndetDurchAbgang);
        Assert.AreEqual(AnlageVerlauf.Abgeschrieben, plan.VerlaufIm(2026));
        Assert.AreEqual(new AnlagenverzeichnisZeile(2027, AnlageVerlauf.ScheidetAus, 1_500.00m, 0m, 0m, 0m, 0m, 0m, false), plan.ZeileIm(2027));
        Assert.AreEqual(AnlageVerlauf.Ausgeschieden, plan.VerlaufIm(2028));
    }

    [TestMethod]
    public void Berechnen_TakenOverAndSoldLater_ContinuesFromTheTakeover()
    {
        var plan = Abschreibungsplan.Berechnen(Speicher(new Anfangsbestand(2025, 5_770.55m), new DateOnly(2026, 9, 20)));

        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2026, 9, 20), 887.78m, 4_882.77m), plan.Abgang);
        Assert.AreEqual(2026, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_AbgangBeforeOperation_IsRefused()
    {
        var input = Speicher(abgang: new DateOnly(2023, 6, 30));

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("abgangsdatum", FieldErrorCode.Inconsistent) }, error.Errors.ToArray());
    }

    [TestMethod]
    public void Berechnen_AbgangOnOrBeforeTheCutOff_IsRefused()
    {
        var input = Speicher(new Anfangsbestand(2025, 5_770.55m), new DateOnly(2025, 12, 31));

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("abgangsdatum", FieldErrorCode.Inconsistent) }, error.Errors.ToArray());
    }
}
