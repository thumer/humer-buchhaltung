using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// Work equipment (§ 16 Abs. 1 Z 7 and 8 EStG): above the limit for geringwertige Wirtschaftsgüter depreciated by the plan of the
/// Anlagen with the Halbjahresregel, the business share of each year rounded to cents; up to the limit in full in its year.
/// The Lohnzettel carry no Telearbeitstage, so nothing is reduced. Fictitious cases.
/// </summary>
[TestClass]
public sealed class ArbeitsmittelTests
{
    /// <summary>A laptop for 1.350,00 over three years, put into use in the second half of 2025, 40 % private.</summary>
    private static VeranlagungArbeitsmittel Laptop(Anfangsbestand? anfangsbestand = null, DateOnly? abgang = null) =>
        Fall.Arbeitsmittel(VeranlagungZeile.DigitaleArbeitsmittel, 1_350.00m, new DateOnly(2025, 9, 15), nutzungsdauer: 3, privatanteil: 40m, anfangsbestand, abgang);

    private static VeranlagungZeileErgebnis Zeile(int jahr, VeranlagungArbeitsmittel arbeitsmittel, VeranlagungZeile zeile = VeranlagungZeile.DigitaleArbeitsmittel) =>
        Fall.Berechnen(Fall.Grundlagen(jahr, arbeitsmittel: [arbeitsmittel])).Zeile(zeile)!;

    [TestMethod]
    public void Arbeitsmittel_BoughtInTheSecondHalf_GetsHalfTheDepreciation_ItsBusinessShare()
    {
        var zeile = Zeile(2025, Laptop());

        var schritt = zeile.Herleitung[0];
        Assert.AreEqual(VeranlagungSchrittArt.Abschreibung, schritt.Art);
        Assert.AreEqual((135.00m, (decimal?)225.00m, (decimal?)40m), (schritt.Betrag, schritt.Ausgangsbetrag, schritt.PrivatanteilProzent), "Half of 450,00; 60 % of it.");
        Assert.AreEqual(new ArbeitsmittelAbschreibung(1_350.00m, 3, 450.00m, true, 225.00m, 1_125.00m), schritt.Abschreibung);
        Assert.AreEqual((135.00m, 135.00m), (zeile.Anzusetzen, zeile.Einzutragen));
    }

    [TestMethod]
    [DataRow(2026)]
    [DataRow(2027)]
    public void Arbeitsmittel_InTheFollowingYears_GetsTheFullYearlyAmount(int jahr)
    {
        var schritt = Zeile(jahr, Laptop()).Herleitung[0];

        Assert.AreEqual((270.00m, (decimal?)450.00m, false), (schritt.Betrag, schritt.Ausgangsbetrag, schritt.Abschreibung!.HalbesJahr));
    }

