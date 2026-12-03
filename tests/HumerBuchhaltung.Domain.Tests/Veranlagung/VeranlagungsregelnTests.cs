using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// The rules of the Arbeitnehmerveranlagung per year, pinned to the values checked at the source (see <c>VeranlagungBausteine</c>
/// and docs/VERANLAGUNG.md). A change of a Kennzahl or an amount must be a deliberate change of these tests.
/// </summary>
[TestClass]
public sealed class VeranlagungsregelnTests
{
    private static Veranlagungsregeln Regeln(int jahr) => Regelwerke.ForJahr(jahr).Veranlagung!;

    [TestMethod]
    public void EveryRuleSet_HasTheRulesOfTheVeranlagung()
    {
        foreach (var jahr in Regelwerke.Jahre)
        {
            var regeln = Regelwerke.ForJahr(jahr).Veranlagung;

            Assert.IsNotNull(regeln, $"Regelwerk {jahr} has no rules for the Arbeitnehmerveranlagung.");
            Assert.AreEqual(132m, regeln.Werbungskostenpauschale, "§ 16 Abs. 3 EStG.");
            Assert.AreEqual(730m, regeln.Freibetrag.Betrag, "§ 39 Abs. 5 EStG.");
            Assert.AreEqual(5, regeln.Fristen.AntragsfristJahre, "§ 41 Abs. 2 EStG.");
            Assert.AreEqual(600m, regeln.Zeile(VeranlagungZeile.Kirchenbeitrag).Hoechstbetrag, "§ 18 Abs. 1 Z 5 EStG.");
            Assert.AreEqual(300m, regeln.Mobiliar.Hoechstbetrag, "§ 16 Abs. 1 Z 7a EStG.");
        }
    }

    [TestMethod]
    [DataRow(2024)]
    [DataRow(2025)]
    [DataRow(2026)]
    [DataRow(2027)]
    public void Kennzahlen_OfTheYear_AreThoseOfTheFormsL1_2024To2026(int jahr)
    {
        var erwartet = new (VeranlagungZeile, string?)[]
        {
            (VeranlagungZeile.Berufsverbaende, "717"),
            (VeranlagungZeile.ErgonomischesMobiliar, "158"),
            (VeranlagungZeile.Pflichtbeitraege, "274"),
            (VeranlagungZeile.DigitaleArbeitsmittel, "169"),
            (VeranlagungZeile.Arbeitsmittel, "719"),
            (VeranlagungZeile.Fachliteratur, "720"),
            (VeranlagungZeile.Reisekosten, "721"),
            (VeranlagungZeile.Fortbildung, "722"),
            (VeranlagungZeile.Familienheimfahrten, "300"),
            (VeranlagungZeile.DoppelteHaushaltsfuehrung, "723"),
            (VeranlagungZeile.Arbeitszimmer, "159"),
            (VeranlagungZeile.SonstigeWerbungskosten, "724"),
            (VeranlagungZeile.Kirchenbeitrag, "458"),
            (VeranlagungZeile.Spenden, null),
            (VeranlagungZeile.FreiwilligeWeiterversicherung, "284"),
            (VeranlagungZeile.Steuerberatungskosten, "460"),
            (VeranlagungZeile.RentenDauerndeLasten, "280"),
            (VeranlagungZeile.Krankheitskosten, "730"),
            (VeranlagungZeile.Begraebniskosten, "731"),
            (VeranlagungZeile.Kurkosten, "734"),
            (VeranlagungZeile.SonstigeAussergewoehnlicheBelastungen, "735"),
            (VeranlagungZeile.Katastrophenschaeden, "475"),
            (VeranlagungZeile.Nebeneinkuenfte, null),
        };

        CollectionAssert.AreEqual(erwartet, Regeln(jahr).Zeilen.Select(regel => (regel.Zeile, regel.Kennzahl)).ToArray());
    }

    [TestMethod]
    public void AufPauschaleAngerechnet_OnlyTheLinesOfSection16Abs3_ThatAreNotExempt()
    {
        var angerechnet = Regeln(2026).Zeilen.Where(regel => regel.AufPauschaleAngerechnet).Select(regel => regel.Kennzahl).ToArray();

        CollectionAssert.AreEqual(new[] { "169", "719", "720", "721", "722", "300", "723", "159", "724" }, angerechnet, "717, 274 and 158 are deducted in addition to the Pauschale.");
    }

