using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// The Telearbeitspauschale of 2025 and 2026 (§ 26 Z 9 lit. a EStG) and the reduction of digital work equipment by it
/// (§ 16 Abs. 1 Z 7 EStG); none from 2027. Fictitious cases.
/// </summary>
[TestClass]
public sealed class TelearbeitTests
{
    [TestMethod]
    [DataRow(0, 0, 0.00)]
    [DataRow(25, 25, 75.00)]
    [DataRow(26, 26, 78.00)]
    [DataRow(100, 100, 300.00)]
    [DataRow(101, 100, 300.00, DisplayName = "at most 100 days")]
    public void Telearbeit_DaysOnTheLohnzettel_GiveThreeEurosPerDayUpTo100Days(int tage, int anrechenbar, double pauschale)
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026, telearbeitstage: tage)]));

        var telearbeit = berechnung.Telearbeit!;
        Assert.AreEqual((tage, anrechenbar, (decimal)pauschale), (telearbeit.Telearbeitstage, telearbeit.AnrechenbareTage, telearbeit.Pauschale));
        Assert.AreEqual((decimal)pauschale, telearbeit.Differenz, "The employer paid nothing tax-free: all of it is deducted automatically.");
        Assert.AreEqual((decimal)pauschale, berechnung.Werbungskosten.TelearbeitDifferenz);
    }

    [TestMethod]
    public void Telearbeit_EmployerPaidLess_TheDifferenceIsDeductedAutomatically()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2025, [Fall.Dienstverhaeltnis(2025, telearbeitstage: 70, steuerfrei: 150.00m)]));

        Assert.AreEqual((210.00m, 150.00m, 60.00m), (berechnung.Telearbeit!.Pauschale, berechnung.Telearbeit.VomArbeitgeberSteuerfrei, berechnung.Telearbeit.Differenz));
        var hinweis = berechnung.Hinweis(VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch);
        Assert.AreEqual((PruefSchwere.Hinweis, (decimal?)60.00m), (hinweis.Schwere, hinweis.Betrag));
    }

    [TestMethod]
    public void DigitaleArbeitsmittel_WithTelearbeit_AreReducedByThePauschale_AndEnteredUnreduced()
    {
        // Arrange: a tablet and a monitor, 90 days of Telearbeit paid tax-free by the employer.
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, telearbeitstage: 90, steuerfrei: 270.00m)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 640.00m, 2026), Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 510.00m, 2026, monat: 5)]);

        // Act
        var zeile = Fall.Berechnen(grundlagen).Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!;

        // Assert
        Assert.AreEqual((1_150.00m, 880.00m, 1_150.00m), (zeile.Summe, zeile.Anzusetzen, zeile.Einzutragen), "Kennzahl 169 unreduced; the tax office reduces it.");
        CollectionAssert.AreEqual(
            new[] { VeranlagungSchrittArt.Position, VeranlagungSchrittArt.Position, VeranlagungSchrittArt.Summe, VeranlagungSchrittArt.KuerzungTelearbeit, VeranlagungSchrittArt.Anzusetzen },
            zeile.Arten());
        var kuerzung = zeile.Herleitung[3];
        Assert.AreEqual((-270.00m, (decimal?)270.00m, (int?)90), (kuerzung.Betrag, kuerzung.Ausgangsbetrag, kuerzung.Tage));
    }

    [TestMethod]
    public void DigitaleArbeitsmittel_EmployerPaidLess_ReducedByWhatWasPaidAndTheDifference()
    {
        var grundlagen = Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, telearbeitstage: 70, steuerfrei: 150.00m)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 735.50m, 2025)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(210.00m, berechnung.Telearbeit!.KuerzungDigitaleArbeitsmittel, "150,00 paid tax-free + 60,00 difference.");
        Assert.AreEqual(525.50m, berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Anzusetzen);
        Assert.AreEqual(210.00m, berechnung.Hinweis(VeranlagungHinweisCode.DigitaleArbeitsmittelGekuerzt).Betrag);
    }

    [TestMethod]
    public void DigitaleArbeitsmittel_SmallerThanTheReduction_AreReducedToZero_NotBelow()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, telearbeitstage: 100)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 120.00m, 2026)]);

        var zeile = Fall.Berechnen(grundlagen).Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!;

        Assert.AreEqual((0.00m, 120.00m), (zeile.Anzusetzen, zeile.Einzutragen));
        Assert.AreEqual((-120.00m, (decimal?)300.00m), (zeile.Herleitung[2].Betrag, zeile.Herleitung[2].Ausgangsbetrag), "Only what is there is reduced.");
    }

    [TestMethod]
    public void Telearbeitspauschale_PaidTaxFreeAboveWhatIsDue_IsAPflichtveranlagung()
    {
        // Arrange: two employers one after the other, each paying 60 days tax-free; together 120 days, of which 100 count.
        var grundlagen = Fall.Grundlagen(
            2026,
            [
                Fall.Dienstverhaeltnis(2026, telearbeitstage: 60, steuerfrei: 180.00m, stelle: "Arbeitgeber A", bisMonat: 6),
                Fall.Dienstverhaeltnis(2026, telearbeitstage: 60, steuerfrei: 180.00m, stelle: "Arbeitgeber B", vonMonat: 7),
            ]);

        // Act
        var berechnung = Fall.Berechnen(grundlagen);

        // Assert
        Assert.AreEqual((300.00m, 60.00m, 0.00m), (berechnung.Telearbeit!.Pauschale, berechnung.Telearbeit.ZuVielSteuerfrei, berechnung.Telearbeit.Differenz));
        var grund = berechnung.Pflichtveranlagung.Gruende.Single();
        Assert.AreEqual((PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, "§ 41 Abs. 1 Z 12 lit. f EStG"), (grund.Grund, grund.Fundstelle));
    }

    [TestMethod]
    public void Telearbeit_WithAnArbeitszimmer_GivesNoAutomaticDifference()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, telearbeitstage: 50)],
            [Fall.Position(VeranlagungZeile.Arbeitszimmer, 1_240.00m, 2026)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(0.00m, berechnung.Telearbeit!.Differenz);
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.ArbeitszimmerUndTelearbeit));
    }

    [TestMethod]
    public void Year2027_HasNoTelearbeitspauschale_DigitalWorkEquipmentIsNotReduced()
    {
        var grundlagen = Fall.Grundlagen(
            2027,
            [Fall.Dienstverhaeltnis(2027, telearbeitstage: 100)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 450.00m, 2027)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.IsNull(berechnung.Telearbeit);
        Assert.AreEqual((450.00m, 450.00m), (berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Anzusetzen, berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Einzutragen));
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.DigitaleArbeitsmittelGekuerzt));
        Assert.AreEqual(0m, berechnung.Werbungskosten.TelearbeitDifferenz);
    }

    [TestMethod]
    public void Year2027_ALohnzettelWithATaxFreePauschale_IsPointedOut()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2027, [Fall.Dienstverhaeltnis(2027, telearbeitstage: 40, steuerfrei: 120.00m)]));

        var hinweis = berechnung.Hinweis(VeranlagungHinweisCode.TelearbeitspauschaleEntfallen);
        Assert.AreEqual((PruefSchwere.BitteAnsehen, (decimal?)120.00m), (hinweis.Schwere, hinweis.Betrag));
        Assert.IsFalse(berechnung.Pflichtveranlagung.Pflicht, "The case of § 41 Abs. 1 Z 12 lit. f EStG is repealed for 2027.");
    }
}
