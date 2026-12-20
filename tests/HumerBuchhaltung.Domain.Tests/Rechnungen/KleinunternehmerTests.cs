using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

/// <summary>The Kleinunternehmerregelung of 2025 and 2026 (§ 6 Abs. 1 Z 27 UStG; UStR 2000 Rz 994–999) and the counter.</summary>
[TestClass]
public sealed class KleinunternehmerTests
{
    private static readonly Kleinunternehmerregel Regel = Regelwerke.ForJahr(2026).Rechnungen.Kleinunternehmer!;

    private static KleinunternehmerUmsatz Umsatz(int monat, int tag, decimal betrag, int jahr = 2026) => new(Guid.NewGuid(), new DateOnly(jahr, monat, tag), betrag);

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void Regel_From2025_Is55000GrossWithTenPercentTolerance(int jahr)
    {
        var regeln = Regelwerke.ForJahr(jahr).Rechnungen;
        Assert.IsNotNull(regeln.Kleinunternehmer);

        Assert.AreEqual(55_000m, regeln.Kleinunternehmer.Umsatzgrenze);
        Assert.AreEqual(60_500m, regeln.Kleinunternehmer.Toleranzgrenze);
        Assert.AreEqual(44_000m, regeln.Kleinunternehmer.Warngrenze);
        Assert.AreEqual(400m, regeln.Kleinbetragsgrenze);
        Assert.AreEqual(10_000m, regeln.EmpfaengerUidAb);
        StringAssert.Contains(regeln.Kleinunternehmer.Befreiungshinweis, "§ 6 Abs. 1 Z 27 UStG");
    }

    [TestMethod]
    public void Befreiungshinweis_EveryYearWithTheRule_IsTheWordingTheOwnersChose()
    {
        var jahre = Regelwerke.Jahre.Where(jahr => Regelwerke.ForJahr(jahr).Rechnungen.Kleinunternehmer is not null).ToList();

        Assert.IsNotEmpty(jahre);
        foreach (var jahr in jahre)
        {
            Assert.AreEqual("Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994", Regelwerke.ForJahr(jahr).Rechnungen.Kleinunternehmer!.Befreiungshinweis, $"{jahr}");
        }
    }

    [TestMethod]
    public void Regel_2024_IsNotModelled_TheInvoiceLimitsAre()
    {
        var regeln = Regelwerke.ForJahr(2024).Rechnungen;

        Assert.IsNull(regeln.Kleinunternehmer, "35.000 € net, once in five years: does not fit the gross counter.");
        Assert.AreEqual(400m, regeln.Kleinbetragsgrenze, "§ 11 Abs. 6 UStG in the version of BGBl. I Nr. 110/2023.");
        Assert.AreEqual(10_000m, regeln.EmpfaengerUidAb, "§ 11 Abs. 1 Z 3 lit. b UStG in the same version.");
    }

    [TestMethod]
    [DataRow("43999.99", KleinunternehmerStufe.ImRahmen, KleinunternehmerFolge.Keine)]
    [DataRow("44000", KleinunternehmerStufe.NaehertSich, KleinunternehmerFolge.Keine)]
    [DataRow("55000", KleinunternehmerStufe.NaehertSich, KleinunternehmerFolge.Keine)]
    [DataRow("55000.01", KleinunternehmerStufe.Ueberschritten, KleinunternehmerFolge.EndetMitJahresende)]
    [DataRow("60500", KleinunternehmerStufe.Ueberschritten, KleinunternehmerFolge.EndetMitJahresende)]
    [DataRow("60500.01", KleinunternehmerStufe.Ueberschritten, KleinunternehmerFolge.EndetSofort)]
    public void Stufe_AndFolge_FollowTheLimitAndTolerance(string umsatz, KleinunternehmerStufe stufe, KleinunternehmerFolge folge)
    {
        var betrag = decimal.Parse(umsatz, System.Globalization.CultureInfo.InvariantCulture);

        Assert.AreEqual((stufe, folge), (Regel.Stufe(betrag), Regel.Folge(betrag)));
    }

    [TestMethod]
    public void Zaehler_CountsByThePerformanceDay_AndNamesTheDayTheLimitWasCrossed()
    {
        var stand = KleinunternehmerZaehler.Berechnen(2026, Regel,
        [
            Umsatz(3, 10, 30_000m),
            Umsatz(9, 1, 26_000m),
            Umsatz(11, 20, 6_000m),
            Umsatz(12, 28, -1_000m),
            Umsatz(12, 30, 600m, jahr: 2025),
            Umsatz(1, 5, 999m, jahr: 2027),
        ]);

        Assert.AreEqual(61_000m, stand.Umsatz, "A cancellation counts negative; other years do not count.");
        Assert.AreEqual(600m, stand.UmsatzVorjahr);
        Assert.AreEqual(new DateOnly(2026, 9, 1), stand.GrenzeUeberschrittenAm);
        Assert.AreEqual(new DateOnly(2026, 11, 20), stand.ToleranzUeberschrittenAm);
        Assert.AreEqual(KleinunternehmerFolge.EndetSofort, stand.Folge);
        Assert.AreEqual(0m, stand.BisZurGrenze);
        Assert.IsFalse(stand.VorjahrUeberschritten);
    }

    [TestMethod]
    public void Zaehler_APreviousYearAboveTheLimit_EndsTheExemption()
    {
        var stand = KleinunternehmerZaehler.Berechnen(2026, Regel, [Umsatz(6, 1, 55_000.01m, jahr: 2025), Umsatz(2, 1, 1_200m)]);

        Assert.IsTrue(stand.VorjahrUeberschritten);
        Assert.AreEqual(KleinunternehmerStufe.ImRahmen, stand.Stufe);
        Assert.AreEqual(53_800m, stand.BisZurGrenze);
        Assert.IsNull(stand.GrenzeUeberschrittenAm);
    }
}