    [TestMethod]
    public void Erfassung_TransmittedLines_AreKirchenbeitragSpendenAndWeiterversicherung()
    {
        var uebermittelt = Regeln(2026).Zeilen.Where(regel => regel.Erfassung == VeranlagungErfassung.AutomatischUebermittelt).Select(regel => regel.Zeile).ToArray();
        var mitSelbstbehalt = Regeln(2026).Zeilen.Where(regel => regel.MitSelbstbehalt).Select(regel => regel.Kennzahl).ToArray();

        CollectionAssert.AreEqual(new[] { VeranlagungZeile.Kirchenbeitrag, VeranlagungZeile.Spenden, VeranlagungZeile.FreiwilligeWeiterversicherung }, uebermittelt);
        CollectionAssert.AreEqual(new[] { "730", "731", "734", "735" }, mitSelbstbehalt, "475 Katastrophenschäden has no Selbstbehalt (§ 34 Abs. 6 EStG).");
    }

    [TestMethod]
    public void Telearbeit_2024To2026ThreeEurosFor100Days_2027None()
    {
        Assert.AreEqual(new TelearbeitRegel(3m, 100) { Begriffe = TelearbeitBegriffe.Homeoffice }, Regeln(2024).Telearbeit, "2024 under the name Homeoffice.");
        Assert.AreEqual(new TelearbeitRegel(3m, 100), Regeln(2025).Telearbeit);
        Assert.AreEqual(new TelearbeitRegel(3m, 100), Regeln(2026).Telearbeit);
        Assert.AreEqual(300m, Regeln(2026).Telearbeit!.Hoechstbetrag);
        Assert.IsNull(Regeln(2027).Telearbeit, "Abolished by the Budgetbegleitgesetz 2027–2028.");
    }

    [TestMethod]
    public void Mobiliar_26DaysIn2024To2026_AnAgreementFrom2027()
    {
        Assert.AreEqual(new MobiliarRegel(300m, 26, false), Regeln(2024).Mobiliar);
        Assert.AreEqual(new MobiliarRegel(300m, 26, false), Regeln(2025).Mobiliar);
        Assert.AreEqual(new MobiliarRegel(300m, 26, false), Regeln(2026).Mobiliar);
        Assert.AreEqual(new MobiliarRegel(300m, null, true), Regeln(2027).Mobiliar);
    }

    [TestMethod]
    [DataRow(2024, 13_981)]
    [DataRow(2025, 14_517)]
    [DataRow(2026, 14_769)]
    [DataRow(2027, 15_104)]
    public void Erklaerungsgrenze_OfTheYear_IsThatOfSection42(int jahr, int grenze)
    {
        Assert.AreEqual((decimal)grenze, Regeln(jahr).Erklaerungsgrenze);
    }

    [TestMethod]
    public void Pflichtveranlagung_Fundstellen_FollowTheNumberingOfTheYear()
    {
        static string[] Fundstellen(int jahr) => [.. Regeln(jahr).Pflichtveranlagung.Select(tatbestand => $"{tatbestand.Grund}: {tatbestand.Fundstelle}")];

        CollectionAssert.AreEqual(
            new[] { "Nebeneinkuenfte: § 41 Abs. 1 Z 1 EStG", "MehrereBezuegeGleichzeitig: § 41 Abs. 1 Z 2 EStG", "BezuegeNach69: § 41 Abs. 1 Z 3 EStG", "TelearbeitspauschaleZuHoch: § 41 Abs. 1 Z 13 EStG" },
            Fundstellen(2024));
        CollectionAssert.AreEqual(
            new[] { "Nebeneinkuenfte: § 41 Abs. 1 Z 1 EStG", "MehrereBezuegeGleichzeitig: § 41 Abs. 1 Z 2 EStG", "BezuegeNach69: § 41 Abs. 1 Z 3 EStG", "TelearbeitspauschaleZuHoch: § 41 Abs. 1 Z 13 EStG" },
            Fundstellen(2025));
        CollectionAssert.AreEqual(
            new[] { "Nebeneinkuenfte: § 41 Abs. 1 Z 1 EStG", "MehrereBezuegeGleichzeitig: § 41 Abs. 1 Z 2 EStG", "BezuegeNach69: § 41 Abs. 1 Z 10 EStG", "TelearbeitspauschaleZuHoch: § 41 Abs. 1 Z 12 lit. f EStG" },
            Fundstellen(2026));
        CollectionAssert.AreEqual(
            new[] { "Nebeneinkuenfte: § 41 Abs. 1 Z 1 EStG", "MehrereBezuegeGleichzeitig: § 41 Abs. 1 Z 2 EStG", "BezuegeNach69: § 41 Abs. 1 Z 10 EStG" },
            Fundstellen(2027));
        Assert.IsFalse(Regeln(2026).Tatbestand(PflichtveranlagungGrund.BezuegeNach69)!.ErklaerungspflichtUeberGrenze, "§ 42 Abs. 1 Z 3 EStG does not list § 69.");
    }

