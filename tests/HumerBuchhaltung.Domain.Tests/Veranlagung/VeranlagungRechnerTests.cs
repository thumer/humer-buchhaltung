using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// The lines of the Veranlagung: business shares rounded per position, maxima, the Werbungskostenpauschale, transmitted lines,
/// sums per group, hints and refused input. Fictitious cases.
/// </summary>
[TestClass]
public sealed class VeranlagungRechnerTests
{
    [TestMethod]
    public void Positionen_WithAPrivatanteil_AreRoundedEach_AndTheSumIsMadeOfRoundedShares()
    {
        // Arrange: an internet bill 59,99 with 40 % private and a cable 12,45 with 50 % private.
        var grundlagen = Fall.Grundlagen(
            2027,
            positionen:
            [
                Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 59.99m, 2027, privatanteil: 40m),
                Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 12.45m, 2027, privatanteil: 50m, monat: 4),
            ]);

        // Act
        var zeile = Fall.Berechnen(grundlagen).Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!;

        // Assert
        Assert.AreEqual((35.99m, -0.004m), (zeile.Herleitung[0].Betrag, zeile.Herleitung[0].Rundung), "35,994 rounds down.");
        Assert.AreEqual((6.23m, 0.005m), (zeile.Herleitung[1].Betrag, zeile.Herleitung[1].Rundung), "6,225 rounds half away from zero.");
        Assert.AreEqual((42.22m, 42.22m), (zeile.Summe, zeile.Anzusetzen));
    }

    [TestMethod]
    public void Kirchenbeitrag_AboveTheMaximum_Counts600_AndIsNotEntered()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            positionen: [Fall.Position(VeranlagungZeile.Kirchenbeitrag, 380.00m, 2026), Fall.Position(VeranlagungZeile.Kirchenbeitrag, 260.00m, 2026, monat: 9)]);

        var berechnung = Fall.Berechnen(grundlagen);

        var zeile = berechnung.Zeile(VeranlagungZeile.Kirchenbeitrag)!;
        Assert.AreEqual((640.00m, 600.00m, 0m), (zeile.Summe, zeile.Anzusetzen, zeile.Einzutragen), "Transmitted by the church; Kennzahl 458 only for a differing amount.");
        Assert.AreEqual((-40.00m, (decimal?)600.00m), (zeile.Herleitung[3].Betrag, zeile.Herleitung[3].Ausgangsbetrag));
        Assert.AreEqual(40.00m, berechnung.Hinweis(VeranlagungHinweisCode.HoechstbetragUeberschritten).Betrag);
        Assert.AreEqual(600.00m, berechnung.Hinweis(VeranlagungHinweisCode.AutomatischUebermittelt).Betrag);
    }

    [TestMethod]
    public void Werbungskosten_BelowThePauschale_ChangeNothing_AndAreSaidToDoSo()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Fachliteratur, 89.90m, 2026)]));

        Assert.AreEqual(new WerbungskostenErgebnis(89.90m, 0m, 0m, true, 132m, 0m, 132m), berechnung.Werbungskosten);
        Assert.AreEqual(89.90m, berechnung.Hinweis(VeranlagungHinweisCode.WerbungskostenUnterPauschale).Betrag);
    }

    [TestMethod]
    public void Werbungskosten_AboveThePauschale_ReplaceIt_LinesWithoutAnrechnungComeOnTop()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            positionen:
            [
                Fall.Position(VeranlagungZeile.Fortbildung, 450.00m, 2026),
                Fall.Position(VeranlagungZeile.Reisekosten, 120.40m, 2026),
                Fall.Position(VeranlagungZeile.Berufsverbaende, 180.00m, 2026),
            ]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new WerbungskostenErgebnis(570.40m, 180.00m, 0m, true, 132m, 438.40m, 750.40m), berechnung.Werbungskosten);
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.WerbungskostenUnterPauschale));
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.NurWennNichtImLohnzettel), "717 only as far as the employer did not deduct it.");
    }

    [TestMethod]
    public void Werbungskosten_OfAPensionAlone_GetNoPauschale()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, stelle: "Pensionsversicherung", art: BezugsArt.Pension)],
            [Fall.Position(VeranlagungZeile.Fachliteratur, 89.90m, 2026)]);

        var werbungskosten = Fall.Berechnen(grundlagen).Werbungskosten;

        Assert.AreEqual((false, 0m, 89.90m, 89.90m), (werbungskosten.PauschaleAnwendbar, werbungskosten.Pauschale, werbungskosten.UeberDerPauschale, werbungskosten.Insgesamt));
    }

    [TestMethod]
    public void Krankheitskosten_RefundAboveTheCosts_CountsAsZero()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            positionen: [Fall.Position(VeranlagungZeile.Krankheitskosten, 120.00m, 2026), Fall.Position(VeranlagungZeile.Krankheitskosten, -150.00m, 2026, monat: 6)]);

        var berechnung = Fall.Berechnen(grundlagen);

        var zeile = berechnung.Zeile(VeranlagungZeile.Krankheitskosten)!;
        Assert.AreEqual((-30.00m, 0m, 0m), (zeile.Summe, zeile.Anzusetzen, zeile.Einzutragen));
        Assert.AreEqual(VeranlagungSchrittArt.NichtUnterNull, zeile.Herleitung[3].Art);
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.ZeileNegativ));
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.Selbstbehalt), "Nothing left for a Selbstbehalt.");
    }

    [TestMethod]
    public void Krankheitskosten_AreEntered_AndTheSelbstbehaltIsPointedOut()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2025, positionen: [Fall.Position(VeranlagungZeile.Krankheitskosten, 1_385.00m, 2025)]));

        var zeile = berechnung.Zeile(VeranlagungZeile.Krankheitskosten)!;
        Assert.AreEqual(("730", 1_385.00m), (zeile.Kennzahl, zeile.Einzutragen));
        Assert.AreEqual(VeranlagungZeile.Krankheitskosten, berechnung.Hinweis(VeranlagungHinweisCode.Selbstbehalt).Zeile);
    }

    [TestMethod]
    public void Spenden_HaveNoKennzahl_AndTheLimitOfTenPercentIsPointedOut()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Spenden, 150.00m, 2026)]));

        var zeile = berechnung.Zeile(VeranlagungZeile.Spenden)!;
        Assert.AreEqual(((string?)null, 150.00m, 0m), (zeile.Kennzahl, zeile.Anzusetzen, zeile.Einzutragen));
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.SpendenHoechstbetragNichtGeprueft));
    }

    [TestMethod]
    public void Gruppen_SumTheLinesOfEachGroup_InTheOrderOfTheForm()
    {
        // Arrange: positions in no particular order.
        var grundlagen = Fall.Grundlagen(
            2026,
            positionen:
            [
                Fall.Position(VeranlagungZeile.Krankheitskosten, 410.00m, 2026),
                Fall.Position(VeranlagungZeile.Steuerberatungskosten, 240.00m, 2026),
                Fall.Position(VeranlagungZeile.Kirchenbeitrag, 310.00m, 2026),
                Fall.Position(VeranlagungZeile.Arbeitsmittel, 85.00m, 2026),
                Fall.Position(VeranlagungZeile.Fortbildung, 390.00m, 2026),
            ]);

        // Act
        var berechnung = Fall.Berechnen(grundlagen);

        // Assert
        CollectionAssert.AreEqual(
            new[] { "719", "722", "458", "460", "730" },
            berechnung.Zeilen.Select(zeile => zeile.Kennzahl).ToArray());
        Assert.AreEqual(new VeranlagungGruppenSumme(VeranlagungGruppe.Werbungskosten, 475.00m, 475.00m), berechnung.Gruppe(VeranlagungGruppe.Werbungskosten));
        Assert.AreEqual(new VeranlagungGruppenSumme(VeranlagungGruppe.Sonderausgaben, 550.00m, 240.00m), berechnung.Gruppe(VeranlagungGruppe.Sonderausgaben), "The Kirchenbeitrag counts but is transmitted.");
        Assert.AreEqual(new VeranlagungGruppenSumme(VeranlagungGruppe.AussergewoehnlicheBelastungen, 410.00m, 410.00m), berechnung.Gruppe(VeranlagungGruppe.AussergewoehnlicheBelastungen));
        Assert.AreEqual(new VeranlagungGruppenSumme(VeranlagungGruppe.Einkuenfte, 0m, 0m), berechnung.Gruppe(VeranlagungGruppe.Einkuenfte));
    }

    [TestMethod]
    public void Lohnzettel_AreSummedByKennzahl245And260()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [
                new VeranlagungLohnzettel("Arbeitgeber A", BezugsArt.Arbeitgeber, new(2026, 1, 1), new(2026, 4, 30), 11_240.00m, 1_105.12m),
                new VeranlagungLohnzettel("Arbeitgeber B", BezugsArt.Arbeitgeber, new(2026, 5, 1), new(2026, 12, 31), 25_310.50m, 3_877.40m, Pendlerpauschale: 696.00m, Pendlereuro: 232.00m),
            ]);

        var lohnzettel = Fall.Berechnen(grundlagen).Lohnzettel;

        Assert.AreEqual(new LohnzettelSummen(2, 36_550.50m, 4_982.52m, 696.00m, 232.00m), lohnzettel);
    }

    [TestMethod]
    public void Hinweise_PositionWithoutBelegAndAboveTheGwgLimit_ArePointedOut()
    {
        var position = Fall.Position(VeranlagungZeile.Arbeitsmittel, 1_049.00m, 2026, mitBeleg: false);

        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, positionen: [position]));

        Assert.AreEqual((PruefSchwere.Hinweis, position.Referenz), (berechnung.Hinweis(VeranlagungHinweisCode.OhneBeleg).Schwere, berechnung.Hinweis(VeranlagungHinweisCode.OhneBeleg).Referenz));
        Assert.AreEqual((PruefSchwere.BitteAnsehen, (decimal?)1_049.00m), (berechnung.Hinweis(VeranlagungHinweisCode.PositionUeberGwgGrenze).Schwere, berechnung.Hinweis(VeranlagungHinweisCode.PositionUeberGwgGrenze).Betrag));
    }

    [TestMethod]
    public void Hinweise_2027_SayTheRulesAreProvisional_2026DoesNot()
    {
        Assert.IsTrue(Fall.Berechnen(Fall.Grundlagen(2027)).Hat(VeranlagungHinweisCode.RegelwerkVorlaeufig));
        Assert.IsFalse(Fall.Berechnen(Fall.Grundlagen(2026)).Hat(VeranlagungHinweisCode.RegelwerkVorlaeufig));
    }

    [TestMethod]
    public void Hinweise_WithoutLohnzettel_SayOneIsMissing()
    {
        Assert.IsTrue(Fall.Berechnen(Fall.Grundlagen(2026, lohnzettel: [])).Hat(VeranlagungHinweisCode.KeinLohnzettel));
    }

    [TestMethod]
    public void Berechnen_YearWithoutRuleSet_Throws_NoFallback()
    {
        var exception = Assert.ThrowsExactly<RegelwerkNotFoundException>(() => VeranlagungRechner.Berechnen(Fall.Grundlagen(2024, lohnzettel: [])));

        Assert.AreEqual(2024, exception.Jahr);
    }

    [TestMethod]
    public void Berechnen_RuleSetWithoutVeranlagung_Throws()
    {
        var vorlage = Regelwerke.ForJahr(2026);
        var ohne = new Jahresregelwerk(
            2026,
            vorlage.Steuerschluessel,
            vorlage.Uva,
            vorlage.Gliederung,
            vorlage.NichtAnsetzbareKostenarten,
            vorlage.Kilometergeld,
            vorlage.Abschreibung,
            vorlage.GeringwertigeWirtschaftsgueter,
            vorlage.Grundfreibetrag,
            vorlage.Rechnungen);

        Assert.ThrowsExactly<RegelwerkNotFoundException>(() => VeranlagungRechner.Berechnen(ohne, Fall.Grundlagen(2026)));
    }

    [TestMethod]
    public void Berechnen_RuleSetOfAnotherYear_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => VeranlagungRechner.Berechnen(Regelwerke.ForJahr(2025), Fall.Grundlagen(2026)));
    }

    [TestMethod]
    public void Berechnen_PositionPaidInAnotherYear_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Fachliteratur, 49.00m, 2025)])));
    }

    [TestMethod]
    public void Berechnen_AmountWithThreeDecimals_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Fachliteratur, 49.005m, 2026)])));
    }

    [TestMethod]
    public void Berechnen_PrivatanteilAbove100_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, positionen: [Fall.Position(VeranlagungZeile.Fachliteratur, 49.00m, 2026, privatanteil: 120m)])));
    }

    [TestMethod]
    public void Berechnen_LohnzettelReachingIntoTheNextYear_IsRefused()
    {
        var lohnzettel = new VeranlagungLohnzettel(Fall.Arbeitgeber, BezugsArt.Arbeitgeber, new(2026, 3, 1), new(2027, 2, 28), 30_000.00m, 4_000.00m);

        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, [lohnzettel])));
    }

    [TestMethod]
    public void Berechnen_SameInputTwice_GivesTheSameFigures()
    {
        var grundlagen = Fall.Grundlagen(
            2026,
            [Fall.Dienstverhaeltnis(2026, telearbeitstage: 55, steuerfrei: 120.00m)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 349.00m, 2026, privatanteil: 25m), Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 410.00m, 2026)],
            mobiliarVortrag: 35.00m);

        var erste = Fall.Berechnen(grundlagen);
        var zweite = Fall.Berechnen(grundlagen);

        CollectionAssert.AreEqual(erste.Zeilen.SelectMany(zeile => zeile.Herleitung).ToArray(), zweite.Zeilen.SelectMany(zeile => zeile.Herleitung).ToArray());
        CollectionAssert.AreEqual(erste.Hinweise.ToArray(), zweite.Hinweise.ToArray());
        Assert.AreEqual(erste.Mobiliar, zweite.Mobiliar);
    }
}
