using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Anlagen.Beispiele;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class AbschreibungsplanTests
{
    [TestMethod]
    public void Berechnen_SpringWith15Years_FullFirstYear_LastYearTakesTheRoundingRest()
    {
        var plan = Abschreibungsplan.Berechnen(DachSued());

        Assert.AreEqual(1_229.17m, plan.Jahresbetrag, "18,437.50 / 15 = 1,229.1666…");
        Assert.IsFalse(plan.HalbeAbschreibungImErstenJahr);
        CollectionAssert.AreEqual(
            new[]
            {
                (2019, 1_229.17m, 1_229.17m, 17_208.33m),
                (2020, 1_229.17m, 2_458.34m, 15_979.16m),
                (2021, 1_229.17m, 3_687.51m, 14_749.99m),
                (2022, 1_229.17m, 4_916.68m, 13_520.82m),
                (2023, 1_229.17m, 6_145.85m, 12_291.65m),
                (2024, 1_229.17m, 7_375.02m, 11_062.48m),
                (2025, 1_229.17m, 8_604.19m, 9_833.31m),
                (2026, 1_229.17m, 9_833.36m, 8_604.14m),
                (2027, 1_229.17m, 11_062.53m, 7_374.97m),
                (2028, 1_229.17m, 12_291.70m, 6_145.80m),
                (2029, 1_229.17m, 13_520.87m, 4_916.63m),
                (2030, 1_229.17m, 14_750.04m, 3_687.46m),
                (2031, 1_229.17m, 15_979.21m, 2_458.29m),
                (2032, 1_229.17m, 17_208.38m, 1_229.12m),
                (2033, 1_229.12m, 18_437.50m, 0.00m),
            },
            Kurz(plan));
        Assert.AreEqual(2033, plan.LetztesJahr);
        Assert.IsFalse(plan.EndetDurchAbgang);
    }

    [TestMethod]
    public void Berechnen_BatteryFrom1July_HalfFirstYear_PlanRunsOneYearLonger()
    {
        var plan = Abschreibungsplan.Berechnen(Speicher());

        Assert.AreEqual(887.78m, plan.Jahresbetrag, "7,990.00 / 9 = 887.777…");
        Assert.IsTrue(plan.HalbeAbschreibungImErstenJahr);
        CollectionAssert.AreEqual(
            new[]
            {
                (2023, 443.89m, 443.89m, 7_546.11m),
                (2024, 887.78m, 1_331.67m, 6_658.33m),
                (2025, 887.78m, 2_219.45m, 5_770.55m),
                (2026, 887.78m, 3_107.23m, 4_882.77m),
                (2027, 887.78m, 3_995.01m, 3_994.99m),
                (2028, 887.78m, 4_882.79m, 3_107.21m),
                (2029, 887.78m, 5_770.57m, 2_219.43m),
                (2030, 887.78m, 6_658.35m, 1_331.65m),
                (2031, 887.78m, 7_546.13m, 443.87m),
                (2032, 443.87m, 7_990.00m, 0.00m),
            },
            Kurz(plan));
        Assert.AreEqual(2032, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_SeptemberWith13Years_HalfOfTheRoundedYearlyAmountIsRoundedAgain()
    {
        var plan = Abschreibungsplan.Berechnen(Scheune());

        Assert.AreEqual(949.67m, plan.Jahresbetrag);
        Assert.AreEqual(474.84m, plan.Jahre[0].Abschreibung, "949.67 / 2 = 474.835 is rounded half away from zero.");
        Assert.IsTrue(plan.Jahre.Skip(1).SkipLast(1).All(jahr => jahr.Abschreibung == 949.67m));
        Assert.AreEqual(474.79m, plan.Jahre[^1].Abschreibung, "12,345.67 − 474.84 − 12 × 949.67");
        Assert.AreEqual(2034, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_ReproducesASpreadsheetThatRoundsTheYearlyAmount_TwoCentsMoreInTheLastYear()
    {
        // 1,300.02 / 13 = 100.0015…: the sheet shows 100.00 a year and 100.02 in the last year.
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(1_300.02m, new DateOnly(2022, 3, 10), 13));

        Assert.HasCount(13, plan.Jahre);
        Assert.IsTrue(plan.Jahre.SkipLast(1).All(jahr => jahr.Abschreibung == 100.00m));
        Assert.AreEqual(100.02m, plan.Jahre[^1].Abschreibung);
        Assert.AreEqual(2034, plan.LetztesJahr);
    }

    [TestMethod]
    [DataRow(nameof(DachSued), "9833.31", 2033)]
    [DataRow(nameof(Carport), "6251.71", 2035)]
    [DataRow(nameof(Scheune), "8072.15", 2034)]
    [DataRow(nameof(Speicher), "5770.55", 2032)]
    [DataRow(nameof(HalleOst), "22767.32", 2044)]
    [DataRow(nameof(Wechselrichter), "0.00", 2014)]
    public void Berechnen_BookValueAtTheCutOff2025_AndEndYear(string name, string buchwert2025, int letztesJahr)
    {
        var plan = Abschreibungsplan.Berechnen(Benannt(name));

        Assert.AreEqual(Euro(buchwert2025), plan.ZeileIm(2025).BuchwertEnde);
        Assert.AreEqual(letztesJahr, plan.LetztesJahr);
        Assert.AreEqual(0m, plan.Jahre[^1].BuchwertEnde);
    }

    [TestMethod]
    public void Berechnen_ManyCombinations_AddUpToTheCostToTheCent()
    {
        decimal[] kosten = [0.01m, 0.07m, 0.99m, 1.00m, 7.00m, 13.13m, 99.99m, 1_000.00m, 1_234.56m, 9_871.15m, 18_437.50m, 99_999.99m, 1_234_567.89m];
        DateOnly[] tage = [new(2024, 1, 1), new(2024, 3, 15), new(2024, 6, 30), new(2024, 7, 1), new(2024, 12, 31)];
        var gerechnet = 0;

        foreach (var betrag in kosten)
        {
            for (var nutzungsdauer = 1; nutzungsdauer <= 40; nutzungsdauer++)
            {
                foreach (var tag in tage)
                {
                    var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(betrag, tag, nutzungsdauer));
                    var halb = tag.Month > 6;
                    var fall = $"{betrag} € from {tag:dd.MM.} over {nutzungsdauer} years";

                    Assert.AreEqual(betrag, plan.SummeAbschreibung, fall);
                    Assert.AreEqual(0m, plan.Jahre[^1].BuchwertEnde, fall);
                    Assert.IsTrue(plan.Jahre.All(jahr => jahr.Abschreibung >= 0m && jahr.Kumuliert + jahr.BuchwertEnde == betrag), fall);
                    Assert.IsLessThanOrEqualTo(nutzungsdauer + (halb ? 1 : 0), plan.Jahre.Count, fall);
                    if (betrag > nutzungsdauer * (nutzungsdauer + 1) * 0.01m)
                    {
                        // Only a cost of a few cents can be used up before the last year. The last year
                        // differs from a regular one by the rounding rest: at most half a cent a year.
                        Assert.HasCount(nutzungsdauer + (halb ? 1 : 0), plan.Jahre, fall);
                        var regulaer = halb ? plan.Jahre[0].Abschreibung : plan.Jahresbetrag;
                        Assert.IsLessThanOrEqualTo((nutzungsdauer * 0.005m) + 0.01m, Math.Abs(plan.Jahre[^1].Abschreibung - regulaer), fall);
                    }

                    gerechnet++;
                }
            }
        }

        Assert.AreEqual(kosten.Length * 40 * tage.Length, gerechnet);
    }

    [TestMethod]
    [DataRow(6, 30, false, 2038)]
    [DataRow(7, 1, true, 2039)]
    public void Berechnen_30JuneCountsInFull_1JulyOnlyHalf(int monat, int tag, bool halb, int letztesJahr)
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(15_000.00m, new DateOnly(2024, monat, tag), 15));

        Assert.AreEqual(halb, plan.HalbeAbschreibungImErstenJahr);
        Assert.AreEqual(halb ? 500.00m : 1_000.00m, plan.Jahre[0].Abschreibung);
        Assert.AreEqual(halb ? 500.00m : 1_000.00m, plan.Jahre[^1].Abschreibung);
        Assert.AreEqual(letztesJahr, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_UsefulLifeOfOneYear_InTheFirstHalf_AllInOneYear()
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(999.99m, new DateOnly(2026, 3, 15), 1));

        CollectionAssert.AreEqual(new[] { (2026, 999.99m, 999.99m, 0.00m) }, Kurz(plan));
        Assert.AreEqual(AnlageVerlauf.EndetImJahr, plan.VerlaufIm(2026));
    }

    [TestMethod]
    public void Berechnen_UsefulLifeOfOneYear_InTheSecondHalf_SplitOverTwoYears()
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(999.99m, new DateOnly(2026, 9, 1), 1));

        CollectionAssert.AreEqual(new[] { (2026, 500.00m, 500.00m, 499.99m), (2027, 499.99m, 999.99m, 0.00m) }, Kurz(plan));
    }

    [TestMethod]
    public void Berechnen_CostNotDivisibleByTheYears_LastYearTakesTheCent()
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(1_000.00m, new DateOnly(2026, 2, 1), 3));

        CollectionAssert.AreEqual(new[] { 333.33m, 333.33m, 333.34m }, plan.Jahre.Select(jahr => jahr.Abschreibung).ToArray());
    }

    [TestMethod]
    public void Berechnen_CostOfOneCent_NothingUntilTheLastYear()
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(0.01m, new DateOnly(2026, 2, 1), 15));

        Assert.AreEqual(0.00m, plan.Jahresbetrag);
        Assert.HasCount(15, plan.Jahre);
        Assert.IsTrue(plan.Jahre.SkipLast(1).All(jahr => jahr.Abschreibung == 0m && jahr.BuchwertEnde == 0.01m));
        Assert.AreEqual(0.01m, plan.Jahre[^1].Abschreibung);
        Assert.AreEqual(2040, plan.LetztesJahr);
    }

    [TestMethod]
    public void Berechnen_CostOfAFewCents_UsedUpBeforeTheLastYear_PlanEndsEarly()
    {
        // 0.07 / 10 = 0.007 rounds to 0.01; after seven years nothing is left.
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(0.07m, new DateOnly(2026, 2, 1), 10));

        Assert.HasCount(7, plan.Jahre);
        Assert.IsTrue(plan.Jahre.All(jahr => jahr.Abschreibung == 0.01m));
        Assert.AreEqual(2032, plan.LetztesJahr);
    }

    [TestMethod]
    public void ZeileIm_YearBeforeOperation_IsNotOnTheSheet()
    {
        var plan = Abschreibungsplan.Berechnen(HalleOst());

        var zeile = plan.ZeileIm(2023);

        Assert.AreEqual(new AnlagenverzeichnisZeile(2023, AnlageVerlauf.NochNichtInBetrieb, 0m, 0m, 0m, 0m, 0m, 0m, false), zeile);
        Assert.IsFalse(zeile.ImVerzeichnis);
    }

    [TestMethod]
    public void ZeileIm_YearOfOperation_ShowsTheAddition()
    {
        var plan = Abschreibungsplan.Berechnen(HalleOst());

        var zeile = plan.ZeileIm(2024);

        Assert.AreEqual(new AnlagenverzeichnisZeile(2024, AnlageVerlauf.Laufend, 24_613.33m, 0m, 24_613.33m, 615.34m, 0m, 23_997.99m, false), zeile);
    }

    [TestMethod]
    public void ZeileIm_LastYear_EndsThisYear()
    {
        var plan = Abschreibungsplan.Berechnen(Speicher());

        var zeile = plan.ZeileIm(2032);

        Assert.AreEqual(new AnlagenverzeichnisZeile(2032, AnlageVerlauf.EndetImJahr, 7_990.00m, 443.87m, 0m, 443.87m, 0m, 0m, false), zeile);
    }

    [TestMethod]
    public void ZeileIm_YearAfterTheEnd_StaysOnTheSheetWithZero()
    {
        var plan = Abschreibungsplan.Berechnen(Wechselrichter());

        var zeile = plan.ZeileIm(2026);

        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Abgeschrieben, 1_500.00m, 0m, 0m, 0m, 0m, 0m, false), zeile);
        Assert.IsTrue(zeile.ImVerzeichnis);
    }

    [TestMethod]
    [DataRow(nameof(DachSued))]
    [DataRow(nameof(Carport))]
    [DataRow(nameof(Scheune))]
    [DataRow(nameof(Speicher))]
    [DataRow(nameof(HalleOst))]
    public void ZeileIm_EveryYear_BalancesAndFollowsOnFromTheYearBefore(string name)
    {
        var plan = Abschreibungsplan.Berechnen(Benannt(name));
        var vorjahr = 0m;

        for (var jahr = 2015; jahr <= 2050; jahr++)
        {
            var zeile = plan.ZeileIm(jahr);

            Assert.AreEqual(zeile.BuchwertEnde, zeile.BuchwertBeginn + zeile.Zugang - zeile.Abschreibung - zeile.Abgang, $"{jahr}");
            Assert.AreEqual(vorjahr, zeile.BuchwertBeginn, $"{jahr}");
            vorjahr = zeile.BuchwertEnde;
        }
    }

    [TestMethod]
    public void Validate_ValidInput_HasNoErrors()
    {
        Assert.IsEmpty(AbschreibungInput.Validate(Speicher(new Anfangsbestand(2025, 5_770.55m), new DateOnly(2027, 3, 15))));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(101)]
    public void Berechnen_UsefulLifeOutOfRange_IsRefused(int nutzungsdauer)
    {
        var input = new AbschreibungInput(1_000.00m, new DateOnly(2026, 1, 1), nutzungsdauer);

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("nutzungsdauerJahre", FieldErrorCode.OutOfRange) }, error.Errors.ToArray());
    }

    [TestMethod]
    [DataRow("-1.00", FieldErrorCode.OutOfRange)]
    [DataRow("0.00", FieldErrorCode.OutOfRange)]
    [DataRow("1000.005", FieldErrorCode.InvalidValue)]
    public void Berechnen_InvalidCost_IsRefused(string kosten, FieldErrorCode code)
    {
        var input = new AbschreibungInput(Euro(kosten), new DateOnly(2026, 1, 1), 10);

        var error = Assert.ThrowsExactly<AbschreibungInputException>(() => Abschreibungsplan.Berechnen(input));

        CollectionAssert.AreEqual(new[] { new FieldError("anschaffungskosten", code) }, error.Errors.ToArray());
    }

    [TestMethod]
    public void Validate_SeveralMistakes_ReportsEachField()
    {
        var input = new AbschreibungInput(-5.00m, new DateOnly(2026, 1, 1), 0, new Anfangsbestand(2026, -1.00m));

        var errors = AbschreibungInput.Validate(input);

        CollectionAssert.AreEqual(
            new[]
            {
                new FieldError("anschaffungskosten", FieldErrorCode.OutOfRange),
                new FieldError("nutzungsdauerJahre", FieldErrorCode.OutOfRange),
                new FieldError("anfangsbestand.buchwert", FieldErrorCode.OutOfRange),
            },
            errors.ToArray());
    }
}
