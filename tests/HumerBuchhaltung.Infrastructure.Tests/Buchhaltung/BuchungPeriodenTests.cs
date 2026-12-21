using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Tests.Buchhaltung;

[TestClass]
public sealed class BuchungPeriodenTests
{
    private static readonly Guid Mandant = Guid.Parse("0193a5f0-0000-7000-8000-0000000000aa");
    private static readonly Confirmation ByTester = new(Guid.Parse("0193a5f0-0000-7000-8000-00000000c0de"), new DateTimeOffset(2026, 11, 10, 17, 0, 0, TimeSpan.Zero));

    private static Steuerprofil Profil(DateOnly ab, UvaZeitraum zeitraum, Versteuerungsart art) =>
        Steuerprofil.Create(Guid.NewGuid(), Mandant, new SteuerprofilData(ab, Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Regelbesteuerung, false, zeitraum, null, art));

    private static UvaMeldung Meldung(MeldezeitraumArt art, int periode, DateOnly am) =>
        UvaMeldung.Create(Guid.NewGuid(), Mandant, 2026, art, periode, am, [new("000", 0m), new("095", 0m)], 0m, "Regelwerk 2026", ByTester);

    [TestMethod]
    public void Versteuerungsart_IsTheOneValidOnTheLeistungsdatum_NotOnThePayment()
    {
        var perioden = new BuchungPerioden(
            [Profil(new DateOnly(2012, 4, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung), Profil(new DateOnly(2026, 7, 1), UvaZeitraum.Quartal, Versteuerungsart.Sollbesteuerung)],
            []);

        // Rendered in June under Istbesteuerung, paid in August: the payment still decides.
        var alt = perioden.Stichtag(BuchungArt.Einnahme, new DateOnly(2026, 7, 3), new DateOnly(2026, 6, 30), new DateOnly(2026, 8, 12));

        // Rendered in July under Sollbesteuerung, paid in October: the service decides.
        var neu = perioden.Stichtag(BuchungArt.Einnahme, new DateOnly(2026, 7, 31), new DateOnly(2026, 7, 31), new DateOnly(2026, 10, 12));

        Assert.AreEqual(new DateOnly(2026, 8, 12), alt.Tag);
        Assert.AreEqual(new DateOnly(2026, 7, 31), neu.Tag);
        Assert.AreEqual(Versteuerungsart.Istbesteuerung, perioden.VersteuerungsartFor(new DateOnly(2026, 7, 3), new DateOnly(2026, 6, 30)));
        Assert.AreEqual(Versteuerungsart.Sollbesteuerung, perioden.VersteuerungsartFor(new DateOnly(2026, 7, 3), null), "Without a Leistungsdatum the Belegdatum decides.");
    }

    [TestMethod]
    public void WithoutProfile_TheBooksAreIstTaxed_AndHaveNoPeriods()
    {
        var perioden = new BuchungPerioden([], []);

        Assert.AreEqual(Versteuerungsart.Istbesteuerung, perioden.VersteuerungsartOn(new DateOnly(2026, 5, 1)));
        Assert.IsEmpty(perioden.ZeitraeumeOf(2026));
    }

    [TestMethod]
    public void Zeitraeume_FollowTheProfileValidAtTheStartOfEachQuarter()
    {
        var perioden = new BuchungPerioden(
            [
                Profil(new DateOnly(2025, 1, 1), UvaZeitraum.Keiner, Versteuerungsart.Istbesteuerung),
                Profil(new DateOnly(2026, 2, 1), UvaZeitraum.Monat, Versteuerungsart.Istbesteuerung),
                Profil(new DateOnly(2026, 7, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung),
            ],
            []);

        var kennungen = perioden.ZeitraeumeOf(2026).Select(zeitraum => zeitraum.Kennung).ToArray();

        // Q1 starts without UVA; from February on monthly would only start with the next quarter.
        CollectionAssert.AreEqual(new[] { "2026-04", "2026-05", "2026-06", "2026-Q3", "2026-Q4" }, kennungen);
    }

    [TestMethod]
    public void ReportedQuarter_KeepsTheKindItWasReportedWith()
    {
        var perioden = new BuchungPerioden(
            [Profil(new DateOnly(2012, 1, 1), UvaZeitraum.Monat, Versteuerungsart.Istbesteuerung)],
            [Meldung(MeldezeitraumArt.Quartal, 1, new DateOnly(2026, 5, 12))]);

        var kennungen = perioden.ZeitraeumeOf(2026).Select(zeitraum => zeitraum.Kennung).ToList();

        Assert.AreEqual("2026-Q1", kennungen[0]);
        Assert.AreEqual("2026-04", kennungen[1]);
        Assert.HasCount(10, kennungen);
    }

    [TestMethod]
    public void Kette_IsTheFirstReportFollowedByItsBerichtigungen_AndLocksThePeriod()
    {
        var erste = Meldung(MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10));
        var berichtigung = UvaMeldung.Berichtigung(Guid.NewGuid(), erste, new DateOnly(2026, 11, 20), [new("000", 1m), new("095", 0m)], 0m, "Regelwerk 2026", ByTester);
        var zweite = UvaMeldung.Berichtigung(Guid.NewGuid(), berichtigung, new DateOnly(2026, 11, 27), [new("000", 2m), new("095", 0m)], 0m, "Regelwerk 2026", ByTester);
        var perioden = new BuchungPerioden([Profil(new DateOnly(2012, 1, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung)], [zweite, erste, berichtigung]);

        var kette = perioden.KetteOf(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 3));
        var drin = perioden.GemeldetIn(perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 9, 1), null, new DateOnly(2026, 9, 2)));
        var unbezahlt = perioden.GemeldetIn(perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 9, 1), null, null));
        var danach = perioden.GemeldetIn(perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 9, 1), null, new DateOnly(2026, 10, 1)));

        CollectionAssert.AreEqual(new[] { erste.Id, berichtigung.Id, zweite.Id }, kette.Select(meldung => meldung.Id).ToArray());
        Assert.IsEmpty(perioden.KetteOf(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 4)));
        Assert.AreEqual(erste.Id, drin?.Id, "The lock names the first report of the period.");
        Assert.IsNull(unbezahlt, "Unpaid: in no period yet, so nothing locks it.");
        Assert.IsNull(danach);
    }

    [TestMethod]
    public void Einordnen_InAReportedPeriod_NamesTheReport_AndCatchesNothingUp()
    {
        // Arrange: Q3 reported; an Ausgabe of September is being typed.
        var perioden = new BuchungPerioden([Profil(new DateOnly(2012, 1, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung)], [Meldung(MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10))]);
        var stichtag = perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 9, 10), null, new DateOnly(2026, 9, 12));

        // Act
        var ohneSchluessel = perioden.Einordnen(stichtag, [new BuchungPositionData(null, null, null, 100.00m, 20.00m, null, null)]);
        var mitVorsteuer = perioden.Einordnen(stichtag, [new BuchungPositionData(null, null, "VSt20", 100.00m, 20.00m, null, null)]);
        var gutschrift = perioden.Einordnen(stichtag, [new BuchungPositionData(null, null, "VSt20", -100.00m, -20.00m, null, null)]);

        // Assert: it counts in Q3 by its dates (a difference to the report), whatever it feeds.
        Assert.IsNotNull(ohneSchluessel.Gemeldet);
        Assert.IsNull(ohneSchluessel.NachholenIn);
        Assert.IsNull(mitVorsteuer.NachholenIn, "No new catching-up: the Vorsteuer counts in its own, reported quarter.");
        Assert.IsNotNull(mitVorsteuer.Gemeldet);
        Assert.IsNull(gutschrift.NachholenIn);
    }

    [TestMethod]
    public void Einordnen_OfAnAusgabeCaughtUpUnderTheEarlierRule_KeepsItsPeriod_WhileStillOnlyVorsteuer()
    {
        // Arrange: Q3 reported; an Ausgabe of September stored with its Vorsteuer caught up in Q4.
        var perioden = new BuchungPerioden([Profil(new DateOnly(2012, 1, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung)], [Meldung(MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10))]);
        var stichtag = perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 9, 10), null, new DateOnly(2026, 9, 12));
        var bisher = new DateOnly(2026, 10, 1);

        // Act
        var vorsteuer = perioden.Einordnen(stichtag, [new BuchungPositionData(null, null, "VSt20", 100.00m, 20.00m, null, null)], bisher);
        var gutschrift = perioden.Einordnen(stichtag, [new BuchungPositionData(null, null, "VSt20", -100.00m, -20.00m, null, null)], bisher);

        // Assert
        Assert.AreEqual("2026-Q4", vorsteuer.NachholenIn?.Kennung, "Existing data keep counting where they count today.");
        Assert.IsNull(gutschrift.NachholenIn, "Changed into a credit it counts in its own period.");
    }

    [TestMethod]
    public void Stichtag_OfAnErwerb_IsItsInvoice_WhateverThePayment_AndWithAKeyWithoutKennzahlBeside()
    {
        var perioden = new BuchungPerioden([Profil(new DateOnly(2012, 1, 1), UvaZeitraum.Quartal, Versteuerungsart.Istbesteuerung)], []);

        // Delivered 10 August, invoiced 2 October, paid 20 October: the 15th of the month after the delivery decides.
        var erwerb = perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 10, 2), new DateOnly(2026, 8, 10), new DateOnly(2026, 10, 20), ["IGE20", "VSt0"]);
        var ohneSchluessel = perioden.Stichtag(BuchungArt.Ausgabe, new DateOnly(2026, 10, 2), new DateOnly(2026, 8, 10), new DateOnly(2026, 10, 20));

        Assert.AreEqual((new DateOnly(2026, 9, 15), false), (erwerb.Tag, erwerb.Vorlaeufig));
        Assert.AreEqual(new DateOnly(2026, 10, 20), ohneSchluessel.Tag, "Without the keys the ordinary rule: the payment.");
    }
}
