using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Eigenverbrauch;

/// <summary>
/// The calculation of the Eigenverbrauch – by an own value per kWh and by the purchase price of the invoices – and its findings.
/// Fictitious figures of a house with a 6,6 kWp roof plant and a storage; a second site has a
/// tracker plant of 18,4 kWp, which does not count here. The supplier changes in May.
/// </summary>
[TestClass]
public sealed class EigenverbrauchRechnerTests
{
    private static readonly Guid AlterLieferant = Guid.CreateVersion7();
    private static readonly Guid NeuerLieferant = Guid.CreateVersion7();

    private static readonly EigenverbrauchAnlage Dach = new("PV Dach", AmStandort: true, IstSpeicher: false, 6.6m, new DateOnly(2024, 9, 16));
    private static readonly EigenverbrauchAnlage Speicher = new("Speicher", AmStandort: true, IstSpeicher: true, null, new DateOnly(2024, 8, 12));
    private static readonly EigenverbrauchAnlage Tracker = new("PV Tracker", AmStandort: false, IstSpeicher: false, 18.4m, new DateOnly(2013, 5, 14));

    /// <summary>A plant of 10 kWp at the house itself that feeds in everything through its own meters.</summary>
    private static readonly EigenverbrauchAnlage Carport = new("PV Carport", AmStandort: true, IstSpeicher: false, 10m, new DateOnly(2020, 3, 2), Einspeisung.Volleinspeisung);

