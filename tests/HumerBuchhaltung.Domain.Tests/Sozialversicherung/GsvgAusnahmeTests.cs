using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Sozialversicherung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Sozialversicherung;

/// <summary>The limits of the exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG). Fictitious amounts.</summary>
[TestClass]
public sealed class GsvgAusnahmeTests
{
    private static readonly GsvgAusnahmegrenzen Grenzen2026 = Regelwerke.ForJahr(2026).GsvgAusnahme!;

    [TestMethod]
    public void EveryRuleSet_HasTheLimits_TheTurnoverOfTheKleinunternehmerRule()
    {
        foreach (var jahr in Regelwerke.Jahre)
        {
            var regelwerk = Regelwerke.ForJahr(jahr);
            if (regelwerk.Rechnungen.Kleinunternehmer is not { } kleinunternehmer)
            {
                // 2024: the turnover limit was the net limit of the old Kleinunternehmerregelung, which is not modelled.
                Assert.IsNull(regelwerk.GsvgAusnahme, $"Regelwerk {jahr} has GSVG limits without the Kleinunternehmer limit they refer to.");
                continue;
            }

            Assert.IsNotNull(regelwerk.GsvgAusnahme, $"Regelwerk {jahr} has no GSVG limits.");
            Assert.AreEqual(kleinunternehmer.Umsatzgrenze, regelwerk.GsvgAusnahme.Umsatz, "§ 4 Abs. 1 Z 7 GSVG refers to the Umsatzgrenze of § 6 Abs. 1 Z 27 UStG.");
        }

        CollectionAssert.AreEqual(new[] { 2024 }, Regelwerke.Jahre.Where(jahr => Regelwerke.ForJahr(jahr).GsvgAusnahme is null).ToArray(), "Only 2024 goes without.");

        Assert.AreEqual((6_613.20m, 55_000m), (Grenzen2026.Einkuenfte, Grenzen2026.Umsatz), "12 × 551,10 € and 55.000 € (SVS, 2026).");
        Assert.HasCount(1, Regelwerke.ForJahr(2027).VorlaeufigFuer(RegelwerkBereich.Sozialversicherung), "2027 is carried forward until the value is published.");
        Assert.IsEmpty(Regelwerke.ForJahr(2026).VorlaeufigFuer(RegelwerkBereich.Sozialversicherung));
    }

    [TestMethod]
    [DataRow(5_000.00, GsvgStufe.ImRahmen, DisplayName = "below 80 %")]
    [DataRow(5_290.56, GsvgStufe.NaehertSich, DisplayName = "80 % exactly")]
    [DataRow(6_613.20, GsvgStufe.NaehertSich, DisplayName = "the limit itself still holds")]
    [DataRow(6_613.21, GsvgStufe.Ueberschritten, DisplayName = "one cent above")]
    public void Einkuenfte_AgainstTheLimit_GiveTheLevel(double einkuenfte, GsvgStufe erwartet)
    {
        var stand = GsvgAusnahmeRechner.Berechnen(2026, Grenzen2026, (decimal)einkuenfte, 20_000m);

        Assert.AreEqual(erwartet, stand.Einkuenfte.Stufe);
        Assert.AreEqual(5_290.56m, stand.Einkuenfte.Warngrenze);
        Assert.AreEqual(6_613.20m - (decimal)einkuenfte, stand.Einkuenfte.BisZurGrenze);
        Assert.AreEqual(erwartet, stand.Stufe, "The turnover is in range; the income decides.");
    }

    [TestMethod]
    public void Stufe_IsTheWorseOfTheTwo()
    {
        var umsatzZuHoch = GsvgAusnahmeRechner.Berechnen(2026, Grenzen2026, 1_000m, 55_000.01m);
        var beideNahe = GsvgAusnahmeRechner.Berechnen(2026, Grenzen2026, 6_000m, 45_000m);

        Assert.AreEqual((GsvgStufe.ImRahmen, GsvgStufe.Ueberschritten, GsvgStufe.Ueberschritten), (umsatzZuHoch.Einkuenfte.Stufe, umsatzZuHoch.Umsatz.Stufe, umsatzZuHoch.Stufe));
        Assert.AreEqual(GsvgStufe.NaehertSich, beideNahe.Stufe);
    }

    [TestMethod]
    public void Ausnahme_NeedsItsStart_EndsNotBeforeIt_AndTouchesTheYearsOfItsDays()
    {
        var ohneBeginn = GsvgAusnahme.Validate(new GsvgAusnahmeData(null, null, null));
        var verkehrt = GsvgAusnahme.Validate(new GsvgAusnahmeData(new DateOnly(2026, 9, 1), new DateOnly(2026, 8, 31), null));
        var ausnahme = GsvgAusnahme.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), new GsvgAusnahmeData(new DateOnly(2026, 9, 1), new DateOnly(2027, 1, 1), null));

        Assert.AreEqual(new FieldError("von", FieldErrorCode.Required), ohneBeginn.Single());
        Assert.AreEqual(new FieldError("bis", FieldErrorCode.Inconsistent), verkehrt.Single());
        Assert.AreEqual((false, true, true, false), (ausnahme.GiltIm(2025), ausnahme.GiltIm(2026), ausnahme.GiltIm(2027), ausnahme.GiltIm(2028)), "The limits are yearly: one day of exemption in a year counts.");
        Assert.AreEqual("Ausnahme von der Pflichtversicherung 01.09.2026 bis 01.01.2027", ausnahme.DisplayLabel);
    }
}
