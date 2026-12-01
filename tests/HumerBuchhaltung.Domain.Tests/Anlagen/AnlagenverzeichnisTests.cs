using HumerBuchhaltung.Domain.Anlagen;
using static HumerBuchhaltung.Domain.Tests.Anlagen.Beispiele;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

[TestClass]
public sealed class AnlagenverzeichnisTests
{
    /// <summary>The register as taken over on 01.01.2026, plus one addition in 2026 and one in 2027.</summary>
    private static readonly Abschreibungsplan[] Plaene =
    [
        Abschreibungsplan.Berechnen(DachSued(new Anfangsbestand(2025, 9_833.31m))),
        Abschreibungsplan.Berechnen(Carport(new Anfangsbestand(2025, 6_251.71m))),
        Abschreibungsplan.Berechnen(Scheune(new Anfangsbestand(2025, 8_072.15m))),
        Abschreibungsplan.Berechnen(Speicher(new Anfangsbestand(2025, 5_770.55m))),
        Abschreibungsplan.Berechnen(HalleOst(new Anfangsbestand(2025, 22_767.32m))),
        Abschreibungsplan.Berechnen(Wechselrichter(new Anfangsbestand(2025, 0.00m))),
        Abschreibungsplan.Berechnen(new AbschreibungInput(2_400.00m, new DateOnly(2026, 8, 5), 8)),
        Abschreibungsplan.Berechnen(new AbschreibungInput(3_000.00m, new DateOnly(2027, 4, 1), 10)),
    ];

    [TestMethod]
    public void ZeileIm_2026_LinesOfTheSheet()
    {
        var zeilen = Plaene.Select(plan => plan.ZeileIm(2026)).ToArray();

        CollectionAssert.AreEqual(
            new[]
            {
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 18_437.50m, 9_833.31m, 0m, 1_229.17m, 0m, 8_604.14m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 9_871.15m, 6_251.71m, 0m, 658.08m, 0m, 5_593.63m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 12_345.67m, 8_072.15m, 0m, 949.67m, 0m, 7_122.48m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 7_990.00m, 5_770.55m, 0m, 887.78m, 0m, 4_882.77m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 24_613.33m, 22_767.32m, 0m, 1_230.67m, 0m, 21_536.65m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Abgeschrieben, 1_500.00m, 0m, 0m, 0m, 0m, 0m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 2_400.00m, 0m, 2_400.00m, 150.00m, 0m, 2_250.00m, false),
                new AnlagenverzeichnisZeile(2026, AnlageVerlauf.NochNichtInBetrieb, 0m, 0m, 0m, 0m, 0m, 0m, false),
            },
            zeilen);
    }

    [TestMethod]
    public void Von_2026_AddsTheRoundedLinesOfTheSheet()
    {
        var summen = AnlagenverzeichnisSummen.Von(2026, Plaene.Select(plan => plan.ZeileIm(2026)));

        Assert.AreEqual(new AnlagenverzeichnisSummen(2026, 7, 77_157.65m, 52_695.04m, 2_400.00m, 5_105.37m, 0m, 49_989.67m), summen);
        Assert.AreEqual(summen.BuchwertEnde, summen.BuchwertBeginn + summen.Zugang - summen.Abschreibung - summen.Abgang);
    }

    [TestMethod]
    public void Von_EveryYear_SumOfTheLinesBalancesAndFollowsOn()
    {
        var vorjahr = 0m;
        for (var jahr = 2010; jahr <= 2050; jahr++)
        {
            var summen = AnlagenverzeichnisSummen.Von(jahr, Plaene.Select(plan => plan.ZeileIm(jahr)));

            Assert.AreEqual(summen.BuchwertEnde, summen.BuchwertBeginn + summen.Zugang - summen.Abschreibung - summen.Abgang, $"{jahr}");
            Assert.AreEqual(vorjahr, summen.BuchwertBeginn, $"{jahr}");
            vorjahr = summen.BuchwertEnde;
        }

        Assert.AreEqual(0m, vorjahr, "In the end everything is depreciated.");
    }

    [TestMethod]
    public void Von_SoldInTheYear_TheRestLeavesAsAbgang()
    {
        var verkauft = Abschreibungsplan.Berechnen(Speicher(new Anfangsbestand(2025, 5_770.55m), new DateOnly(2027, 3, 15)));
        var weiter = Abschreibungsplan.Berechnen(Scheune(new Anfangsbestand(2025, 8_072.15m)));

        var summen2027 = AnlagenverzeichnisSummen.Von(2027, [verkauft.ZeileIm(2027), weiter.ZeileIm(2027)]);
        var summen2028 = AnlagenverzeichnisSummen.Von(2028, [verkauft.ZeileIm(2028), weiter.ZeileIm(2028)]);

        Assert.AreEqual(new AnlagenverzeichnisSummen(2027, 2, 20_335.67m, 12_005.25m, 0m, 1_393.56m, 4_438.88m, 6_172.81m), summen2027);
        Assert.AreEqual(1, summen2028.Anzahl, "The sold battery is no longer on the sheet.");
        Assert.AreEqual(12_345.67m, summen2028.Anschaffungskosten);
    }

    [TestMethod]
    public void Von_NoLines_IsZero()
    {
        Assert.AreEqual(new AnlagenverzeichnisSummen(2026, 0, 0m, 0m, 0m, 0m, 0m, 0m), AnlagenverzeichnisSummen.Von(2026, []));
    }

    [TestMethod]
    public void Von_LineOfAnotherYear_IsRefused()
    {
        var zeilen = new[] { Plaene[0].ZeileIm(2026), Plaene[1].ZeileIm(2027) };

        Assert.ThrowsExactly<ArgumentException>(() => AnlagenverzeichnisSummen.Von(2026, zeilen));
    }
}