    private static EigenverbrauchQuelleSnapshot[] Mengen(decimal erzeugung, decimal verkauf) =>
    [
        Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
        Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, erzeugung),
        Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, verkauf),
    ];

    private static EigenverbrauchBefund[] ErzeugungPruefen(EigenverbrauchBerechnung berechnung) =>
        [.. berechnung.Befunde.Where(befund => befund is { Bereich: EigenverbrauchBereich.Erzeugung, Stufe: EigenverbrauchBefundStufe.Pruefen })];

    private static EigenverbrauchQuelleSnapshot Quelle(EigenverbrauchMenge menge, EigenverbrauchQuellenArt art, decimal kwh, bool gewaehlt = true) =>
        new(Guid.CreateVersion7(), menge, art, kwh, null, null, null, null, gewaehlt, null);

    private static EigenverbrauchRechnungszeileSnapshot Rechnung(DateOnly von, DateOnly bis, Guid lieferant, decimal kwh, decimal kosten) =>
        new(Guid.CreateVersion7(), von, bis, lieferant, lieferant == AlterLieferant ? "Strom Muster AG" : "Energie Beispiel GmbH", kwh, kosten, null, null, null);

    /// <summary>Three invoices of 2026 across the change of supplier: 2.801,4 kWh for 163,96 € net, 5,8528 Cent exactly.</summary>
    private static readonly EigenverbrauchRechnungszeileSnapshot[] Rechnungen2026 =
    [
        Rechnung(new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 30), AlterLieferant, 1_120m, 66.08m),
        Rechnung(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31), AlterLieferant, 180m, 10.80m),
        Rechnung(new DateOnly(2026, 6, 1), new DateOnly(2026, 12, 31), NeuerLieferant, 1_501.4m, 87.08m),
    ];

    /// <summary>
    /// Bought 2.815 kWh by the meter (the invoices say 2.801,4), produced 6.930 kWh, fed in 3.560 kWh:
    /// 3.370 kWh self-consumed.
    /// </summary>
    /// <summary>A day after the year: the year has ended and can be taken over.</summary>
    private static readonly DateOnly Februar2027 = new(2027, 2, 20);

    private static EigenverbrauchGrundlagen Haus(
        EigenverbrauchUmsatzsteuer umsatzsteuer = EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer,
        IReadOnlyList<EigenverbrauchQuelleSnapshot>? quellen = null,
        IReadOnlyList<EigenverbrauchRechnungszeileSnapshot>? rechnungen = null,
        IReadOnlyList<EigenverbrauchAnlage>? anlagen = null,
        EigenverbrauchVorjahr? vorjahr = null,
        DateOnly? heute = null) =>
        new(
            2026,
            umsatzsteuer,
            umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig ? 20m : 0m,
            quellen ??
            [
                Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
                Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Lieferantenrechnungen, 2_801.4m, gewaehlt: false),
                Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
                Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m),
            ],
            rechnungen ?? Rechnungen2026,
            anlagen ?? [Dach, Speicher, Tracker],
            vorjahr,
            heute ?? Februar2027,
            umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig ? "EVUSt20" : null);

    private static EigenverbrauchBefund[] Befunde(EigenverbrauchBerechnung berechnung, EigenverbrauchBefundCode code) =>
        [.. berechnung.Befunde.Where(befund => befund.Code == code)];

    [TestMethod]
    public void Berechnen_ByThePurchasePrice_GivesQuantitiesPriceAndAmountToTheCent()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus());

        Assert.AreEqual(3_370m, berechnung.EigenverbrauchKwh, "Erzeugung − Verkauf.");
        Assert.AreEqual(6_185m, berechnung.StandortverbrauchKwh, "Zukauf + Erzeugung − Verkauf.");
        Assert.AreEqual((2_801.4m, 163.96m), (berechnung.Preis.KwhSumme, berechnung.Preis.KostenSumme), "Across the change of supplier.");
        Assert.AreEqual(0.058528m, berechnung.Preis.Exakt);
        Assert.AreEqual(0.059m, berechnung.Preis.Gerundet, "To a tenth of a cent: 5,9 Cent.");
        Assert.AreEqual(new EigenverbrauchErgebnis(3_370m, 0.059m, 198.83m, 0m, 198.83m), berechnung.Ergebnis, "3.370 kWh × 0,059 € = 198,83 €.");
        Assert.AreEqual(197.24m, berechnung.BetragMitExaktemPreis, "With the exact price, for information.");
        Assert.IsEmpty(berechnung.Fehlt);
        Assert.Contains("197,24 € statt 198,83 €", Befunde(berechnung, EigenverbrauchBefundCode.ExakterPreis).Single().Text);
        Assert.IsFalse(berechnung.Befunde.Any(befund => befund.Stufe != EigenverbrauchBefundStufe.Information), string.Join(" | ", berechnung.Befunde.Select(befund => befund.Text)));
    }

    [TestMethod]
    public void Berechnen_WithUmsatzsteuer_AddsTwentyPercentOnTheRoundedNetAmount()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig));

        Assert.AreEqual(new EigenverbrauchErgebnis(3_370m, 0.059m, 198.83m, 39.77m, 238.60m), berechnung.Ergebnis);
        Assert.AreEqual(20m, berechnung.UmsatzsteuerSatzProzent);
    }

    [TestMethod]
    public void Preis_IsRoundedFromTheExactQuotient_NeverTwice()
    {
        // 58,50 € for 1.000,001 kWh: 5,84999… Cent. Rounded twice (to six, then three decimals) it would be 5,9 Cent.
        var preis = EigenverbrauchRechner.Preis([EigenverbrauchRechner.Anteil(Rechnung(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), AlterLieferant, 1_000.001m, 58.50m), 2026)]);

        Assert.AreEqual(0.058500m, preis.Exakt);
        Assert.AreEqual(0.058m, preis.Gerundet);
        Assert.AreEqual("5,8 Cent", EigenverbrauchRechner.Cent(preis.Gerundet!.Value));
    }

    [TestMethod]
    public void InvoiceAcrossTheYearBoundary_CountsWithItsDaysInTheYear_AndKeepsItsOwnPrice()
    {
        // November to February: 120 days, 59 of them in 2026.
        var winter = Rechnung(new DateOnly(2025, 11, 1), new DateOnly(2026, 2, 28), AlterLieferant, 960m, 57.60m);

        var anteil = EigenverbrauchRechner.Anteil(winter, 2026);
        var vorjahr = EigenverbrauchRechner.Anteil(winter, 2025);

        Assert.AreEqual((120, 59, 472m, 28.32m), (anteil.Tage, anteil.TageImJahr, anteil.KwhAngesetzt, anteil.KostenAngesetzt));
        Assert.AreEqual((61, 488m, 29.28m), (vorjahr.TageImJahr, vorjahr.KwhAngesetzt, vorjahr.KostenAngesetzt), "Together exactly the invoice, nothing twice.");
        Assert.AreEqual(0.06m, anteil.Preis);
        Assert.AreEqual(0.06m, EigenverbrauchRechner.Preis([anteil]).Exakt, "Only the weight of the line changes, not its price.");
    }

    [TestMethod]
    public void SourcesOfAQuantity_ShowTheirDifferenceToTheChosenOne()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Lieferantenrechnungen, 2_801.4m, gewaehlt: false),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Zaehlerstand, 6_790m, gewaehlt: false),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m),
        ]));

        var zukauf = berechnung.Menge(EigenverbrauchMenge.Zukauf);
        var rechnungen = zukauf.Quellen.Single(quelle => !quelle.Gewaehlt);
        Assert.AreEqual(2_815m, zukauf.Kwh);
        Assert.AreEqual((-13.6m, -0.48m), (rechnungen.DifferenzKwh!.Value, rechnungen.DifferenzProzent!.Value));
        Assert.IsNull(zukauf.Quellen.Single(quelle => quelle.Gewaehlt).DifferenzKwh);

        var abweichungen = Befunde(berechnung, EigenverbrauchBefundCode.QuellenWeichenAb);
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, abweichungen.Single(befund => befund.Bereich == EigenverbrauchBereich.Zukauf).Stufe, "Below 2 %.");
        var erzeugung = abweichungen.Single(befund => befund.Bereich == EigenverbrauchBereich.Erzeugung);
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, erzeugung.Stufe, "140 kWh are 2,02 %.");
        Assert.Contains("Zählerstand −140 kWh (−2,02 %)", erzeugung.Text);
    }

    [TestMethod]
    public void WhatIsMissing_IsListed_AndThereIsNoResultUntilItIsThere()
    {
        var leer = EigenverbrauchRechner.Berechnen(Haus(quellen: [], rechnungen: []));
        var mehrAlsErzeugt = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 3_560m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 6_930m),
        ]));
        var keineGewaehlt = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m, gewaehlt: false),
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Lieferantenrechnungen, 2_801.4m, gewaehlt: false),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m),
        ]));

        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.Zukauf, EigenverbrauchFehlt.Erzeugung, EigenverbrauchFehlt.Verkauf, EigenverbrauchFehlt.Rechnungen }, leer.Fehlt.ToArray());
        Assert.IsNull(leer.Ergebnis);
        Assert.IsNull(leer.Preis.Gerundet);
        Assert.AreEqual(4, leer.Befunde.Count(befund => befund.Stufe == EigenverbrauchBefundStufe.Fehlt));
        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.VerkaufUeberErzeugung }, mehrAlsErzeugt.Fehlt.ToArray());
        Assert.IsNull(mehrAlsErzeugt.Ergebnis);
        Assert.Contains("mehr eingespeist (6.930 kWh) als erzeugt (3.560 kWh)", Befunde(mehrAlsErzeugt, EigenverbrauchBefundCode.VerkaufUeberErzeugung).Single().Text);
        Assert.AreEqual(EigenverbrauchBereich.Verkauf, Befunde(mehrAlsErzeugt, EigenverbrauchBefundCode.VerkaufUeberErzeugung).Single().Bereich);
        Assert.Contains("aber keine gewählt", Befunde(keineGewaehlt, EigenverbrauchBefundCode.QuelleFehlt).Single().Text);
        Assert.IsNull(keineGewaehlt.Ergebnis);
        Assert.AreEqual(3_370m, keineGewaehlt.EigenverbrauchKwh, "The quantities that are there are shown.");
    }

    [TestMethod]
    public void ProductionPerKwp_InsideTheBand_IsAnInformation()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus());

        Assert.AreEqual((6.6m, 1_050m), (berechnung.LeistungKwp!.Value, berechnung.ErtragJeKwp!.Value));
        var befund = Befunde(berechnung, EigenverbrauchBefundCode.ErtragJeKwp).Single();
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, befund.Stufe);
        Assert.Contains("1.050 kWh je kWp", befund.Text);
    }

    [TestMethod]
    public void ProductionOfAllPlants_EnteredForTheHouse_IsFlagged_AndNamedAsSuch()
    {
        // 27.300 kWh would be 4.136 kWh per kWp of the roof, but 1.092 per kWp of roof and trackers together.
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 27_300m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 23_930m),
        ]));

        Assert.AreEqual(4_136m, berechnung.ErtragJeKwp);
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(berechnung, EigenverbrauchBefundCode.ErtragJeKwpHoch).Single().Stufe);
        Assert.Contains("25 kWp, 1.092 kWh je kWp", Befunde(berechnung, EigenverbrauchBefundCode.ErtragPasstZuAllenAnlagen).Single().Text);
        Assert.IsNotNull(berechnung.Ergebnis, "A finding never refuses.");
    }

    [TestMethod]
    public void ProductionPerKwp_LowOrNotComparable_OrWithoutPower_SaysSo()
    {
        var wenig = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 3_000m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 1_200m),
        ]));
        var neu = EigenverbrauchRechner.Berechnen(Haus(anlagen: [Dach with { InBetriebSeit = new DateOnly(2026, 5, 4) }, Tracker]));
        var ohne = EigenverbrauchRechner.Berechnen(Haus(anlagen: [Dach with { PowerKwp = null }, Tracker]));

        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(wenig, EigenverbrauchBefundCode.ErtragJeKwpNiedrig).Single().Stufe);
        Assert.Contains("seit 04.05.2026", Befunde(neu, EigenverbrauchBefundCode.AnlageUnterjaehrig).Single().Text);
        Assert.IsNull(neu.ErtragJeKwp);
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(ohne, EigenverbrauchBefundCode.KeineLeistung).Single().Stufe);
        Assert.IsNull(ohne.LeistungKwp);
    }

    [TestMethod]
    [DataRow(Einspeisung.Ueberschuss)]
    [DataRow(Einspeisung.Keine)]
    [DataRow(null)]
    public void ProductionPerKwp_LeavesOutVolleinspeisungBesideOtherPlants(Einspeisung? einspeisung)
    {
        // 6.930 kWh are 1.050 per kWp of the roof; with the carport's 10 kWp they would be 417 and look too little.
        var dach = Dach with { Einspeisung = einspeisung };

        var berechnung = EigenverbrauchRechner.Berechnen(Haus(anlagen: [dach, Carport, Speicher, Tracker]));

        Assert.IsEmpty(ErzeugungPruefen(berechnung));
        Assert.AreEqual((6.6m, 1_050m), (berechnung.LeistungKwp!.Value, berechnung.ErtragJeKwp!.Value));
        var befund = Befunde(berechnung, EigenverbrauchBefundCode.ErtragJeKwp).Single();
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, befund.Stufe);
        Assert.Contains("bei 6,6 kWp am Standort (ohne Volleinspeisung): 1.050 kWh je kWp, im üblichen Bereich", befund.Text);
        Assert.Contains("Volleinspeisung zählt hier nicht mit (PV Carport, 10 kWp)", befund.Text);
    }

    [TestMethod]
    public void ProductionThatFitsOnlyWithVolleinspeisung_SaysTheEigenverbrauchMayBeTooHigh()
    {
        // 17.430 kWh: 2.641 per kWp of the roof, 1.050 per kWp of roof and carport together.
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen: Mengen(17_430m, 3_560m), anlagen: [Dach with { Einspeisung = Einspeisung.Ueberschuss }, Carport, Speicher, Tracker]));

        var befund = ErzeugungPruefen(berechnung).Single();
        Assert.AreEqual(EigenverbrauchBefundCode.ErtragPasstNurMitVolleinspeisung, befund.Code);
        Assert.Contains("passt nur zusammen mit der Volleinspeisung (16,6 kWp, 1.050 kWh je kWp)", befund.Text);
        Assert.Contains("den Strom von PV Carport, der Verkauf aber nicht", befund.Text);
        Assert.Contains("ist der Eigenverbrauch zu hoch", befund.Text);
        Assert.AreEqual((6.6m, 2_641m), (berechnung.LeistungKwp!.Value, berechnung.ErtragJeKwp!.Value));
        Assert.IsNotNull(berechnung.Ergebnis, "A finding never refuses.");
    }

    [TestMethod]
    [DataRow(3_000, 1_200, EigenverbrauchBefundCode.ErtragJeKwpNiedrig)]
    [DataRow(60_000, 56_000, EigenverbrauchBefundCode.ErtragJeKwpHoch)]
    [DataRow(10_000, 6_000, EigenverbrauchBefundCode.ErtragJeKwpHoch, DisplayName = "Too much for the roof, too little for both")]
    public void ProductionThatFitsNeither_IsStillFlagged_AndNamesWhatIsLeftOut(int erzeugung, int verkauf, EigenverbrauchBefundCode code)
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen: Mengen(erzeugung, verkauf), anlagen: [Dach, Carport, Speicher]));

        var befund = ErzeugungPruefen(berechnung).Single();
        Assert.AreEqual(code, befund.Code);
        Assert.Contains("Volleinspeisung zählt hier nicht mit (PV Carport, 10 kWp)", befund.Text);
    }

    [TestMethod]
    public void VolleinspeisungStartedDuringTheYear_DoesNotStopTheCheckOfTheOthers()
    {
        var neu = Carport with { InBetriebSeit = new DateOnly(2026, 5, 4) };

        var berechnung = EigenverbrauchRechner.Berechnen(Haus(anlagen: [Dach, neu, Speicher]));

        Assert.IsEmpty(Befunde(berechnung, EigenverbrauchBefundCode.AnlageUnterjaehrig));
        Assert.AreEqual(1_050m, berechnung.ErtragJeKwp);
    }

    [TestMethod]
    public void SiteWithNothingButVolleinspeisung_IsCheckedAgainstIt_AndHasNoEigenverbrauch()
    {
        var alles = EigenverbrauchRechner.Berechnen(Haus(quellen: Mengen(10_400m, 10_400m), anlagen: [Carport, Tracker]));
        var rest = EigenverbrauchRechner.Berechnen(Haus(quellen: Mengen(10_400m, 9_000m), anlagen: [Carport, Tracker]));

        Assert.AreEqual((10m, 1_040m), (alles.LeistungKwp!.Value, alles.ErtragJeKwp!.Value));
        Assert.IsEmpty(ErzeugungPruefen(alles));
        Assert.Contains("bei 10 kWp am Standort (nur Volleinspeisung): 1.040 kWh je kWp", Befunde(alles, EigenverbrauchBefundCode.ErtragJeKwp).Single().Text);
        var befund = ErzeugungPruefen(rest).Single();
        Assert.AreEqual(EigenverbrauchBefundCode.NurVolleinspeisung, befund.Code);
        Assert.Contains("Erzeugung − Verkauf ergibt aber 1.400 kWh", befund.Text);
    }

    [TestMethod]
    public void UeberschussWithoutPower_BesideVolleinspeisung_CannotBeChecked()
    {
        var ohneLeistung = Dach with { PowerKwp = null, Einspeisung = Einspeisung.Ueberschuss };

        var berechnung = EigenverbrauchRechner.Berechnen(Haus(anlagen: [ohneLeistung, Carport]));

        var befund = ErzeugungPruefen(berechnung).Single();
        Assert.AreEqual(EigenverbrauchBefundCode.KeineLeistung, befund.Code);
        Assert.Contains("Für die Überschussanlage dieses Standorts", befund.Text);
        Assert.IsNull(berechnung.ErtragJeKwp, "Never measured against the plant that does not count.");
    }

    [TestMethod]
    public void Einspeisung_ChangesNoQuantityPriceOrAmount()
    {
        var ohne = EigenverbrauchRechner.Berechnen(Haus(anlagen: [Dach, Speicher]));
        var mit = EigenverbrauchRechner.Berechnen(Haus(anlagen: [Dach with { Einspeisung = Einspeisung.Ueberschuss }, Carport, Speicher]));

        Assert.AreEqual(ohne.Ergebnis, mit.Ergebnis);
        Assert.AreEqual(ohne.Preis, mit.Preis);
        Assert.AreEqual((ohne.EigenverbrauchKwh, ohne.StandortverbrauchKwh, ohne.EigenverbrauchsanteilProzent), (mit.EigenverbrauchKwh, mit.StandortverbrauchKwh, mit.EigenverbrauchsanteilProzent));
    }

    [TestMethod]
    public void SelfConsumedShare_HasItsBand_WiderWithAStorage()
    {
        var mitSpeicher = EigenverbrauchRechner.Berechnen(Haus());
        var ohneSpeicherViel = EigenverbrauchRechner.Berechnen(Haus(
            quellen:
            [
                Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
                Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
                Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 1_386m),
            ],
            anlagen: [Dach, Tracker]));

        Assert.AreEqual(48.6m, mitSpeicher.EigenverbrauchsanteilProzent);
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, Befunde(mitSpeicher, EigenverbrauchBefundCode.Eigenverbrauchsanteil).Single().Stufe);
        Assert.AreEqual(80m, ohneSpeicherViel.EigenverbrauchsanteilProzent);
        var befund = Befunde(ohneSpeicherViel, EigenverbrauchBefundCode.Eigenverbrauchsanteil).Single();
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, befund.Stufe);
        Assert.Contains("10 bis 70 % (ohne Speicher)", befund.Text);
    }

    [TestMethod]
    public void InvoicesAndZukauf_AreCompared_AndAMissingInvoiceShows()
    {
        var alle = EigenverbrauchRechner.Berechnen(Haus());
        var ohneMai = EigenverbrauchRechner.Berechnen(Haus(rechnungen: [Rechnungen2026[0], Rechnungen2026[2]]));

        var befund = Befunde(alle, EigenverbrauchBefundCode.RechnungenUndZukauf).Single();
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, befund.Stufe);
        Assert.Contains("Unterschied −13,6 kWh (−0,48 %)", befund.Text);
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(ohneMai, EigenverbrauchBefundCode.RechnungenUndZukauf).Single().Stufe, "Without May the invoices are 193,6 kWh short: 6,88 %.");
    }

    [TestMethod]
    public void PriceOutsideWhatAnEnergyPriceCanBe_IsFlagged()
    {
        // The cost typed in cent instead of euro.
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(rechnungen: [Rechnung(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), AlterLieferant, 2_801.4m, 16_396m)]));

        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(berechnung, EigenverbrauchBefundCode.PreisUngewoehnlich).Single().Stufe);
    }

    [TestMethod]
    public void LastYear_IsCompared_AndABigChangeIsWorthALook()
    {
        var vorjahr = new EigenverbrauchVorjahr(2025, 2_900m, 6_700m, 3_400m, 0.091m, Uebernommen: true);

        var berechnung = EigenverbrauchRechner.Berechnen(Haus(vorjahr: vorjahr));

        var vergleiche = Befunde(berechnung, EigenverbrauchBefundCode.Vorjahr);
        Assert.AreEqual(3, vergleiche.Length);
        var erzeugung = vergleiche.Single(befund => befund.Bereich == EigenverbrauchBereich.Erzeugung);
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, erzeugung.Stufe);
        Assert.Contains("Erzeugung 2025: 6.700 kWh, jetzt 6.930 kWh (+3,4 %)", erzeugung.Text);
        var preis = vergleiche.Single(befund => befund.Bereich == EigenverbrauchBereich.Rechnungen);
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, preis.Stufe, "9,1 to 5,85 Cent is −35,7 %.");
        Assert.Contains("9,1 Cent", preis.Text);
    }

    [TestMethod]
    public void RunningYear_ShowsItsResult_ButLacksTheYearsEnd_UntilTheFirstOfJanuary()
    {
        var silvester = EigenverbrauchRechner.Berechnen(Haus(heute: new DateOnly(2026, 12, 31)));
        var neujahr = EigenverbrauchRechner.Berechnen(Haus(heute: new DateOnly(2027, 1, 1)));

        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.JahrLaeuftNoch }, silvester.Fehlt.ToArray());
        Assert.AreEqual(198.83m, silvester.Ergebnis!.BetragNetto, "The result as it stands is shown.");
        Assert.Contains("ab dem 1. Jänner 2027", Befunde(silvester, EigenverbrauchBefundCode.JahrLaeuftNoch).Single().Text);
        Assert.IsEmpty(neujahr.Fehlt);
    }

    [TestMethod]
    public void TaxableKeyUnknownInTheYear_GivesNoResult_InsteadOfZeroPercent()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig) with { UmsatzsteuerSatzProzent = null, Steuerschluessel = "USt20" });

        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.Steuerschluessel }, berechnung.Fehlt.ToArray());
        Assert.IsNull(berechnung.Ergebnis);
        Assert.Contains("„USt20“", Befunde(berechnung, EigenverbrauchBefundCode.SteuerschluesselUnbekannt).Single().Text);
    }

    [TestMethod]
    public void NothingSelfConsumed_GivesNoTransfer_AndSaysSo()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen:
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 6_930m),
        ]));

        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.KeinEigenverbrauch }, berechnung.Fehlt.ToArray());
        Assert.IsNull(berechnung.Ergebnis);
        Assert.Contains("nichts zu übernehmen", Befunde(berechnung, EigenverbrauchBefundCode.KeinEigenverbrauch).Single().Text);
    }

    [TestMethod]
    public void InvoiceAcrossTwoYears_SplitsToTheCent_AlsoAcrossTheTwentyNinthOfFebruary()
    {
        // 1 December 2023 to 29 February 2024: 91 days, 31 of them in 2023. 100,01 € and 1.000,001 kWh split exactly.
        var winter = Rechnung(new DateOnly(2023, 12, 1), new DateOnly(2024, 2, 29), AlterLieferant, 1_000.001m, 100.01m);
        var halb = Rechnung(new DateOnly(2025, 7, 2), new DateOnly(2026, 6, 30), AlterLieferant, 100.01m, 100.01m);

        var alt = EigenverbrauchRechner.Anteil(winter, 2023);
        var neu = EigenverbrauchRechner.Anteil(winter, 2024);
        var erste = EigenverbrauchRechner.Anteil(halb, 2025);
        var zweite = EigenverbrauchRechner.Anteil(halb, 2026);

        Assert.AreEqual((91, 31, 60), (alt.Tage, alt.TageImJahr, neu.TageImJahr));
        Assert.AreEqual(100.01m, alt.KostenAngesetzt + neu.KostenAngesetzt);
        Assert.AreEqual(1_000.001m, alt.KwhAngesetzt + neu.KwhAngesetzt);
        Assert.AreEqual((183, 181), (erste.TageImJahr, zweite.TageImJahr));
        Assert.AreEqual(100.01m, erste.KostenAngesetzt + zweite.KostenAngesetzt, "No cent lost or counted twice.");
        Assert.AreEqual(100.01m, erste.KwhAngesetzt + zweite.KwhAngesetzt);
    }

    [TestMethod]
    public void OverlappingInvoices_AndASourceForPartOfTheYear_AreWorthALook()
    {
        var doppelt = Rechnung(new DateOnly(2026, 4, 1), new DateOnly(2026, 5, 31), AlterLieferant, 300m, 17.70m);
        var teil = new EigenverbrauchQuelleSnapshot(Guid.CreateVersion7(), EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 27), true, null);
        var ablesung = teil with { Id = Guid.CreateVersion7(), Von = new DateOnly(2026, 1, 3), Bis = new DateOnly(2027, 1, 2) };

        var berechnung = EigenverbrauchRechner.Berechnen(Haus(
            quellen: [Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m), teil, Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m)],
            rechnungen: [.. Rechnungen2026, doppelt]));
        var ganzesJahr = EigenverbrauchRechner.Berechnen(Haus(quellen: [Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_815m), ablesung, Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m)]));

        // April overlaps the invoice before it, May the one after it.
        var ueberschneidungen = Befunde(berechnung, EigenverbrauchBefundCode.RechnungenUeberschneiden);
        Assert.HasCount(2, ueberschneidungen);
        Assert.IsTrue(ueberschneidungen.All(befund => befund.Stufe == EigenverbrauchBefundStufe.Pruefen));
        Assert.Contains("vom 01.04.2026 bis 30.04.2026", ueberschneidungen[0].Text);
        Assert.Contains("vom 01.05.2026 bis 31.05.2026", ueberschneidungen[1].Text);
        var abdeckung = Befunde(berechnung, EigenverbrauchBefundCode.QuelleDecktJahrNichtAb).Single();
        Assert.AreEqual(EigenverbrauchBereich.Erzeugung, abdeckung.Bereich);
        Assert.Contains("fehlen 34 Tage", abdeckung.Text);
        Assert.IsNotNull(berechnung.Ergebnis, "Findings never refuse.");
        Assert.IsEmpty(Befunde(ganzesJahr, EigenverbrauchBefundCode.QuelleDecktJahrNichtAb), "Read a few days off the turn of the year is fine.");
        Assert.AreEqual(EigenverbrauchRechner.Rundungsregel, berechnung.Rundungsregel, "The calculation carries its rounding rule.");
    }

    [TestMethod]
    public void Transfer_WithTheCalculation_KeepsItInTheSnapshot()
    {
        var mandant = Guid.CreateVersion7();
        var jahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), mandant, 2026, Guid.CreateVersion7(), EigenverbrauchJahrData.Standard);
        jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Netzbetreiber, 2_815m, null, null, null, null, null));
        jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m, null, null, null, null, null));
        jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m, null, null, null, null, null));
        foreach (var zeile in Rechnungen2026)
        {
            jahr.AddRechnungszeile(Guid.CreateVersion7(), new EigenverbrauchRechnungszeileData(zeile.Von, zeile.Bis, zeile.LieferantId, zeile.Kwh, zeile.EnergiekostenNetto, null, null, null));
        }

        var grundlagen = Haus(quellen: [.. jahr.Quellen.Select(quelle => quelle.ToSnapshot())], rechnungen: [.. jahr.Rechnungszeilen.Select(zeile => zeile.ToSnapshot(null))]);
        var berechnung = EigenverbrauchRechner.Berechnen(grundlagen);
        var leer = EigenverbrauchRechner.Berechnen(grundlagen with { Rechnungszeilen = [] });

        Assert.AreEqual(EigenverbrauchViolation.QuelleFehlt, Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.Uebernehmen(leer, Guid.CreateVersion7(), new Confirmation(Guid.CreateVersion7(), DateTimeOffset.UnixEpoch), "Wohnhaus", _ => null)).Violation);

        jahr.Uebernehmen(berechnung, Guid.CreateVersion7(), new Confirmation(Guid.CreateVersion7(), DateTimeOffset.UnixEpoch), "Wohnhaus", _ => null);

        Assert.AreEqual(berechnung.Ergebnis, jahr.Ergebnis);
        Assert.AreSame(berechnung, jahr.Snapshot!.Berechnung);
        Assert.AreEqual(0.059m, jahr.ErgebnisPreis);
    }

    /// <summary>The house valued the family's way: an own value per kWh, the average feed-in price of the year (invented).</summary>
    private static EigenverbrauchGrundlagen EigenerWert(decimal cent, IReadOnlyList<EigenverbrauchRechnungszeileSnapshot>? rechnungen = null, bool zuPruefen = false) =>
        Haus(rechnungen: rechnungen ?? []) with
        {
            Methode = Bewertungsmethode.EigenerWert,
            EigenerWert = new EigenverbrauchEigenerWert(cent, "Durchschnittlicher Einspeisepreis laut Portal", zuPruefen),
        };

    [TestMethod]
    public void Berechnen_WithAnOwnValue_NeedsNoInvoices_AndNamesTheValuation()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(EigenerWert(1.6m));

        Assert.AreEqual(new EigenverbrauchErgebnis(3_370m, 0.016m, 53.92m, 0m, 53.92m), berechnung.Ergebnis, "3.370 kWh × 1,6 Cent.");
        Assert.IsEmpty(berechnung.Fehlt, "No invoice is asked for.");
        Assert.IsEmpty(Befunde(berechnung, EigenverbrauchBefundCode.RechnungenFehlen));
        Assert.IsEmpty(Befunde(berechnung, EigenverbrauchBefundCode.Bewertungsvergleich), "Nothing to compare without invoices.");
        Assert.IsNull(berechnung.BetragMitZukaufspreis);
        Assert.AreEqual((Bewertungsmethode.EigenerWert, 1.6m), (berechnung.Methode, berechnung.EigenerWert!.Cent));
        Assert.AreEqual("Eigener Wert je kWh: 1,6 Cent (Durchschnittlicher Einspeisepreis laut Portal) – gewählte Bewertung, mit dem Steuerberater klären.", berechnung.Bewertung);
    }

    [TestMethod]
    public void Berechnen_WithAnOwnValue_ShowsTheInvoicesOnlyForComparison()
    {
        var berechnung = EigenverbrauchRechner.Berechnen(EigenerWert(2.9m, Rechnungen2026) with
        {
            Quellen =
            [
                Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 4_000m),
                Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m),
                Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m),
            ],
        });

        Assert.AreEqual(97.73m, berechnung.Ergebnis!.BetragNetto, "3.370 kWh × 2,9 Cent = 97,73 €.");
        Assert.AreEqual(198.83m, berechnung.BetragMitZukaufspreis, "The purchase price of the invoices would give about twice as much.");
        Assert.Contains("wären es 198,83 € netto", Befunde(berechnung, EigenverbrauchBefundCode.Bewertungsvergleich).Single().Text);
        Assert.AreEqual(EigenverbrauchBefundStufe.Information, Befunde(berechnung, EigenverbrauchBefundCode.Bewertungsvergleich).Single().Stufe, "Calmly, for information.");
        Assert.IsEmpty(Befunde(berechnung, EigenverbrauchBefundCode.RechnungenUndZukauf), "Invoices against the Zukauf matter only when they give the price.");
        Assert.AreEqual(0.059m, berechnung.Preis.Gerundet, "The invoices keep showing the price they would give.");
    }

    [TestMethod]
    public void Berechnen_WithAnOwnValue_TakesTheValueAsEntered_AndRoundsOnlyTheAmountOnceToTheCent()
    {
        // 8.945 kWh at the house. 5,9 Cent: 527,755 € – kaufmännisch 527,76 €; in binary floating point 527,75 €.
        // Produced 12.405 kWh, fed in 3.460 kWh.
        IReadOnlyList<EigenverbrauchQuelleSnapshot> quellen =
        [
            Quelle(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 3_900m),
            Quelle(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 12_405m),
            Quelle(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_460m),
        ];
        var glatt = EigenverbrauchRechner.Berechnen(EigenerWert(5.9m) with { Quellen = quellen });

        // A feed-in tariff with two decimals in Cent, and one with three: never cut to a tenth of a cent.
        var zwei = EigenverbrauchRechner.Berechnen(EigenerWert(5.85m) with { Quellen = quellen });
        var drei = EigenverbrauchRechner.Berechnen(EigenerWert(5.853m) with { Quellen = quellen });

        Assert.AreEqual(new EigenverbrauchErgebnis(8_945m, 0.059m, 527.76m, 0m, 527.76m), glatt.Ergebnis);
        Assert.AreNotEqual(527.76, Math.Round(8_945d * 0.059d, 2), "The trap the decimal arithmetic avoids.");
        Assert.AreEqual(new EigenverbrauchErgebnis(8_945m, 0.0585m, 523.28m, 0m, 523.28m), zwei.Ergebnis, "8.945 × 0,0585 = 523,2825 → 523,28 €.");
        Assert.AreEqual(new EigenverbrauchErgebnis(8_945m, 0.05853m, 523.55m, 0m, 523.55m), drei.Ergebnis, "8.945 × 0,05853 = 523,54785 → 523,55 €.");
        foreach (var berechnung in new[] { glatt, zwei, drei })
        {
            Assert.IsEmpty(Befunde(berechnung, EigenverbrauchBefundCode.ExakterPreis), "Nothing is rounded, so there is no unrounded amount to show.");
            Assert.AreEqual(EigenverbrauchRechner.RundungsregelEigenerWert, berechnung.Rundungsregel);
        }
    }

    [TestMethod]
    public void Berechnen_WhileTheYearRuns_SourcesUpToNow_GiveOneCalmLine_AfterTheYearTheFindingsPerQuantity()
    {
        // Every source read on 27 November: 34 days of the year are missing.
        IReadOnlyList<EigenverbrauchQuelleSnapshot> quellen =
        [
            .. new[] { (EigenverbrauchMenge.Zukauf, 2_600m), (EigenverbrauchMenge.Erzeugung, 6_500m), (EigenverbrauchMenge.Verkauf, 3_300m) }
                .Select(entry => new EigenverbrauchQuelleSnapshot(Guid.CreateVersion7(), entry.Item1, EigenverbrauchQuellenArt.Wechselrichterportal, entry.Item2, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 27), true, null)),
        ];

        var laufend = EigenverbrauchRechner.Berechnen(Haus(quellen: quellen, heute: new DateOnly(2026, 12, 1)));
        var danach = EigenverbrauchRechner.Berechnen(Haus(quellen: quellen));

        var ruhig = Befunde(laufend, EigenverbrauchBefundCode.QuelleDecktJahrNichtAb).Single();
        Assert.AreEqual((EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis), (ruhig.Stufe, ruhig.Bereich));
        Assert.AreEqual("Zukauf, Erzeugung und Verkauf (Einspeisung): Stand bis 27.11.2026. Nach dem Jahresende bitte die Mengen des ganzen Jahres eintragen.", ruhig.Text);
        var befunde = Befunde(danach, EigenverbrauchBefundCode.QuelleDecktJahrNichtAb);
        Assert.HasCount(3, befunde, "After the year, each quantity says it again.");
        Assert.IsTrue(befunde.All(befund => befund.Stufe == EigenverbrauchBefundStufe.Pruefen && befund.Text.Contains("fehlen 34 Tage", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Berechnen_WithoutTheOwnValue_SaysItIsMissing_AndACarriedOverOneAsksToBeChecked()
    {
        var ohne = EigenverbrauchRechner.Berechnen(Haus(rechnungen: []) with { Methode = Bewertungsmethode.EigenerWert });
        var vorgeschlagen = EigenverbrauchRechner.Berechnen(EigenerWert(2.9m, zuPruefen: true));

        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.EigenerWert }, ohne.Fehlt.ToArray(), "Not the invoices.");
        Assert.IsNull(ohne.Ergebnis);
        Assert.Contains("noch keiner eingetragen", Befunde(ohne, EigenverbrauchBefundCode.EigenerWertFehlt).Single().Text);
        CollectionAssert.AreEqual(new[] { EigenverbrauchFehlt.EigenerWertPruefen }, vorgeschlagen.Fehlt.ToArray());
        Assert.AreEqual(97.73m, vorgeschlagen.Ergebnis!.BetragNetto, "The result is shown; only the transfer waits.");
        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(vorgeschlagen, EigenverbrauchBefundCode.EigenerWertPruefen).Single().Stufe);
    }

    [TestMethod]
    public void Berechnen_WithAnOwnValueOutsideTwoToFiftyCent_AsksToCheckIt()
    {
        var zuNiedrig = EigenverbrauchRechner.Berechnen(EigenerWert(1.6m));
        var euroStattCent = EigenverbrauchRechner.Berechnen(EigenerWert(59m));
        var ueblich = EigenverbrauchRechner.Berechnen(EigenerWert(2.9m));

        Assert.AreEqual(EigenverbrauchBefundStufe.Pruefen, Befunde(zuNiedrig, EigenverbrauchBefundCode.PreisUngewoehnlich).Single().Stufe);
        Assert.Contains("in Cent", Befunde(euroStattCent, EigenverbrauchBefundCode.PreisUngewoehnlich).Single().Text);
        Assert.IsEmpty(Befunde(ueblich, EigenverbrauchBefundCode.PreisUngewoehnlich));
    }

    [TestMethod]
    public void Transfer_WithAnOwnValue_KeepsTheValuationInTheSnapshot()
    {
        var jahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 2026, Guid.CreateVersion7(), EigenverbrauchJahrData.Standard with { EigenerWertCent = 2.9m, EigenerWertQuelle = "Portal" });
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Netzbetreiber, 2_815m, null, null, null, null, null));
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_930m, null, null, null, null, null));
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_560m, null, null, null, null, null));
        var berechnung = EigenverbrauchRechner.Berechnen(Haus(quellen: [.. jahr.Quellen.Select(quelle => quelle.ToSnapshot())], rechnungen: []) with
        {
            Methode = jahr.Methode,
            EigenerWert = jahr.EigenerWert,
        });

        jahr.Uebernehmen(berechnung, Guid.CreateVersion7(), new Confirmation(Guid.CreateVersion7(), DateTimeOffset.UnixEpoch), "Wohnhaus", _ => null);

        Assert.AreEqual((Bewertungsmethode.EigenerWert, new EigenverbrauchEigenerWert(2.9m, "Portal")), (jahr.Snapshot!.Methode, jahr.Snapshot.EigenerWert));
        Assert.AreEqual((0.029m, 97.73m), (jahr.ErgebnisPreis, jahr.ErgebnisNetto));
        Assert.Contains("gewählte Bewertung, mit dem Steuerberater klären", jahr.Snapshot.Berechnung!.Bewertung!);
    }
}
