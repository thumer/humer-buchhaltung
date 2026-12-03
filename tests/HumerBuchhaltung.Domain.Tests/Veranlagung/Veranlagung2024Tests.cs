using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// The Arbeitnehmerveranlagung 2024: the Homeoffice-Pauschale and its difference (§ 26 Z 9 lit. a EStG), the reduction of
/// digital work equipment (§ 16 Abs. 1 Z 7 EStG), furniture with its carry-forward into 2025 (§ 16 Abs. 1 Z 7a lit. a EStG),
/// the Kirchenbeitrag of 600 € (§ 18 Abs. 1 Z 5 EStG), the cases of § 41 Abs. 1 EStG with their deadlines and the
/// Erklärungsgrenze of 13.981 € (§ 42 Abs. 1 Z 3 EStG). Fictitious cases.
/// </summary>
[TestClass]
public sealed class Veranlagung2024Tests
{
    private static Veranlagungsregeln Regeln2024 => Regelwerke.ForJahr(2024).Veranlagung!;

    [TestMethod]
    public void Regeln2024_SayHomeoffice_AndLine158IsForHomeoffice()
    {
        Assert.AreEqual(TelearbeitBegriffe.Homeoffice, Regeln2024.Telearbeit!.Begriffe);
        Assert.AreEqual(TelearbeitBegriffe.Telearbeit, Regelwerke.ForJahr(2025).Veranlagung!.Telearbeit!.Begriffe);
        Assert.AreEqual(("158", "Ergonomisch geeignetes Mobiliar für Homeoffice"), (Regeln2024.Zeile(VeranlagungZeile.ErgonomischesMobiliar).Kennzahl, Regeln2024.Zeile(VeranlagungZeile.ErgonomischesMobiliar).Name));
        Assert.DoesNotContain("Homeoffice", Regelwerke.ForJahr(2025).Veranlagung!.Zeile(VeranlagungZeile.ErgonomischesMobiliar).Name);
    }

    [TestMethod]
    public void Homeoffice_120Days_Count100_TheDifferenceToWhatTheEmployerPaidIsDeductedAutomatically()
    {
        // Arrange: 120 Homeoffice-Tage on the Lohnzettel, 150,00 paid tax-free by the employer.
        var grundlagen = Fall.Grundlagen(2024, [Fall.Dienstverhaeltnis(2024, telearbeitstage: 120, steuerfrei: 150.00m)]);

        // Act
        var berechnung = Fall.Berechnen(grundlagen);

        // Assert
        Assert.AreEqual(new TelearbeitErgebnis(120, 100, 300.00m, 150.00m, 150.00m, 0m, 300.00m), berechnung.Telearbeit);
        Assert.AreEqual(150.00m, berechnung.Werbungskosten.TelearbeitDifferenz);
        var hinweis = berechnung.Hinweis(VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch);
        Assert.AreEqual((PruefSchwere.Hinweis, (decimal?)150.00m), (hinweis.Schwere, hinweis.Betrag));
        Assert.IsFalse(berechnung.Pflichtveranlagung.Pflicht);
    }

    [TestMethod]
    public void DigitaleArbeitsmittel_2024_AreReducedByTheHomeofficePauschale_AndEnteredUnreduced()
    {
        // Arrange: a notebook for 899,00 and 80 Homeoffice-Tage paid in full by the employer.
        var grundlagen = Fall.Grundlagen(
            2024,
            [Fall.Dienstverhaeltnis(2024, telearbeitstage: 80, steuerfrei: 240.00m)],
            [Fall.Position(VeranlagungZeile.DigitaleArbeitsmittel, 899.00m, 2024)]);

        // Act
        var zeile = Fall.Berechnen(grundlagen).Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!;

        // Assert
        Assert.AreEqual(("169", 899.00m, 659.00m, 899.00m), (zeile.Kennzahl, zeile.Summe, zeile.Anzusetzen, zeile.Einzutragen), "Kennzahl 169 without the reduction (Ausfüllhilfe L 1 2024).");
        var kuerzung = zeile.Herleitung.Single(schritt => schritt.Art == VeranlagungSchrittArt.KuerzungTelearbeit);
        Assert.AreEqual((-240.00m, (int?)80), (kuerzung.Betrag, kuerzung.Tage));
    }

