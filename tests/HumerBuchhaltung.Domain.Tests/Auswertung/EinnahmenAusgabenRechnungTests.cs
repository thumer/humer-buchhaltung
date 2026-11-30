using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Auswertung.Musterjahr;

namespace HumerBuchhaltung.Domain.Tests.Auswertung;

/// <summary>The Einnahmen-Ausgaben-Rechnung of the fictitious <see cref="Musterjahr"/>, line by line to the cent.</summary>
[TestClass]
public sealed class EinnahmenAusgabenRechnungTests
{
    private static EinnahmenAusgabenRechnung Rechnung2026 => EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), Grundlagen);

    private static decimal[] Betraege(EinnahmenAusgabenZeile zeile) => [.. zeile.Posten.Select(posten => posten.Betrag)];

    private static Guid?[] Buchungen(IEnumerable<EinnahmenAusgabenPosten> posten) => [.. posten.Select(entry => entry.BuchungId)];

    [TestMethod]
    public void Musterjahr_EveryLine_IsTheHandWorkedFigure()
    {
        var rechnung = Rechnung2026;

        CollectionAssert.AreEqual(
            new[] { "Erloese", "Eigenverbrauch", "UebrigeErtraege", "Material", "Instandhaltung", "ReiseUndFahrtspesen", "VersicherungenGebuehrenZinsen", "GeringwertigeWirtschaftsgueter", "Abschreibung", "UebrigeAufwendungen" },
            rechnung.Zeilen.Select(zeile => zeile.Zeile.Code).ToArray(),
            "Every line of the year in the order of the rule set, also those without items.");
        Assert.AreEqual(4_836.49m, rechnung.Zeile("Erloese").Summe);
        Assert.AreEqual(0m, rechnung.Zeile("Eigenverbrauch").Summe);
        Assert.AreEqual(150.00m, rechnung.Zeile("UebrigeErtraege").Summe);
        Assert.AreEqual(1_474.90m, rechnung.Zeile("Material").Summe);
        Assert.AreEqual(38.50m, rechnung.Zeile("Instandhaltung").Summe);
        Assert.AreEqual(0m, rechnung.Zeile("ReiseUndFahrtspesen").Summe);
        Assert.AreEqual(560.60m, rechnung.Zeile("VersicherungenGebuehrenZinsen").Summe);
        Assert.AreEqual(4_004.00m, rechnung.Zeile("Abschreibung").Summe);
        Assert.AreEqual(461.80m, rechnung.Zeile("UebrigeAufwendungen").Summe);

        Assert.AreEqual(4_986.49m, rechnung.SummeEinnahmen);
        Assert.AreEqual(2_535.80m, rechnung.SummeAusgaben, "Without the depreciation.");
        Assert.AreEqual(4_004.00m, rechnung.SummeAbschreibung);
        Assert.AreEqual(-1_553.31m, rechnung.Ergebnis, "A loss.");
    }

    [TestMethod]
    public void Musterjahr_EverySum_IsTheSumOfTheItemsBehindIt()
    {
        var rechnung = Rechnung2026;

        foreach (var zeile in rechnung.Zeilen)
        {
            Assert.AreEqual(zeile.Summe, zeile.Posten.Sum(posten => posten.Betrag), zeile.Zeile.Code);
        }

        CollectionAssert.AreEqual(new[] { 2_184.37m, 1_912.64m, 98.15m, 641.33m }, Betraege(rechnung.Zeile("Erloese")));
        CollectionAssert.AreEqual(new[] { 346.50m, -308.00m }, Betraege(rechnung.Zeile("Instandhaltung")));
        CollectionAssert.AreEqual(new[] { 41.20m, 312.87m, 107.73m }, Betraege(rechnung.Zeile("UebrigeAufwendungen")));
        CollectionAssert.AreEqual(new[] { 3_240.00m, 619.50m, 144.50m }, Betraege(rechnung.Zeile("Abschreibung")));
    }

    [TestMethod]
    public void Zufluss_ThePaymentDecides_AndAnAssignedBuchungCountsInTheYearItWasAssignedTo()
    {
        var rechnung = Rechnung2026;
        var erloese = rechnung.Zeile("Erloese").Posten;
        var aufwendungen = rechnung.Zeile("UebrigeAufwendungen").Posten;

        var dezember = erloese.Single(posten => posten.BuchungId == GutschriftWieseDez2026);
        Assert.AreEqual(D(2027, 1, 5), dezember.Zahlungsdatum, "Paid in 2027, assigned to and counted in 2026.");
        CollectionAssert.AreEqual(new[] { PostenHinweis.FuenfzehnTageRegel }, dezember.Hinweise.ToArray());
        Assert.IsFalse(erloese.Any(posten => posten.BuchungId == GutschriftWieseDez2025), "December 2025, paid on 5 January, assigned to 2025.");

        Assert.IsTrue(aufwendungen.Any(posten => posten.BuchungId == NetzDez2025 && posten.Hinweise.Count == 0), "Not recurring: paid 2026, counts 2026.");
        Assert.IsFalse(rechnung.Zeilen.SelectMany(zeile => zeile.Posten).Any(posten => posten.BuchungId == NetzDez2026), "Not recurring: paid 2027, counts 2027.");
    }

    [TestMethod]
    public void Jahreswechsel_WithoutAssignment_TheYearOfPaymentCounts_AndTheBuchungIsListed()
    {
        // Arrange: the same books, but nobody assigned the two December credits.
        var grundlagen = Grundlagen with { Positionen = [.. Positionen.Select(position => position with { EaJahr = null })] };

        // Act
        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        // Assert: December 2025 paid on 5 January 2026 now counts in 2026, December 2026 paid in 2027 not yet.
        CollectionAssert.AreEqual(new[] { 2_184.37m, 1_912.64m, 87.40m, 641.33m }, Betraege(rechnung.Zeile("Erloese")));
        Assert.IsTrue(rechnung.Zeilen.SelectMany(zeile => zeile.Posten).All(posten => posten.Hinweise.All(hinweis => hinweis != PostenHinweis.FuenfzehnTageRegel)));
        CollectionAssert.AreEqual(
            new[]
            {
                new JahreswechselPosten(GutschriftWieseDez2025, KategorieKind.Einnahme, D(2026, 1, 5), D(2025, 12, 31), 2025, false, 87.40m),
                new JahreswechselPosten(GutschriftWieseDez2026, KategorieKind.Einnahme, D(2027, 1, 5), D(2026, 12, 31), 2026, false, 98.15m),
            },
            rechnung.Jahreswechsel.ToArray(),
            "Only the recurring credits; the grid invoices of December are not marked recurring.");
    }

    [TestMethod]
    public void Jahreswechsel_AnAssignedBuchung_IsListedAsAssignedInBothYears()
    {
        var rechnung2026 = Rechnung2026;
        var rechnung2025 = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2025), Grundlagen with { Abschreibungen = [] });

        Assert.IsTrue(rechnung2026.Jahreswechsel.All(posten => posten.Zugeordnet));
        CollectionAssert.AreEqual(new Guid[] { GutschriftWieseDez2025, GutschriftWieseDez2026 }, rechnung2026.Jahreswechsel.Select(posten => posten.BuchungId).ToArray());
        CollectionAssert.AreEqual(new Guid[] { GutschriftWieseDez2025 }, rechnung2025.Jahreswechsel.Select(posten => posten.BuchungId).ToArray());
    }

    [TestMethod]
    public void Jahreswechsel_ARecurringPaymentOutsideTheWindow_IsNoCandidate_AndItsAssignmentDoesNotCount()
    {
        // Paid on 16 January for December: one day too late. An assignment stored anyway does not count.
        var spaet = Einnahme(Id("b50"), Musterjahr.Einspeisung, 50.00m, beleg: D(2026, 1, 10), leistung: D(2025, 12, 31), zahlung: D(2026, 1, 16), eaJahr: 2025);
        var grundlagen = Grundlagen with { Positionen = [.. Positionen, spaet] };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        Assert.IsTrue(rechnung.Zeile("Erloese").Posten.Any(posten => posten.BuchungId == Id("b50") && posten.Hinweise.Count == 0));
        Assert.IsFalse(rechnung.Jahreswechsel.Any(posten => posten.BuchungId == Id("b50")));
    }

    [TestMethod]
    public void Grundfreibetrag_ForALoss_IsNothing_AndTheResultStays()
    {
        var rechnung = Rechnung2026;

        Assert.AreEqual(new GrundfreibetragAbzug(new GrundfreibetragRegel(15m, 33_000m), 0m, 0m), rechnung.Grundfreibetrag);
        Assert.AreEqual(-1_553.31m, rechnung.ErgebnisNachGrundfreibetrag);
    }

    [TestMethod]
    public void Grundfreibetrag_OfAProfit_IsDeductedForTheWholeBusiness_AndDividedByTheShares()
    {
        // Arrange: the worked year with one more credit of 12.000,01 € – a profit of 10.446,70 €.
        var gross = Einnahme(Id("b51"), Musterjahr.Einspeisung, 12_000.01m, beleg: D(2026, 8, 3), leistung: D(2026, 7, 31), zahlung: D(2026, 8, 10), anlage: Tracker);
        var grundlagen = Grundlagen with { Positionen = [.. Positionen, gross] };

        // Act
        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        // Assert: 15 % of 10.446,70 = 1.567,005 → 1.567,01; after it 8.879,69; 783,51 and 783,50 for the two halves.
        Assert.AreEqual(10_446.70m, rechnung.Ergebnis);
        Assert.AreEqual(new GrundfreibetragAbzug(new GrundfreibetragRegel(15m, 33_000m), 10_446.70m, 1_567.01m), rechnung.Grundfreibetrag);
        Assert.AreEqual(8_879.69m, rechnung.ErgebnisNachGrundfreibetrag);
        CollectionAssert.AreEqual(new[] { 783.51m, 783.50m }, rechnung.Verteilung.Anteile.Select(anteil => anteil.Grundfreibetrag).ToArray());
        Assert.AreEqual(rechnung.ErgebnisNachGrundfreibetrag, rechnung.Verteilung.Anteile.Sum(anteil => anteil.NachGrundfreibetrag));
    }

    [TestMethod]
    public void Grundfreibetrag_AboveTheCap_IsFifteenPercentOf33000()
    {
        var gross = Einnahme(Id("b52"), Musterjahr.Einspeisung, 61_553.31m, beleg: D(2026, 8, 3), leistung: D(2026, 7, 31), zahlung: D(2026, 8, 10), anlage: Tracker);
        var grundlagen = Grundlagen with { Positionen = [.. Positionen, gross] };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        Assert.AreEqual(60_000.00m, rechnung.Ergebnis);
        Assert.AreEqual((33_000.00m, 4_950.00m), (rechnung.Grundfreibetrag.Bemessungsgrundlage, rechnung.Grundfreibetrag.Betrag));
        Assert.AreEqual(55_050.00m, rechnung.ErgebnisNachGrundfreibetrag);
    }

    [TestMethod]
    public void GeringwertigesWirtschaftsgut_CountsAsAnExpenseInItsLine_AndAboveTheLimitCarriesAHint()
    {
        var gwg = Kategorie("c22", KategorieKind.Ausgabe, wiederkehrend: false, (2026, GeringwertigeWirtschaftsgueter.Zeile));
        var grundlagen = Grundlagen with
        {
            Kategorien = [.. Kategorien, gwg],
            Positionen =
            [
                Ausgabe(Id("b42"), gwg, 1_000.00m, beleg: D(2026, 4, 1), leistung: null, zahlung: D(2026, 4, 1)),
                Ausgabe(Id("b43"), gwg, 1_000.01m, beleg: D(2026, 4, 2), leistung: null, zahlung: D(2026, 4, 2)),
            ],
        };

        var zeile = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen).Zeile(GeringwertigeWirtschaftsgueter.Zeile);

        Assert.AreEqual(2_000.01m, zeile.Summe);
        Assert.IsEmpty(zeile.Posten[0].Hinweise, "Exactly the limit is still geringwertig.");
        CollectionAssert.AreEqual(new[] { PostenHinweis.UeberGwgGrenze }, zeile.Posten[1].Hinweise.ToArray());
    }

    [TestMethod]
    public void NichtBezahlt_ListsWhatIsDatedInTheYearButPaidLaterOrNotAtAll()
    {
        var rechnung = Rechnung2026;

        CollectionAssert.AreEqual(new Guid?[] { NetzDez2026, DachInspektion }, Buchungen(rechnung.NichtBezahlt));
        Assert.AreEqual(D(2027, 1, 5), rechnung.NichtBezahlt[0].Zahlungsdatum);
        Assert.IsNull(rechnung.NichtBezahlt[1].Zahlungsdatum);
        Assert.AreEqual(180.00m, rechnung.NichtBezahlt[1].Betrag);
    }

    [TestMethod]
    public void Privatanteil_OnlyTheBusinessShareCounts_RoundedToTheCent()
    {
        var handy = Rechnung2026.Zeile("UebrigeAufwendungen").Posten.Single(posten => posten.BuchungId == Handy);

        Assert.AreEqual(179.55m, handy.Netto);
        Assert.AreEqual(40m, handy.PrivatanteilProzent);
        Assert.AreEqual(107.73m, handy.Betrag);
    }

    [TestMethod]
    public void Storno_CountsNegativeInTheYearOfItsOwnPayment_AndTheOriginalInItsYear()
    {
        var storno = Rechnung2026.Zeile("Instandhaltung").Posten.Single(posten => posten.BuchungId == FehlersucheStorno);
        var rechnung2025 = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2025), Grundlagen with { Abschreibungen = [] });

        Assert.IsTrue(storno.Storno);
        Assert.AreEqual(-308.00m, storno.Betrag);
        CollectionAssert.AreEqual(new[] { 308.00m }, Betraege(rechnung2025.Zeile("Instandhaltung")));
        CollectionAssert.AreEqual(new[] { 87.40m }, Betraege(rechnung2025.Zeile("Erloese")), "December 2025, paid on 5 January 2026, recurring: counts 2025.");
        Assert.IsTrue(rechnung2025.NichtBezahlt.Any(posten => posten.BuchungId == NetzDez2025), "Dated 2025, paid only in 2026.");
    }

    [TestMethod]
    public void Vorschlag_NeverCounts_ButIsNamed()
    {
        var rechnung = Rechnung2026;

        Assert.IsFalse(rechnung.Zeilen.SelectMany(zeile => zeile.Posten).Any(posten => posten.BuchungId == Vorschlag));
        CollectionAssert.AreEqual(new Guid?[] { Vorschlag }, Buchungen(rechnung.Vorschlaege));
    }

    [TestMethod]
    public void PositionWithoutALine_CountsNowhere_AndMakesTheStatementIncomplete()
    {
        var rechnung = Rechnung2026;

        Assert.IsFalse(rechnung.Vollstaendig);
        var buecher = rechnung.NichtZugeordnet.Single();
        Assert.AreEqual(Buecher, buecher.Posten.BuchungId);
        Assert.AreEqual(NichtZugeordnetGrund.KeineZeile, buecher.Grund);
        Assert.AreEqual(45.00m, buecher.Posten.Betrag);
    }

    [TestMethod]
    public void AssetPurchase_IsNoExpense_ButNamedWithItsWirtschaftsgut()
    {
        var rechnung = Rechnung2026;

        var kauf = rechnung.Anlagenzugaenge.Single();
        Assert.AreEqual(WechselrichterKauf, kauf.BuchungId);
        Assert.AreEqual(Wechselrichter, kauf.WirtschaftsgutId);
        Assert.AreEqual(2_890.00m, kauf.Betrag);
        Assert.IsEmpty(kauf.Hinweise, "The cost of the Wirtschaftsgut is exactly the net amount booked.");
        Assert.IsFalse(rechnung.Zeilen.SelectMany(zeile => zeile.Posten).Any(posten => posten.BuchungId == WechselrichterKauf));
        Assert.IsFalse(rechnung.NichtZugeordnet.Any(posten => posten.Posten.BuchungId == WechselrichterKauf));
    }

    [TestMethod]
    public void AssetPurchase_BookedToAnExpenseLine_CountsAsBooked_WithAHint()
    {
        var grundlagen = Grundlagen with
        {
            Positionen = [.. Positionen.Select(position => position.BuchungId == WechselrichterKauf ? position with { KategorieId = Instandhaltung.Id } : position)],
        };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        var kauf = rechnung.Zeile("Instandhaltung").Posten.Single(posten => posten.BuchungId == WechselrichterKauf);
        Assert.AreEqual(2_890.00m, kauf.Betrag);
        CollectionAssert.AreEqual(new[] { PostenHinweis.AnschaffungAlsAusgabe }, kauf.Hinweise.ToArray());
        Assert.IsEmpty(rechnung.Anlagenzugaenge);
        Assert.AreEqual(-1_553.31m - 2_890.00m, rechnung.Ergebnis, "Counted as booked: no guess.");
    }

    [TestMethod]
    public void ExpenseAboveTheGwgLimit_InMaterial_CarriesAHint()
    {
        var material = Rechnung2026.Zeile("Material").Posten;

        CollectionAssert.AreEqual(new[] { PostenHinweis.UeberGwgGrenze }, material.Single(posten => posten.BuchungId == SpeicherErweiterung).Hinweise.ToArray());
        Assert.IsEmpty(material.Single(posten => posten.BuchungId == Kabelbinder).Hinweise);
    }

    [TestMethod]
    public void NachAnlage_SplitsTheLinesAndTheResultBySite()
    {
        var rechnung = Rechnung2026;

        CollectionAssert.AreEqual(
            new[] { new AnlageBetrag(Tracker, 4_195.16m), new AnlageBetrag(Dach, 641.33m) },
            rechnung.Zeile("Erloese").NachAnlage.ToArray());
        CollectionAssert.AreEqual(
            new[] { new AnlagenErgebnis(Tracker, 4_345.16m, 392.57m, 3_384.50m), new AnlagenErgebnis(Dach, 641.33m, 0m, 619.50m), new AnlagenErgebnis(null, 0m, 2_143.23m, 0m) },
            rechnung.NachAnlage.ToArray());
        Assert.AreEqual(568.09m, rechnung.NachAnlage[0].Ergebnis);
        Assert.AreEqual(rechnung.Ergebnis, rechnung.NachAnlage.Sum(anlage => anlage.Ergebnis));
        Assert.IsEmpty(rechnung.Zeile("VersicherungenGebuehrenZinsen").NachAnlage, "No item of the line names a plant.");
    }

    [TestMethod]
    public void Verteilung_HalfAndHalfOfALoss_TheOddCentGoesToTheFirstNamed()
    {
        var verteilung = Rechnung2026.Verteilung;

        CollectionAssert.AreEqual(new[] { new Gewinnanteil(Anna, -776.66m, 0m), new Gewinnanteil(Bernd, -776.65m, 0m) }, verteilung.Anteile.ToArray());
        Assert.AreEqual(Rechnung2026.Ergebnis, verteilung.Anteile.Sum(anteil => anteil.Betrag));
        Assert.IsFalse(verteilung.Unterjaehrig);
        Assert.AreEqual(365, verteilung.TageVerteilt);
    }

    [TestMethod]
    public void Depreciation_LeavingWithProceedsButNoBuchung_AddsTheRemainingBookValueWithAHint()
    {
        var grundlagen = Grundlagen with
        {
            Abschreibungen = [.. Abschreibungen, new(Id("d4"), Dach, 50.00m, true, 450.00m, 600.00m, null), new(Id("d5"), null, 0m, true, 0m, null, null)],
        };

        var afa = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen).Zeile("Abschreibung");

        CollectionAssert.AreEqual(new[] { 3_240.00m, 619.50m, 144.50m, 50.00m, 450.00m, 0m }, Betraege(afa));
        Assert.AreEqual(PostenQuelle.Restbuchwert, afa.Posten[4].Quelle);
        CollectionAssert.AreEqual(new[] { PostenHinweis.ErloesNichtGebucht }, afa.Posten[4].Hinweise.ToArray());
        Assert.IsEmpty(afa.Posten[5].Hinweise, "Scrapped without proceeds.");
        Assert.AreEqual(4_504.00m, afa.Summe);
    }

    [TestMethod]
    public void AssetPurchase_WithAnotherCostThanBooked_CarriesAHint()
    {
        var grundlagen = Grundlagen with { Anschaffungen = [new(Wechselrichter, WechselrichterKauf, 2_900.00m)] };

        var kauf = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen).Anlagenzugaenge.Single();

        CollectionAssert.AreEqual(new[] { PostenHinweis.AnschaffungskostenWeichenAb }, kauf.Hinweise.ToArray());
    }

    [TestMethod]
    public void StornoOfAnAssetPurchase_IsAnAssetPurchaseToo()
    {
        var storno = Ausgabe(Id("b30"), Anlagenzugang, -2_890.00m, beleg: D(2026, 9, 1), leistung: D(2026, 9, 1), zahlung: D(2026, 9, 3), anlage: Tracker, stornoVon: WechselrichterKauf);
        var grundlagen = Grundlagen with { Positionen = [.. Positionen, storno] };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        CollectionAssert.AreEqual(new[] { 2_890.00m, -2_890.00m }, rechnung.Anlagenzugaenge.Select(posten => posten.Betrag).ToArray());
        Assert.HasCount(1, rechnung.NichtZugeordnet);
    }

    [TestMethod]
    public void UnpaidBuchung_CancelledBeforePayment_IsNotOpen()
    {
        var storno = Ausgabe(Id("b31"), Instandhaltung, -180.00m, beleg: D(2026, 12, 20), leistung: D(2026, 12, 20), zahlung: null, anlage: Dach, stornoVon: DachInspektion);
        var grundlagen = Grundlagen with { Positionen = [.. Positionen, storno] };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        CollectionAssert.AreEqual(new Guid?[] { NetzDez2026 }, Buchungen(rechnung.NichtBezahlt));
    }

    [TestMethod]
    public void Kategorie_WithALineOfTheOtherSide_IsNotAssigned_WithTheReason_AndTheStatementStaysIncomplete()
    {
        var falscheSeite = Kategorie("c21", KategorieKind.Ausgabe, wiederkehrend: false, (2026, "Erloese"));
        var grundlagen = Grundlagen with
        {
            Kategorien = [.. Kategorien, falscheSeite],
            Positionen = [Ausgabe(Id("b41"), falscheSeite, 20.00m, beleg: D(2026, 4, 1), leistung: null, zahlung: D(2026, 4, 1))],
        };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        CollectionAssert.AreEqual(new[] { NichtZugeordnetGrund.ZeilePasstNichtZurArt }, rechnung.NichtZugeordnet.Select(posten => posten.Grund).ToArray());
        Assert.IsFalse(rechnung.Vollstaendig);
        Assert.AreEqual(0m, rechnung.SummeEinnahmen);
    }

    [TestMethod]
    public void Kategorie_NotEntered_IsListedApart_AndTheStatementIsComplete()
    {
        var nichtAnsetzbar = new EinnahmenAusgabenKategorie(Id("c20"), KategorieKind.Ausgabe, [], false, NichtAnsetzbar: true);
        var grundlagen = Grundlagen with
        {
            Kategorien = [.. Kategorien, nichtAnsetzbar],
            Positionen = [Ausgabe(Id("b40"), nichtAnsetzbar, 10.00m, beleg: D(2026, 4, 1), leistung: null, zahlung: D(2026, 4, 1))],
        };
        var ohne = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), Grundlagen with { Positionen = [] });

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), grundlagen);

        Assert.IsTrue(rechnung.Vollstaendig, "Deliberately not entered is settled, not missing.");
        Assert.IsEmpty(rechnung.NichtZugeordnet);
        Assert.AreEqual((Id("b40"), 10.00m), (rechnung.NichtAngesetzt.Single().BuchungId!.Value, rechnung.NichtAngesetzt.Single().Betrag));
        Assert.AreEqual(ohne.Ergebnis, rechnung.Ergebnis, "It counts nowhere.");
    }

    [TestMethod]
    public void Input_PrivatanteilOnAnEinnahme_OrAnUnknownKategorie_IsRefused()
    {
        var mitPrivatanteil = Grundlagen with { Positionen = [Positionen[0] with { PrivatanteilProzent = 10m }] };
        var ohneKategorie = Grundlagen with { Kategorien = [] };

        Assert.ThrowsExactly<ArgumentException>(() => EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), mitPrivatanteil));
        Assert.ThrowsExactly<ArgumentException>(() => EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), ohneKategorie));
    }

    [TestMethod]
    public void EmptyYear_GivesEveryLineWithZero_AndNoShareWithoutBeteiligte()
    {
        var rechnung = EinnahmenAusgabenRechnung.Berechnen(Regelwerke.ForJahr(2026), new EinnahmenAusgabenGrundlagen([], [], [], [], []));

        Assert.HasCount(10, rechnung.Zeilen);
        Assert.IsTrue(rechnung.Zeilen.All(zeile => zeile.Summe == 0m && zeile.Posten.Count == 0));
        Assert.AreEqual(0m, rechnung.Ergebnis);
        Assert.IsTrue(rechnung.Vollstaendig);
        Assert.IsEmpty(rechnung.NachAnlage);
        Assert.IsEmpty(rechnung.Verteilung.Abschnitte);
        Assert.IsEmpty(rechnung.Verteilung.Anteile);
    }
}