    [TestMethod]
    public void Vorlaeufig_Only2027_TheKennzahlenOfTheFormL1()
    {
        var punkt = Regelwerke.ForJahr(2027).VorlaeufigFuer(RegelwerkBereich.Veranlagung).Single();

        Assert.IsTrue(punkt.Text.StartsWith("Arbeitnehmerveranlagung 2027 vorläufig:", StringComparison.Ordinal), "Not the prefix of the UVA, whose exports look for it.");
        Assert.Contains("L 1", punkt.Text);
        Assert.IsEmpty(Regelwerke.ForJahr(2024).VorlaeufigFuer(RegelwerkBereich.Veranlagung));
        Assert.IsEmpty(Regelwerke.ForJahr(2025).VorlaeufigFuer(RegelwerkBereich.Veranlagung));
        Assert.IsEmpty(Regelwerke.ForJahr(2026).VorlaeufigFuer(RegelwerkBereich.Veranlagung));
    }

    [TestMethod]
    [DataRow("-200.00", "0", DisplayName = "a loss")]
    [DataRow("0", "0")]
    [DataRow("500.00", "500.00")]
    [DataRow("730.00", "730.00", DisplayName = "the allowance itself")]
    [DataRow("730.01", "729.99", DisplayName = "one cent above shrinks it by a cent")]
    [DataRow("1000.00", "460.00")]
    [DataRow("1459.99", "0.01")]
    [DataRow("1460.00", "0", DisplayName = "twice the allowance")]
    [DataRow("2000.00", "0")]
    public void Freibetrag_Abzug_ShrinksAbove730ToZeroAt1460(string einkuenfte, string erwartet)
    {
        Assert.AreEqual(Fall.Euro(erwartet), Regeln(2026).Freibetrag.Abzug(Fall.Euro(einkuenfte)));
    }

    [TestMethod]
    public void Fristen_2025_EndOfAprilEndOfJuneAndFiveYears()
    {
        var fristen = Regeln(2025).Fristen;

        Assert.AreEqual(new DateOnly(2026, 4, 30), fristen.AbgabePapier(2025));
        Assert.AreEqual(new DateOnly(2026, 6, 30), fristen.AbgabeElektronisch(2025));
        Assert.AreEqual(new DateOnly(2030, 12, 31), fristen.AntragBis(2025));
    }

    [TestMethod]
    public void Fristen_2027_EndOfAprilOnASunday_MovesPastTheStaatsfeiertag()
    {
        var fristen = Regeln(2027).Fristen;

        Assert.AreEqual(new DateOnly(2028, 5, 2), fristen.AbgabePapier(2027), "30.04.2028 is a Sunday and 01.05. the Staatsfeiertag (§ 108 Abs. 3 BAO).");
        Assert.AreEqual(new DateOnly(2028, 6, 30), fristen.AbgabeElektronisch(2027));
        Assert.AreEqual(new DateOnly(2032, 12, 31), fristen.AntragBis(2027));
    }

    [TestMethod]
    public void Veranlagungsregeln_WithoutALine_AreRefused()
    {
        var vorlage = Regeln(2026);

        Assert.ThrowsExactly<ArgumentException>(() => new Veranlagungsregeln(
            [.. vorlage.Zeilen.Skip(1)],
            vorlage.Werbungskostenpauschale,
            vorlage.Telearbeit,
            vorlage.Mobiliar,
            vorlage.Freibetrag,
            vorlage.Erklaerungsgrenze,
            vorlage.Pflichtveranlagung,
            vorlage.Fristen));
    }

    [TestMethod]
    public void Veranlagungsregeln_TelearbeitAsCaseWithoutTelearbeit_AreRefused()
    {
        var vorlage = Regeln(2026);

        Assert.ThrowsExactly<ArgumentException>(() => new Veranlagungsregeln(
            vorlage.Zeilen,
            vorlage.Werbungskostenpauschale,
            telearbeit: null,
            vorlage.Mobiliar,
            vorlage.Freibetrag,
            vorlage.Erklaerungsgrenze,
            vorlage.Pflichtveranlagung,
            vorlage.Fristen));
    }
}
