using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Anlagen.Beispiele;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class AnfangsbestandTests
{
    [TestMethod]
    public void Berechnen_MatchingBookValue_ContinuesThePlanUnchanged_WithoutFinding()
    {
        var ohne = Abschreibungsplan.Berechnen(Speicher());

        var plan = Abschreibungsplan.Berechnen(Speicher(new Anfangsbestand(2025, 5_770.55m)));

        Assert.IsNull(plan.Abweichung);
        CollectionAssert.AreEqual(Kurz(ohne), Kurz(plan));
        CollectionAssert.AreEqual(
            new[] { 2023, 2024, 2025 },
            plan.Jahre.Where(jahr => jahr.Rekonstruiert).Select(jahr => jahr.Jahr).ToArray(),
            "The years up to the cut-off are reconstructed for display.");
        Assert.AreEqual(5_770.55m, plan.ZeileIm(2026).BuchwertBeginn);
        Assert.IsFalse(plan.ZeileIm(2026).Rekonstruiert);
        Assert.IsTrue(plan.ZeileIm(2025).Rekonstruiert);
    }

    [TestMethod]
    public void Berechnen_MatchingBookValue_ForManyCombinations_ReproducesThePlan()
    {
        decimal[] kosten = [0.01m, 0.07m, 13.13m, 1_234.56m, 9_871.15m, 99_999.99m];
        DateOnly[] tage = [new(2018, 3, 15), new(2018, 7, 1), new(2018, 12, 31)];

        foreach (var betrag in kosten)
        {
            for (var nutzungsdauer = 1; nutzungsdauer <= 25; nutzungsdauer++)
            {
                foreach (var tag in tage)
                {
                    var ohne = Abschreibungsplan.Berechnen(new AbschreibungInput(betrag, tag, nutzungsdauer));
                    foreach (var stichtag in new[] { 2018, 2021, 2025 })
                    {
                        var buchwert = ohne.ZeileIm(stichtag).BuchwertEnde;

                        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(betrag, tag, nutzungsdauer, new Anfangsbestand(stichtag, buchwert)));

                        var fall = $"{betrag} € from {tag:dd.MM.yyyy} over {nutzungsdauer} years, taken over at 31.12.{stichtag}";
                        Assert.IsNull(plan.Abweichung, fall);
                        CollectionAssert.AreEqual(Kurz(ohne), Kurz(plan), fall);
                    }
                }
            }
        }
    }

    [TestMethod]
    public void Berechnen_BookValueTwoCentsHigher_ReportsTheDifference_AndTheCentsLandInTheLastYear()
    {
        var plan = Abschreibungsplan.Berechnen(Speicher(new Anfangsbestand(2025, 5_770.57m)));

        Assert.AreEqual(new Buchwertabweichung(2025, 5_770.55m, 5_770.57m), plan.Abweichung);
        Assert.AreEqual(0.02m, plan.Abweichung!.Differenz);
        CollectionAssert.AreEqual(
            new[]
            {
                (2026, 887.78m, 3_107.21m, 4_882.79m),
                (2027, 887.78m, 3_994.99m, 3_995.01m),
                (2028, 887.78m, 4_882.77m, 3_107.23m),
                (2029, 887.78m, 5_770.55m, 2_219.45m),
                (2030, 887.78m, 6_658.33m, 1_331.67m),
                (2031, 887.78m, 7_546.11m, 443.89m),
                (2032, 443.89m, 7_990.00m, 0.00m),
            },
            Kurz(plan).Where(jahr => jahr.Jahr > 2025).ToArray());
        Assert.AreEqual(2032, plan.LetztesJahr, "Rounding cents do not open a year of their own.");
    }

    [TestMethod]
    public void Berechnen_BookValueLower_SameYearlyAmount_EndsEarlier()
    {
        var plan = Abschreibungsplan.Berechnen(DachSued(new Anfangsbestand(2025, 8_000.00m)));

        Assert.AreEqual(-1_833.31m, plan.Abweichung!.Differenz);
        CollectionAssert.AreEqual(
            new[] { 1_229.17m, 1_229.17m, 1_229.17m, 1_229.17m, 1_229.17m, 1_229.17m, 624.98m },
            plan.Jahre.Where(jahr => !jahr.Rekonstruiert).Select(jahr => jahr.Abschreibung).ToArray());
        Assert.AreEqual(2032, plan.LetztesJahr, "One year earlier than the original 2033.");
        Assert.AreEqual(AnlageVerlauf.Abgeschrieben, plan.VerlaufIm(2033));
    }

    [TestMethod]
    public void Berechnen_BookValueHigher_SameYearlyAmount_RunsLonger_NoCatchingUp()
    {
        var plan = Abschreibungsplan.Berechnen(Carport(new Anfangsbestand(2025, 7_000.00m)));

        Assert.AreEqual(748.29m, plan.Abweichung!.Differenz);
        var weiter = plan.Jahre.Where(jahr => !jahr.Rekonstruiert).ToArray();
        Assert.IsTrue(weiter.Where(jahr => jahr.Jahr <= 2034).All(jahr => jahr.Abschreibung == 658.08m));
        Assert.AreEqual(328.99m, weiter.Single(jahr => jahr.Jahr == 2035).Abschreibung, "The original last year keeps its amount.");
        Assert.AreEqual(658.08m, weiter.Single(jahr => jahr.Jahr == 2036).Abschreibung);
        Assert.AreEqual(90.21m, weiter.Single(jahr => jahr.Jahr == 2037).Abschreibung);
        Assert.AreEqual(2037, plan.LetztesJahr);
        Assert.AreEqual(7_000.00m, weiter.Sum(jahr => jahr.Abschreibung), "After the cut-off exactly the given book value is depreciated.");
    }

    [TestMethod]
    public void Berechnen_DeviatingBookValue_KumuliertStartsFromTheGivenValue()
    {
        var plan = Abschreibungsplan.Berechnen(Carport(new Anfangsbestand(2025, 7_000.00m)));

        var bis2025 = plan.Jahre.Single(jahr => jahr.Jahr == 2025);
        var ab2026 = plan.Jahre.Single(jahr => jahr.Jahr == 2026);

        Assert.AreEqual(6_251.71m, bis2025.BuchwertEnde, "The reconstruction shows what it calculates.");
        Assert.AreEqual(7_000.00m, ab2026.BuchwertBeginn, "The plan goes on from the given value.");
        Assert.AreEqual(9_871.15m - 7_000.00m + 658.08m, ab2026.Kumuliert);
        Assert.IsTrue(plan.Jahre.All(jahr => jahr.Kumuliert + jahr.BuchwertEnde == 9_871.15m));
        Assert.AreEqual(9_871.15m + 748.29m, plan.SummeAbschreibung, "The displayed years add up to the cost plus the difference.");
    }

    [TestMethod]
    public void Berechnen_TakenOverInTheYearOfOperation_ContinuesFromThere()
    {
        var plan = Abschreibungsplan.Berechnen(HalleOst(new Anfangsbestand(2024, 23_998.00m)));

        Assert.AreEqual(new Buchwertabweichung(2024, 23_997.99m, 23_998.00m), plan.Abweichung);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2024, AnlageVerlauf.Laufend, 24_613.33m, 0m, 24_613.33m, 615.34m, 0m, 23_997.99m, true), plan.ZeileIm(2024));
        Assert.AreEqual(23_998.00m, plan.ZeileIm(2025).BuchwertBeginn);
        Assert.AreEqual(2044, plan.LetztesJahr);
        Assert.AreEqual(615.27m, plan.Jahre[^1].Abschreibung, "The cent lands in the last year.");
    }

    [TestMethod]
    public void Berechnen_CalculatedPlanEndedBeforeTheCutOff_ButValueLeft_FillsTheGapAndDepreciatesTheRest()
    {
        var plan = Abschreibungsplan.Berechnen(Wechselrichter(new Anfangsbestand(2025, 100.00m)));

        Assert.AreEqual(new Buchwertabweichung(2025, 0.00m, 100.00m), plan.Abweichung);
        CollectionAssert.AreEqual(Enumerable.Range(2010, 17).ToArray(), plan.Jahre.Select(jahr => jahr.Jahr).ToArray());
        Assert.IsTrue(plan.Jahre.Where(jahr => jahr.Jahr is > 2014 and <= 2025).All(jahr => jahr.Abschreibung == 0m && jahr.Rekonstruiert));
        Assert.AreEqual(100.00m, plan.Jahre[^1].Abschreibung);
        Assert.AreEqual(2026, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_FullyDepreciatedBeforeTheCutOff_StaysAbgeschrieben()
    {
        var plan = Abschreibungsplan.Berechnen(Wechselrichter(new Anfangsbestand(2025, 0.00m)));

        Assert.IsNull(plan.Abweichung);
        Assert.AreEqual(2014, plan.LetztesJahr);
        Assert.AreEqual(AnlageVerlauf.Abgeschrieben, plan.VerlaufIm(2026));
        Assert.IsTrue(plan.ZeileIm(2025).Rekonstruiert);
        Assert.IsFalse(plan.ZeileIm(2026).Rekonstruiert);
    }

    [TestMethod]
    public void Berechnen_CutOffBeforeTheAssetExisted_IsRefused()
    {
        var input = HalleOst(new Anfangsbestand(2023, 24_613.33m));

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("anfangsbestand.jahr", FieldErrorCode.Inconsistent) }, error.Errors.ToArray());
    }

    [TestMethod]
    [DataRow("-0.01", FieldErrorCode.OutOfRange)]
    [DataRow("7990.01", FieldErrorCode.OutOfRange)]
    [DataRow("100.001", FieldErrorCode.InvalidValue)]
    public void Berechnen_BookValueOutsideZeroToCost_IsRefused(string buchwert, FieldErrorCode code)
    {
        var input = Speicher(new Anfangsbestand(2025, Euro(buchwert)));

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("anfangsbestand.buchwert", code) }, error.Errors.ToArray());
    }
}
