using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// Ergonomic furniture (§ 16 Abs. 1 Z 7a lit. a EStG): at most 300 € a year, the rest carried forward and used first in later
/// years; 26 Telearbeitstage in 2025 and 2026, an agreement with the employer from 2027. Fictitious cases.
/// </summary>
[TestClass]
public sealed class MobiliarTests
{
    [TestMethod]
    public void Mobiliar_750InOneYear_Deducts300AndCarries450()
    {
        // Arrange: a desk chair for 750,00 with 60 days of Telearbeit.
        var grundlagen = Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026, telearbeitstage: 60)], [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 750.00m, 2026)]);

        // Act
        var berechnung = Fall.Berechnen(grundlagen);

        // Assert
        Assert.AreEqual(new MobiliarErgebnis(750.00m, 0m, true, 0m, 300.00m, 300.00m, 450.00m), berechnung.Mobiliar);
        var zeile = berechnung.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!;
        Assert.AreEqual(("158", 300.00m, 750.00m), (zeile.Kennzahl, zeile.Anzusetzen, zeile.Einzutragen), "Kennzahl 158: the expenses of the year in full.");
        CollectionAssert.AreEqual(
            new[] { VeranlagungSchrittArt.Position, VeranlagungSchrittArt.Summe, VeranlagungSchrittArt.Hoechstbetrag, VeranlagungSchrittArt.Anzusetzen },
            zeile.Arten());
        Assert.AreEqual((-450.00m, (decimal?)300.00m), (zeile.Herleitung[2].Betrag, zeile.Herleitung[2].Ausgangsbetrag));
        Assert.AreEqual(450.00m, berechnung.Hinweis(VeranlagungHinweisCode.MobiliarVortragBleibt).Betrag);
    }

    [TestMethod]
    public void Mobiliar_NextYearWithEnoughDays_Uses300OfTheCarryBeforeNewExpenses()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, telearbeitstage: 40)],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 180.00m, 2026)],
            mobiliarVortrag: 450.00m);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new MobiliarErgebnis(180.00m, 450.00m, true, 300.00m, 0m, 300.00m, 330.00m), berechnung.Mobiliar);
        Assert.AreEqual(180.00m, berechnung.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Einzutragen, "The carry-forward is not entered; the tax office keeps it.");
        Assert.AreEqual(300.00m, berechnung.Hinweis(VeranlagungHinweisCode.MobiliarVortragNichtEintragen).Betrag);
    }

    [TestMethod]
    public void Mobiliar_SmallCarry_IsUsedFirst_ThenNewExpensesUpToTheMaximum()
    {
        var grundlagen = Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, telearbeitstage: 30)],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 250.00m, 2025)],
            mobiliarVortrag: 120.00m);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new MobiliarErgebnis(250.00m, 120.00m, true, 120.00m, 180.00m, 300.00m, 70.00m), berechnung.Mobiliar);
        var zeile = berechnung.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!;
        CollectionAssert.AreEqual(
            new[] { VeranlagungSchrittArt.Position, VeranlagungSchrittArt.Summe, VeranlagungSchrittArt.MobiliarVortrag, VeranlagungSchrittArt.Hoechstbetrag, VeranlagungSchrittArt.Anzusetzen },
            zeile.Arten());
        Assert.AreEqual(300.00m, zeile.Herleitung.Skip(1).Take(3).Sum(schritt => schritt.Betrag), "Sum 250 + carry 120 − 70 above the maximum.");
    }

    [TestMethod]
    public void Mobiliar_FewerThan26Days_DeductsNothing_AndKeepsTheCarry()
    {
        var grundlagen = Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, telearbeitstage: 25)],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 90.00m, 2025)],
            mobiliarVortrag: 200.00m);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new MobiliarErgebnis(90.00m, 200.00m, false, 0m, 0m, 0m, 290.00m), berechnung.Mobiliar);
        var zeile = berechnung.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!;
        Assert.AreEqual((-90.00m, (int?)25), (zeile.Herleitung[2].Betrag, zeile.Herleitung[2].Tage));
        var hinweis = berechnung.Hinweis(VeranlagungHinweisCode.MobiliarZuWenigTelearbeitstage);
        Assert.AreEqual((PruefSchwere.BitteAnsehen, (decimal?)290.00m), (hinweis.Schwere, hinweis.Betrag));
    }

    [TestMethod]
    [DataRow(0, 0.00)]
    [DataRow(25, 0.00)]
    [DataRow(26, 200.00, DisplayName = "26 days are enough")]
    [DataRow(100, 200.00)]
    [DataRow(101, 200.00)]
    public void Mobiliar_2026_NeedsAtLeast26Telearbeitstage(int tage, double abziehbar)
    {
        var grundlagen = Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026, telearbeitstage: tage)], [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 200.00m, 2026)]);

        var mobiliar = Fall.Berechnen(grundlagen).Mobiliar;

        Assert.AreEqual((decimal)abziehbar, mobiliar.Anzusetzen);
        Assert.AreEqual(200.00m - (decimal)abziehbar, mobiliar.VortragInsFolgejahr);
    }

    [TestMethod]
    public void Mobiliar_DaysOfTwoEmployers_CountTogether()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [
                Fall.Dienstverhaeltnis(2026, telearbeitstage: 14, stelle: "Arbeitgeber A", bisMonat: 5),
                Fall.Dienstverhaeltnis(2026, telearbeitstage: 12, stelle: "Arbeitgeber B", vonMonat: 6),
            ],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 200.00m, 2026)]);

        Assert.IsTrue(Fall.Berechnen(grundlagen).Mobiliar.Voraussetzung);
    }

    [TestMethod]
    public void Mobiliar_2027WithAnAgreement_NeedsNoDays()
    {
        var grundlagen = Fall.Grundlagen(2027, [Fall.Dienstverhaeltnis(2027)], [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 260.00m, 2027)], telearbeitVereinbart: true);

        Assert.AreEqual(260.00m, Fall.Berechnen(grundlagen).Mobiliar.Anzusetzen);
    }

    [TestMethod]
    public void Mobiliar_2027WithoutAnAgreement_DeductsNothing()
    {
        var grundlagen = Fall.Grundlagen(2027, [Fall.Dienstverhaeltnis(2027, telearbeitstage: 120)], [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 260.00m, 2027)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual((0m, 260.00m), (berechnung.Mobiliar.Anzusetzen, berechnung.Mobiliar.VortragInsFolgejahr));
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.MobiliarOhneVereinbarung));
    }

    [TestMethod]
    public void Mobiliar_AsWorkEquipment_CountsInFullInItsYear_AndIsNeverDepreciated()
    {
        // Arrange: a height-adjustable desk for 1.480,00 with a useful life of ten years.
        var tisch = Fall.Arbeitsmittel(VeranlagungZeile.ErgonomischesMobiliar, 1_480.00m, new DateOnly(2026, 8, 20), nutzungsdauer: 10);

        // Act
        var imJahr = Fall.Berechnen(Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026, telearbeitstage: 40)], arbeitsmittel: [tisch]));
        var imFolgejahr = Fall.Berechnen(Fall.Grundlagen(2027, [Fall.Dienstverhaeltnis(2027)], arbeitsmittel: [tisch], mobiliarVortrag: imJahr.Mobiliar.VortragInsFolgejahr, telearbeitVereinbart: true));

        // Assert
        Assert.AreEqual((1_480.00m, 300.00m, 1_180.00m), (imJahr.Mobiliar.AufwandDesJahres, imJahr.Mobiliar.Anzusetzen, imJahr.Mobiliar.VortragInsFolgejahr), "No half year, no depreciation.");
        Assert.AreEqual(VeranlagungSchrittArt.Mobiliar, imJahr.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Herleitung[0].Art);
        Assert.AreEqual(new MobiliarErgebnis(0m, 1_180.00m, true, 300.00m, 0m, 300.00m, 880.00m), imFolgejahr.Mobiliar, "Later years only through the carry-forward.");
        Assert.AreEqual(0m, imFolgejahr.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Einzutragen);
    }

    [TestMethod]
    public void Mobiliar_NoPurchaseAndNoCarry_HasNoLine()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, [Fall.Dienstverhaeltnis(2026, telearbeitstage: 80)]));

        Assert.IsNull(berechnung.Zeile(VeranlagungZeile.ErgonomischesMobiliar));
        Assert.AreEqual(new MobiliarErgebnis(0m, 0m, true, 0m, 0m, 0m, 0m), berechnung.Mobiliar);
    }
}
