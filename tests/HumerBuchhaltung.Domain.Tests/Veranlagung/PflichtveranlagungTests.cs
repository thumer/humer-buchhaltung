using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// The cases of a Pflichtveranlagung (§ 41 Abs. 1 EStG), the Nebeneinkünfte against the Veranlagungsfreibetrag (§ 39 Abs. 5
/// EStG) and the deadlines as dates. Fictitious cases.
/// </summary>
[TestClass]
public sealed class PflichtveranlagungTests
{
    [TestMethod]
    public void TwoSalariesAtTheSameTime_AreAPflichtveranlagung_DueByTheEndOfJune()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, stelle: "Arbeitgeber A"), Fall.Dienstverhaeltnis(2026, stelle: "Arbeitgeber B", vonMonat: 10)]);

        var pflicht = Fall.Berechnen(grundlagen).Pflichtveranlagung;

        Assert.IsTrue(pflicht.Pflicht);
        Assert.AreEqual(new PflichtveranlagungTatbestand(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", true), pflicht.Gruende.Single());
        Assert.AreEqual((new DateOnly(2027, 4, 30), new DateOnly(2027, 6, 30), new DateOnly(2027, 6, 30)), (pflicht.AbgabePapier, pflicht.AbgabeElektronisch, pflicht.Frist));
        Assert.AreEqual(14_769m, pflicht.Erklaerungsgrenze);
    }

    [TestMethod]
    public void TwoSalariesOneAfterTheOther_AreNoPflichtveranlagung_TheApplicationRunsFiveYears()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, stelle: "Arbeitgeber A", bisMonat: 6), Fall.Dienstverhaeltnis(2026, stelle: "Arbeitgeber B", vonMonat: 7)]);

        var pflicht = Fall.Berechnen(grundlagen).Pflichtveranlagung;

        Assert.IsFalse(pflicht.Pflicht);
        Assert.AreEqual(new DateOnly(2031, 12, 31), pflicht.Frist);
    }

    [TestMethod]
    public void SalaryAndPensionFromDifferentBodies_AtTheSameTime_AreAPflichtveranlagung()
    {
        var grundlagen = Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, stelle: "Arbeitgeber A"), Fall.Dienstverhaeltnis(2025, stelle: "Pensionsversicherung", art: BezugsArt.Pension, vonMonat: 11)]);

        Assert.AreEqual(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, Fall.Berechnen(grundlagen).Pflichtveranlagung.Gruende.Single().Grund);
    }

    [TestMethod]
    public void TwoOverlappingLohnzettelOfTheSameBody_AreNoPflichtveranlagung_ButPointedOut()
    {
        var grundlagen = Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026), Fall.Dienstverhaeltnis(2026, vonMonat: 12)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.IsFalse(berechnung.Pflichtveranlagung.Pflicht);
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.LohnzettelUeberschneiden));
    }

    [TestMethod]
    [DataRow(2025, "§ 41 Abs. 1 Z 3 EStG")]
    [DataRow(2026, "§ 41 Abs. 1 Z 10 EStG")]
    public void Krankengeld_IsAPflichtveranlagung_AssessedExOfficio(int jahr, string fundstelle)
    {
        var grundlagen = Fall.Grundlagen(
            jahr,
            [Fall.Dienstverhaeltnis(jahr, bisMonat: 4), Fall.Dienstverhaeltnis(jahr, stelle: "Krankenkasse", art: BezugsArt.Krankengeld, vonMonat: 5, bisMonat: 6)]);

        var berechnung = Fall.Berechnen(grundlagen);

        var grund = berechnung.Pflichtveranlagung.Gruende.Single();
        Assert.AreEqual((PflichtveranlagungGrund.BezuegeNach69, fundstelle), (grund.Grund, grund.Fundstelle));
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.VeranlagungVonAmtsWegen));
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze), "§ 42 Abs. 1 Z 3 EStG does not list § 69.");
        Assert.AreEqual(new DateOnly(jahr + 5, 12, 31), berechnung.Pflichtveranlagung.Frist);
    }

    [TestMethod]
    public void Arbeitslosengeld_IsNoPflichtveranlagung_TheHochrechnungIsPointedOut()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, bisMonat: 8), Fall.Dienstverhaeltnis(2026, stelle: "AMS", art: BezugsArt.Arbeitslosengeld, vonMonat: 9)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.IsFalse(berechnung.Pflichtveranlagung.Pflicht);
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.HochrechnungMoeglich));
    }

    [TestMethod]
    [DataRow("730.00", false, "730.00", "0.00", DisplayName = "the allowance itself")]
    [DataRow("730.01", true, "729.99", "0.02", DisplayName = "one cent above")]
    [DataRow("1000.00", true, "460.00", "540.00", DisplayName = "the allowance shrinks")]
    [DataRow("1460.00", true, "0.00", "1460.00", DisplayName = "no allowance left")]
    public void Nebeneinkuenfte_Above730_AreAPflichtveranlagung_TheAllowanceShrinks(string summe, bool pflicht, string freibetrag, string steuerpflichtig)
    {
        var grundlagen = Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Nebeneinkuenfte, Fall.Euro(summe), 2026)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new NebeneinkuenfteErgebnis(Fall.Euro(summe), Fall.Euro(freibetrag), Fall.Euro(steuerpflichtig), pflicht), berechnung.Nebeneinkuenfte);
        Assert.AreEqual(pflicht, berechnung.Pflichtveranlagung.Gruende.Any(grund => grund.Grund == PflichtveranlagungGrund.Nebeneinkuenfte));
        Assert.AreEqual(pflicht, berechnung.Hat(VeranlagungHinweisCode.NebeneinkuenfteMitE1));
        Assert.AreEqual(!pflicht, berechnung.Hat(VeranlagungHinweisCode.NebeneinkuenfteSteuerfrei));
        Assert.AreEqual(0m, berechnung.Zeile(VeranlagungZeile.Nebeneinkuenfte)!.Einzutragen, "Declared with the E 1, not in the L 1.");
    }

    [TestMethod]
    public void Nebeneinkuenfte_ALoss_IsNoPflichtveranlagung_AndGetsNoAllowance()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            positionen: [Fall.Position(VeranlagungZeile.Nebeneinkuenfte, 420.00m, 2026), Fall.Position(VeranlagungZeile.Nebeneinkuenfte, -720.00m, 2026, monat: 10)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new NebeneinkuenfteErgebnis(-300.00m, 0m, -300.00m, false), berechnung.Nebeneinkuenfte);
        Assert.IsFalse(berechnung.Pflichtveranlagung.Pflicht);
        Assert.AreEqual(-300.00m, berechnung.Gruppe(VeranlagungGruppe.Einkuenfte).Betrag, "Income is not raised to zero.");
    }

    [TestMethod]
    public void Pflichtveranlagung_2027_DeadlineOnASundayBeforeAHoliday_MovesToTuesday()
    {
        var grundlagen = Fall.Grundlagen(2027, positionen: [Fall.Position(VeranlagungZeile.Nebeneinkuenfte, 1_120.00m, 2027)]);

        var pflicht = Fall.Berechnen(grundlagen).Pflichtveranlagung;

        Assert.AreEqual((new DateOnly(2028, 5, 2), new DateOnly(2028, 6, 30), 15_104m), (pflicht.AbgabePapier, pflicht.AbgabeElektronisch, pflicht.Erklaerungsgrenze));
    }

    [TestMethod]
    public void Pflichtveranlagung_WithADeclarationDuty_SaysTheLimitOfTheEinkommen()
    {
        var grundlagen = Fall.Grundlagen(2025, positionen: [Fall.Position(VeranlagungZeile.Nebeneinkuenfte, 900.00m, 2025)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(14_517m, berechnung.Hinweis(VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze).Betrag);
        Assert.AreEqual(new DateOnly(2026, 6, 30), berechnung.Pflichtveranlagung.Frist);
    }
}