    [TestMethod]
    public void Arbeitsmittel_TakenOverWithADifferentBookValue_GoesOnFromIt_AndSaysSo()
    {
        // Arrange: recorded with a book value of 1.000,00 at the end of 2025; the plan says 1.125,00.
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, arbeitsmittel: [Laptop(new Anfangsbestand(2025, 1_000.00m))]));

        // Act
        var schritt = berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Herleitung[0];

        // Assert
        Assert.AreEqual((270.00m, 550.00m), (schritt.Betrag, schritt.Abschreibung!.BuchwertEnde));
        Assert.AreEqual(-125.00m, berechnung.Hinweis(VeranlagungHinweisCode.UebernahmeBuchwertWeichtAb).Betrag);
    }

    [TestMethod]
    public void Arbeitsmittel_TakenOverWithTheBookValueOfThePlan_GivesNoHint()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, arbeitsmittel: [Laptop(new Anfangsbestand(2025, 1_125.00m))]));

        Assert.AreEqual(270.00m, berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Anzusetzen);
        Assert.IsFalse(berechnung.Hat(VeranlagungHinweisCode.UebernahmeBuchwertWeichtAb));
    }

    [TestMethod]
    public void Arbeitsmittel_SoldInTheFirstHalf_GetsHalfTheDepreciation_TheRestIsPointedOut()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2026, arbeitsmittel: [Laptop(abgang: new DateOnly(2026, 5, 10))]));

        var schritt = berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel)!.Herleitung[0];
        Assert.AreEqual((135.00m, true), (schritt.Betrag, schritt.Abschreibung!.HalbesJahr));
        var hinweis = berechnung.Hinweis(VeranlagungHinweisCode.RestbuchwertBeiAbgang);
        Assert.AreEqual((PruefSchwere.BitteAnsehen, (decimal?)540.00m), (hinweis.Schwere, hinweis.Betrag), "60 % of the remaining 900,00, not deducted.");
    }

    [TestMethod]
    public void Arbeitsmittel_AfterTheAbgang_IsGone()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2027, arbeitsmittel: [Laptop(abgang: new DateOnly(2026, 5, 10))]));

        Assert.IsNull(berechnung.Zeile(VeranlagungZeile.DigitaleArbeitsmittel));
    }

    [TestMethod]
    public void Arbeitsmittel_ExactlyAtTheGwgLimit_IsDeductedInFullInItsYear()
    {
        var zeile = Zeile(2026, Fall.Arbeitsmittel(VeranlagungZeile.Arbeitsmittel, 1_000.00m, new DateOnly(2026, 11, 3), privatanteil: 40m), VeranlagungZeile.Arbeitsmittel);

        Assert.AreEqual((VeranlagungSchrittArt.Sofortabzug, 600.00m), (zeile.Herleitung[0].Art, zeile.Herleitung[0].Betrag), "No half year: 1.000,00 is geringwertig (§ 13 EStG).");
    }

    [TestMethod]
    public void Arbeitsmittel_OneCentAboveTheGwgLimit_IsDepreciated_RoundedPerShare()
    {
        var zeile = Zeile(2026, Fall.Arbeitsmittel(VeranlagungZeile.Arbeitsmittel, 1_000.01m, new DateOnly(2026, 2, 10), privatanteil: 40m), VeranlagungZeile.Arbeitsmittel);

        var schritt = zeile.Herleitung[0];
        Assert.AreEqual(VeranlagungSchrittArt.Abschreibung, schritt.Art);
        Assert.AreEqual((200.00m, (decimal?)333.34m), (schritt.Betrag, schritt.Ausgangsbetrag), "1.000,01 / 3 = 333,34; 60 % = 200,004.");
        Assert.AreEqual(-0.004m, schritt.Rundung);
    }

    [TestMethod]
    public void Arbeitsmittel_UsefulLifeOfOneYear_IsDeductedInFull()
    {
        var zeile = Zeile(2026, Fall.Arbeitsmittel(VeranlagungZeile.Arbeitsmittel, 1_800.00m, new DateOnly(2026, 9, 1), nutzungsdauer: 1), VeranlagungZeile.Arbeitsmittel);

        Assert.AreEqual((VeranlagungSchrittArt.Sofortabzug, 1_800.00m), (zeile.Herleitung[0].Art, zeile.Anzusetzen));
    }

    [TestMethod]
    public void Arbeitsmittel_PutIntoUseAfterTheYear_CountsNothing()
    {
        var berechnung = Fall.Berechnen(Fall.Grundlagen(2025, arbeitsmittel: [Fall.Arbeitsmittel(VeranlagungZeile.Arbeitsmittel, 640.00m, new DateOnly(2026, 1, 8))]));

        Assert.IsEmpty(berechnung.Zeilen);
    }

    [TestMethod]
    public void Arbeitsmittel_InALineWithoutEquipment_IsRefused()
    {
        var buch = Fall.Arbeitsmittel(VeranlagungZeile.Fachliteratur, 1_200.00m, new DateOnly(2026, 4, 1));

        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, arbeitsmittel: [buch])));
    }

    [TestMethod]
    public void Mobiliar_WithABookValue_IsRefused_FurnitureIsCarriedForwardInstead()
    {
        var stuhl = Fall.Arbeitsmittel(VeranlagungZeile.ErgonomischesMobiliar, 890.00m, new DateOnly(2024, 4, 1), anfangsbestand: new Anfangsbestand(2024, 590.00m));

        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2026, arbeitsmittel: [stuhl])));
    }

    [TestMethod]
    public void Arbeitsmittel_TakenOverAtTheEndOfTheYearItself_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Fall.Berechnen(Fall.Grundlagen(2025, arbeitsmittel: [Laptop(new Anfangsbestand(2025, 1_125.00m))])));
    }

    [TestMethod]
    public void Behandlung_UpToTheLimitOrOneYear_IsDeductedAtOnce_FurnitureNeverDepreciated()
    {
        var regelwerk = Regelwerke.ForJahr(2025);

        Assert.AreEqual(ArbeitsmittelBehandlung.Sofortabzug, ArbeitsmittelBehandlungen.Fuer(regelwerk, VeranlagungZeile.Arbeitsmittel, 1_000.00m, 4));
        Assert.AreEqual(ArbeitsmittelBehandlung.Abschreibung, ArbeitsmittelBehandlungen.Fuer(regelwerk, VeranlagungZeile.Arbeitsmittel, 1_000.01m, 4));
        Assert.AreEqual(ArbeitsmittelBehandlung.Sofortabzug, ArbeitsmittelBehandlungen.Fuer(regelwerk, VeranlagungZeile.DigitaleArbeitsmittel, 1_350.00m, 1));
        Assert.AreEqual(ArbeitsmittelBehandlung.Mobiliar, ArbeitsmittelBehandlungen.Fuer(regelwerk, VeranlagungZeile.ErgonomischesMobiliar, 2_400.00m, 10));
    }

    [TestMethod]
    public void Behandlung_IsWhatTheCalculationDoes()
    {
        var stuhl = Fall.Arbeitsmittel(VeranlagungZeile.ErgonomischesMobiliar, 489.00m, new DateOnly(2025, 4, 3), nutzungsdauer: 5);
        var drucker = Fall.Arbeitsmittel(VeranlagungZeile.Arbeitsmittel, 899.00m, new DateOnly(2025, 4, 3), nutzungsdauer: 4);

        Assert.AreEqual(VeranlagungSchrittArt.Abschreibung, Zeile(2025, Laptop()).Herleitung.First().Art);
        Assert.AreEqual(VeranlagungSchrittArt.Sofortabzug, Zeile(2025, drucker, VeranlagungZeile.Arbeitsmittel).Herleitung.First().Art);
        Assert.AreEqual(VeranlagungSchrittArt.Mobiliar, Zeile(2025, stuhl, VeranlagungZeile.ErgonomischesMobiliar).Herleitung.First().Art);
    }
}
