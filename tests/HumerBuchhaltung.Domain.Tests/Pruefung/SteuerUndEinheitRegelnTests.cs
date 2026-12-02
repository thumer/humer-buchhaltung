using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The rules of Steuerschlüssel and of units (cent and euro, price per kWh), each with what it finds and what it must not find. All values invented.</summary>
[TestClass]
public sealed class SteuerUndEinheitRegelnTests
{
    private static List<PruefBuchung> Netzrechnungen(int monate, decimal netto = 18.40m, string schluessel = "VSt20") =>
        [.. Enumerable.Range(1, monate).Select(monat => Ausgabe(Netzbetreiber, $"NB-{monat}", Tag(monat, 3), netto + (monat / 10m), schluessel))];

    [TestMethod]
    public void SteuerschluesselPartner_FindsAKeyThePartnerNeverHadInTheKategorie()
    {
        var bisher = Netzrechnungen(4);
        var neu = Ausgabe(Netzbetreiber, "NB-9", Tag(9, 3), 18.40m, "VSt10");

        var hinweis = Finde(new SteuerschluesselPartnerRegel(), Grundlagen([neu], bisher)).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "bisher immer mit „20 % Vorsteuer“ (4 Buchungen)");
    }

    [TestMethod]
    public void SteuerschluesselPartner_WithFewBuchungen_HintsAtTheUsualKeyOfThePartner()
    {
        var gutschrift = Einnahme(Stromabnehmer, "GS-1", Tag(2, 5), 80m, "USt20");

        var hinweis = Finde(new SteuerschluesselPartnerRegel(), Grundlagen([gutschrift])).Single();

        Assert.AreEqual(PruefSchwere.Hinweis, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "„Übergang der Steuerschuld (Stromlieferung)“ als üblicher Steuerschlüssel hinterlegt");
    }

    [TestMethod]
    public void SteuerschluesselPartner_IsQuietForTheUsualKey_MixedHistory_OrTooFewBuchungen()
    {
        var gleich = Ausgabe(Netzbetreiber, "NB-9", Tag(9, 3), 18.40m);
        var gemischt = Ausgabe(Elektro, "RE-9", Tag(9, 3), 100m, "VSt10", Instandhaltung);
        var bisherElektro = new[] { Ausgabe(Elektro, "RE-1", Tag(1, 3), 100m, "VSt20", Instandhaltung), Ausgabe(Elektro, "RE-2", Tag(2, 3), 100m, "VSt10", Instandhaltung), Ausgabe(Elektro, "RE-3", Tag(3, 3), 100m, "VSt20", Instandhaltung) };
        var wenige = Ausgabe(Solarteile, "SM-3", Tag(9, 3), 640m, "VSt0", Kleinmaterial);

        Assert.IsEmpty(Finde(new SteuerschluesselPartnerRegel(), Grundlagen([gleich, gemischt, wenige], [.. Netzrechnungen(4), .. bisherElektro])));
    }

    [TestMethod]
    public void SteuerschluesselPartner_IsQuietForARestaurantBillWithBothRates()
    {
        // Food at 10 % before; now food at 10 % and drinks at 20 % on one bill. The usual key of the partner is 10 %.
        var gasthaus = new PruefPartner(Guid.NewGuid(), "Gasthaus Muster", DefaultSteuerschluessel: "VSt10");
        var bisher = Enumerable.Range(1, 3).Select(monat => Ausgabe(gasthaus, $"Bon-{monat}", Tag(monat, 8), 30m, "VSt10", Instandhaltung)).ToList();
        var beides = Ausgabe(gasthaus, "Bon-9", Tag(9, 8), 38.18m, "VSt10", Instandhaltung) with
        {
            Positionen = [Position(38.18m, "VSt10", Instandhaltung, nr: 1), Position(10.25m, "VSt20", Instandhaltung, nr: 2)],
        };
        var nurGetraenke = Ausgabe(gasthaus, "Bon-10", Tag(10, 8), 10.25m, "VSt20", Kleinmaterial);
        var grundlagen = Grundlagen([beides, nurGetraenke], bisher);

        Assert.IsEmpty(Finde(new SteuerschluesselPartnerRegel(), grundlagen with { Partner = [.. grundlagen.Partner, gasthaus] }));
    }

    [TestMethod]
    public void SteuerschluesselAusland_FindsAustrianVorsteuerOnAGermanInvoice_AndAnErwerbFromAustria()
    {
        var deutsch = Ausgabe(Solarteile, "SM-DE-1", Tag(10, 19), 640m, "VSt20", Kleinmaterial);
        var inland = Ausgabe(Elektro, "RE-1", Tag(10, 19), 640m, "IGE20", Kleinmaterial);

        var hinweise = Finde(new SteuerschluesselAuslandRegel(), Grundlagen([deutsch, inland]));

        Assert.HasCount(2, hinweise);
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("sitzt in DE, gebucht ist aber „20 % Vorsteuer“", StringComparison.Ordinal)));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("sitzt laut Stammdaten aber in Österreich", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void SteuerschluesselAusland_IsQuietForTheErwerbFromGermany_AndAForeignFirmWithAustrianUid()
    {
        var erwerb = Ausgabe(Solarteile, "SM-DE-1", Tag(10, 19), 640m, "IGE20", Kleinmaterial);
        var mitAtu = new PruefPartner(Guid.NewGuid(), "Versand Beispiel GmbH", "ATU99999902", "DE");
        var grundlagen = Grundlagen([erwerb, Ausgabe(mitAtu, "V-1", Tag(10, 2), 20m)]);

        Assert.IsEmpty(Finde(new SteuerschluesselAuslandRegel(), grundlagen with { Partner = [.. grundlagen.Partner, mitAtu] }));
    }

    [TestMethod]
    public void KleinunternehmerMitUmsatzsteuer_FindsAnEinnahmeWithTax_UnderTheExemption()
    {
        var profil = Steuerprofil.Create(Guid.NewGuid(), Guid.NewGuid(), new SteuerprofilData(Tag(1, 1, 2025), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Kleinunternehmer, false, UvaZeitraum.Keiner, null));
        var mitSteuer = Einnahme(Elektro, "2026-004", Tag(5, 2), 1200m, "USt20", Instandhaltung);
        var ohneSteuer = Einnahme(Elektro, "2026-005", Tag(5, 3), 1200m, "KU", Instandhaltung);

        var hinweis = Finde(new KleinunternehmerMitUmsatzsteuerRegel(), Grundlagen([mitSteuer, ohneSteuer]) with { Steuerprofile = [profil] }).Single();

        Assert.AreEqual((PruefSchwere.Fehler, mitSteuer.Id.ToString()), (hinweis.Schwere, hinweis.Verweise.Single().Kennung));
        StringAssert.Contains(hinweis.Text, "§ 11 Abs. 12 UStG");
    }

    [TestMethod]
    public void KleinunternehmerMitUmsatzsteuer_IsQuietUnderRegelbesteuerung()
    {
        var profil = Steuerprofil.Create(Guid.NewGuid(), Guid.NewGuid(), new SteuerprofilData(Tag(1, 1, 2025), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Regelbesteuerung, false, UvaZeitraum.Quartal, null));

        Assert.IsEmpty(Finde(new KleinunternehmerMitUmsatzsteuerRegel(), Grundlagen([Einnahme(Elektro, "2026-004", Tag(5, 2), 1200m, "USt20", Instandhaltung)]) with { Steuerprofile = [profil] }));
    }

    [TestMethod]
    public void T4c_BetragFaktor_FindsAnAmountAHundredTimesTheUsual_CentTypedAsEuro()
    {
        // The grid fee is about 18 €; „1.840“ was typed for „18,40“.
        var falsch = Ausgabe(Netzbetreiber, "NB-9", Tag(9, 3), 1840m);

        var hinweis = Finde(new BetragFaktorRegel(), Grundlagen([falsch], Netzrechnungen(6))).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "-Fache");
        StringAssert.Contains(hinweis.Text, "in Cent als Euro");
    }

    [TestMethod]
    public void T4c_BetragFaktor_FindsTheOnePositionOfABillThatIsAHundredTimesOff()
    {
        // Monthly bills of a fixed fee and a small fee per kWh; in November the fee per kWh „4,16“ became „415,80“.
        var bisher = Enumerable.Range(1, 9)
            .Select(monat => Ausgabe(Netzbetreiber, $"NB-{monat}", Tag(monat, 3), 4.80m) with { Positionen = [Position(4.80m, nr: 1), Position(1.20m + (monat * 0.8m), nr: 2)] })
            .ToList();
        var november = Ausgabe(Netzbetreiber, "NB-11", Tag(12, 1), 4.80m) with { Positionen = [Position(4.80m, nr: 1), Position(415.80m, nr: 2)] };

        var hinweis = Finde(new BetragFaktorRegel(), Grundlagen([november], bisher)).Single();

        StringAssert.Contains(hinweis.Text, "Position 2: 415,80 € netto");
        StringAssert.EndsWith(hinweis.Schluessel, "|P2");
    }

    [TestMethod]
    public void T4c_BetragFaktor_FindsAnAmountAHundredthOfTheUsual_EuroTypedAsCent()
    {
        var falsch = Ausgabe(Netzbetreiber, "NB-9", Tag(9, 3), 0.18m);

        StringAssert.Contains(Finde(new BetragFaktorRegel(), Grundlagen([falsch], Netzrechnungen(6))).Single().Text, "in Euro als Cent");
    }

    [TestMethod]
    public void BetragFaktor_HintsAtTenTimesTheUsual_OnlyWhereThePartnerIsSteady()
    {
        var zehnfach = Ausgabe(Netzbetreiber, "NB-9", Tag(9, 3), 184m);

        var hinweis = Finde(new BetragFaktorRegel(), Grundlagen([zehnfach], Netzrechnungen(6))).Single();

        Assert.AreEqual(PruefSchwere.Hinweis, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "rund das Zehnfache");
    }

    [TestMethod]
    public void BetragFaktor_IsQuietForSeasonalCredits_AnAnnualBill_AndTooFewToCompare()
    {
        // Feed-in credits vary tenfold between winter and summer; a summer month is no finding.
        decimal[] monate = [9.11m, 20.03m, 39.41m, 48.16m, 50.18m, 50.48m, 58.05m, 54.83m, 42.61m];
        var gutschriften = monate.Select((netto, index) => Einnahme(Stromabnehmer, $"GS-{index + 1}", Tag(index + 2, 5), netto)).ToList();
        var sommer = Einnahme(Stromabnehmer, "GS-10", Tag(11, 5), 91.20m);

        // Twelve monthly instalments, then the annual statement.
        var jahresrechnung = Ausgabe(Netzbetreiber, "NB-JA", Tag(12, 15), 220.80m);

        // Only two earlier Buchungen of the partner.
        var wenige = Ausgabe(Elektro, "RE-3", Tag(9, 3), 4000m, kategorie: Instandhaltung);
        var bisherElektro = new[] { Ausgabe(Elektro, "RE-1", Tag(1, 3), 40m, kategorie: Instandhaltung), Ausgabe(Elektro, "RE-2", Tag(2, 3), 40m, kategorie: Instandhaltung) };

        Assert.IsEmpty(Finde(new BetragFaktorRegel(), Grundlagen([sommer, jahresrechnung, wenige], [.. gutschriften, .. Netzrechnungen(11), .. bisherElektro])));
    }

    /// <summary>The feed-in credit notes of a year at the plant „PV Dach“: twelve months, together <paramref name="summe"/> net.</summary>
    private static List<PruefBuchung> Gutschriften(Guid anlage, decimal summe) =>
        [.. Enumerable.Range(1, 12).Select(monat => Einnahme(Stromabnehmer, $"GS-{monat}", Tag(monat, 5), summe / 12m) with { TechnischeAnlageId = anlage })];

    [TestMethod]
    public void T4c_PreisJeKwh_FindsAnOwnValueInEuroInsteadOfCent_AndFeedInCreditsAHundredTimesTooHigh()
    {
        var standort = Guid.NewGuid();
        var dach = Guid.NewGuid();
        var grundlagen = Grundlagen(Gutschriften(dach, 35_000m)) with
        {
            Strom = [new PruefStrom(standort, "Wohnhaus", WertJeKwh: 7.12m, VerkaufKwh: 5_000m, Anlagen: [dach])],
        };

        var hinweise = Finde(new PreisJeKwhRegel(), grundlagen);

        Assert.HasCount(2, hinweise);
        Assert.IsTrue(hinweise.All(hinweis => hinweis.Verweise.Single() is { Art: PruefVerweisArt.Eigenverbrauch } verweis && verweis.Kennung == standort.ToString()));
        StringAssert.Contains(hinweise[0].Text, "712,0 Cent je kWh");
        StringAssert.Contains(hinweise[1].Text, "700,0 Cent je kWh");
    }

    [TestMethod]
    public void PreisJeKwh_IsQuietForUsualPrices_WithoutQuantities_AndForCreditsOfAnotherStandort()
    {
        var dach = Guid.NewGuid();
        var wiese = Guid.NewGuid();
        var grundlagen = Grundlagen([.. Gutschriften(dach, 352.44m), .. Gutschriften(wiese, 35_000m)]) with
        {
            Strom =
            [
                new PruefStrom(Guid.NewGuid(), "Wohnhaus", WertJeKwh: 0.071m, VerkaufKwh: 5_000m, Anlagen: [dach]),
                new PruefStrom(Guid.NewGuid(), "Musterwiese", WertJeKwh: null, VerkaufKwh: null, Anlagen: [wiese]),
            ],
        };

        Assert.IsEmpty(Finde(new PreisJeKwhRegel(), grundlagen));
    }

    [TestMethod]
    public void BetragFaktor_AHundredfoldAmount_IsOnlyAHint_WhereThePartnerBuysMixedThings()
    {
        // Small parts, then a device: a hundred times the usual, yet plausible.
        decimal[] teile = [12.40m, 48.00m, 3.90m, 25.00m];
        var bisher = teile.Select((netto, index) => Ausgabe(Elektro, $"RE-{index}", Tag(index + 1, 3), netto, kategorie: Kleinmaterial)).ToList();
        var geraet = Ausgabe(Elektro, "RE-9", Tag(9, 3), 1_890m, kategorie: Kleinmaterial);

        var hinweis = Finde(new BetragFaktorRegel(), Grundlagen([geraet], bisher)).Single();

        Assert.AreEqual(PruefSchwere.Hinweis, hinweis.Schwere);
    }
}