    [TestMethod]
    public void Mobiliar_2024With40Days_Deducts300_AndTheCarryIsUsedIn2025()
    {
        // Arrange: a desk for 820,00 in 2024 with 40 Homeoffice-Tage, no new furniture in 2025 and 30 Telearbeitstage.
        var jahr2024 = Fall.Berechnen(Fall.Grundlagen(
            2024,
            [Fall.Dienstverhaeltnis(2024, telearbeitstage: 40)],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 820.00m, 2024)]));

        // Act
        var jahr2025 = Fall.Berechnen(Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, telearbeitstage: 30)],
            mobiliarVortrag: jahr2024.Mobiliar!.VortragInsFolgejahr));

        // Assert
        Assert.AreEqual(new MobiliarErgebnis(820.00m, 0m, true, 0m, 300.00m, 300.00m, 520.00m), jahr2024.Mobiliar);
        Assert.AreEqual(("158", 300.00m, 820.00m), (jahr2024.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Kennzahl, jahr2024.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Anzusetzen, jahr2024.Zeile(VeranlagungZeile.ErgonomischesMobiliar)!.Einzutragen));
        Assert.AreEqual(new MobiliarErgebnis(0m, 520.00m, true, 300.00m, 0m, 300.00m, 220.00m), jahr2025.Mobiliar);
    }

    [TestMethod]
    public void Mobiliar_2024WithFewerThan26Days_DeductsNothing_TheWholeAmountIsCarriedInto2025()
    {
        // Arrange: a chair for 410,00 in 2024 with only 20 Homeoffice-Tage; 26 Telearbeitstage in 2025.
        var jahr2024 = Fall.Berechnen(Fall.Grundlagen(
            2024,
            [Fall.Dienstverhaeltnis(2024, telearbeitstage: 20)],
            [Fall.Position(VeranlagungZeile.ErgonomischesMobiliar, 410.00m, 2024)]));

        // Act
        var jahr2025 = Fall.Berechnen(Fall.Grundlagen(
            2025,
            [Fall.Dienstverhaeltnis(2025, telearbeitstage: 26)],
            mobiliarVortrag: jahr2024.Mobiliar!.VortragInsFolgejahr));

        // Assert
        Assert.AreEqual(new MobiliarErgebnis(410.00m, 0m, false, 0m, 0m, 0m, 410.00m), jahr2024.Mobiliar, "BFG RV/7101397/2024: the carry counts only in a year with 26 days.");
        Assert.AreEqual(410.00m, jahr2024.Hinweis(VeranlagungHinweisCode.MobiliarZuWenigTelearbeitstage).Betrag);
        Assert.AreEqual(new MobiliarErgebnis(0m, 410.00m, true, 300.00m, 0m, 300.00m, 110.00m), jahr2025.Mobiliar);
    }

    [TestMethod]
    public void Kirchenbeitrag_2024_AboveTheMaximum_Counts600()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(
            2024,
            positionen: [Fall.Position(VeranlagungZeile.Kirchenbeitrag, 420.00m, 2024), Fall.Position(VeranlagungZeile.Kirchenbeitrag, 230.00m, 2024, monat: 10)]));

        var zeile = berechnung.Zeile(VeranlagungZeile.Kirchenbeitrag)!;
        Assert.AreEqual((650.00m, 600.00m, 0m), (zeile.Summe, zeile.Anzusetzen, zeile.Einzutragen), "600 € from the Veranlagung 2024 (§ 124b Z 448 EStG); transmitted by the church.");
        Assert.AreEqual(50.00m, berechnung.Hinweis(VeranlagungHinweisCode.HoechstbetragUeberschritten).Betrag);
    }

    [TestMethod]
    public void Krankengeld_2024_IsAPflichtveranlagungUnderZ3_WithoutDeclarationDuty_ApplicationUntil2029()
    {
        var grundlagen = Fall.Grundlagen(
            2024,
            [Fall.Dienstverhaeltnis(2024, bisMonat: 8), Fall.Dienstverhaeltnis(2024, stelle: "Krankenkasse", art: BezugsArt.Krankengeld, vonMonat: 9, bisMonat: 10)]);

        var berechnung = Fall.Berechnen(grundlagen);

        Assert.AreEqual(new PflichtveranlagungTatbestand(PflichtveranlagungGrund.BezuegeNach69, "§ 41 Abs. 1 Z 3 EStG", false), berechnung.Pflichtveranlagung.Gruende.Single());
        Assert.IsTrue(berechnung.Hat(VeranlagungHinweisCode.VeranlagungVonAmtsWegen));
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze), "§ 42 Abs. 1 Z 3 EStG 2024 does not list Z 3.");
        Assert.AreEqual(new DateOnly(2029, 12, 31), berechnung.Pflichtveranlagung.Frist);
    }

    [TestMethod]
    public void TwoSalariesAtTheSameTime_2024_DueByTheEndOfJune2025_AboveAnEinkommenOf13981()
    {
        var grundlagen = Fall.Grundlagen(
            2024,
            [Fall.Dienstverhaeltnis(2024, stelle: "Arbeitgeber A"), Fall.Dienstverhaeltnis(2024, stelle: "Arbeitgeber B", vonMonat: 11)]);

        var berechnung = Fall.Berechnen(grundlagen);

        var pflicht = berechnung.Pflichtveranlagung;
        Assert.AreEqual(new PflichtveranlagungTatbestand(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", true), pflicht.Gruende.Single());
        Assert.AreEqual(
            (new DateOnly(2025, 4, 30), new DateOnly(2025, 6, 30), new DateOnly(2025, 6, 30), new DateOnly(2029, 12, 31), 13_981m),
            (pflicht.AbgabePapier, pflicht.AbgabeElektronisch, pflicht.Frist, pflicht.AntragBis, pflicht.Erklaerungsgrenze));
        Assert.AreEqual(13_981m, berechnung.Hinweis(VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze).Betrag);
    }

    [TestMethod]
    public void HomeofficePauschaleTooHigh_2024_IsAPflichtveranlagungUnderZ13()
    {
        // Arrange: 50 Homeoffice-Tage give 150,00, the employer paid 200,00 tax-free.
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2024, [Fall.Dienstverhaeltnis(2024, telearbeitstage: 50, steuerfrei: 200.00m)]));

        // Assert
        Assert.AreEqual((150.00m, 0m, 50.00m), (berechnung.Telearbeit!.Pauschale, berechnung.Telearbeit.Differenz, berechnung.Telearbeit.ZuVielSteuerfrei));
        Assert.AreEqual(new PflichtveranlagungTatbestand(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, "§ 41 Abs. 1 Z 13 EStG", true), berechnung.Pflichtveranlagung.Gruende.Single());
    }

    [TestMethod]
    public void Veranlagung2024_IsNotProvisional()
    {
        Assert.IsFalse(Fall.Berechnen(Fall.Grundlagen(2024)).Hat(VeranlagungHinweisCode.RegelwerkVorlaeufig));
    }
}
