using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The rules of duplicates, Belege and missing regular Buchungen, each with what it finds and what it must not find. All values invented.</summary>
[TestClass]
public sealed class DublettenUndBelegRegelnTests
{
    [TestMethod]
    public void DubletteBelegnummer_FindsTheSameNumberOfAPartnerTwice_AlsoAcrossTheYear()
    {
        var vorjahr = Ausgabe(Elektro, "RE-2026-0142", Tag(12, 18, 2025), 346.50m);
        var heuer = Ausgabe(Elektro, "re-2026-0142 ", Tag(1, 8), 346.50m);

        var hinweis = Finde(new DubletteBelegnummerRegel(), Grundlagen([heuer], [vorjahr])).Single();

        Assert.AreEqual(PruefSchwere.Fehler, hinweis.Schwere);
        Assert.HasCount(2, hinweis.Verweise);
        Assert.AreEqual(vorjahr.Id.ToString(), hinweis.Verweise[0].Kennung, "The earlier one first.");
    }

    [TestMethod]
    public void DubletteBelegnummer_TwoBuchungenFromTheBankWithoutNumberOnOneDay_AreNotTheSameDocument()
    {
        var ohne = Belegnummern.BankPlaceholder(Tag(10, 1));
        var nord = Ausgabe(Netzbetreiber, ohne, Tag(10, 1), 15.00m);
        var sued = Ausgabe(Netzbetreiber, ohne, Tag(10, 1), 16.80m);

        Assert.IsEmpty(Finde(new DubletteBelegnummerRegel(), Grundlagen([nord, sued])));
    }

    [TestMethod]
    public void DubletteBelegnummer_WithAVorschlag_AsksToRejectIt_AndReportsThePairOnce()
    {
        var gebucht = Ausgabe(Elektro, "RE-1", Tag(10, 14), 280m);
        var vorschlag = Ausgabe(Elektro, "RE-1", Tag(10, 14), 280m) with { Status = BuchungStatus.Vorschlag, BestaetigtAm = null };

        var hinweise = Pruefregeln.Ordnen(Finde(new DubletteBelegnummerRegel(), Grundlagen([gebucht, vorschlag])));

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweise.Single().Schwere);
        StringAssert.Contains(hinweise.Single().Text, "im Eingang ablehnen");
    }

    [TestMethod]
    public void DubletteBelegnummer_IsQuietAfterAStorno_AndForOtherPartners()
    {
        var original = Ausgabe(Elektro, "RE-1", Tag(9, 24), 308m) with { IstStorniert = true };
        var storno = Ausgabe(Elektro, "RE-1", Tag(10, 14), -308m) with { IstStorno = true };
        var neu = Ausgabe(Elektro, "RE-1", Tag(10, 14), 280m);
        var anderer = Ausgabe(Netzbetreiber, "RE-1", Tag(10, 14), 280m);

        Assert.IsEmpty(Finde(new DubletteBelegnummerRegel(), Grundlagen([original, storno, neu, anderer])));
    }

    [TestMethod]
    public void DubletteBetrag_FindsTheSameAmountOfAPartnerWithinAWeek()
    {
        var rechnung = Ausgabe(Elektro, "RE-0262", Tag(10, 14), 280m);
        var mahnung = Ausgabe(Elektro, "M-0262", Tag(10, 19), 280m);

        var hinweis = Finde(new DubletteBetragRegel(), Grundlagen([rechnung, mahnung])).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "5 Tage auseinander");
    }

    [TestMethod]
    public void DubletteBetrag_IsQuietForMonthlyBillsOfTheSameAmount()
    {
        var buchungen = Enumerable.Range(1, 6).Select(monat => Ausgabe(Netzbetreiber, $"NB-{monat}", Tag(monat, 3), 4.80m)).ToList();

        Assert.IsEmpty(Finde(new DubletteBetragRegel(), Grundlagen(buchungen)));
    }

    [TestMethod]
    public void DubletteBetrag_IsQuietForTheSameFeeOfTwoPlantsOnTheSameDay()
    {
        var tracker = Ausgabe(Netzbetreiber, "NB-1-ZP1", Tag(4, 3), 4.80m) with { TechnischeAnlageId = Guid.NewGuid() };
        var dach = Ausgabe(Netzbetreiber, "NB-1-ZP2", Tag(4, 3), 4.80m) with { TechnischeAnlageId = Guid.NewGuid() };

        Assert.IsEmpty(Finde(new DubletteBetragRegel(), Grundlagen([tracker, dach])));
    }

    [TestMethod]
    public void BelegDoppelt_FindsAWaitingBelegWhoseNumberIsBookedAlready()
    {
        var buchung = Ausgabe(Elektro, "RE-2026-0262", Tag(10, 14), 280m);
        var foto = new PruefBeleg(Guid.NewGuid(), "IMG_2041.jpg", new DateTimeOffset(2026, 10, 30, 9, 0, 0, TimeSpan.Zero));
        var grundlagen = Grundlagen([buchung]) with
        {
            Belege = [foto],
            Erkennungen = [new PruefErkennung(foto.Id, Elektro.Id, null, "RE-2026-0262")],
        };

        var hinweis = Finde(new BelegDoppeltRegel(), grundlagen).Single();

        CollectionAssert.AreEqual(new[] { PruefVerweisArt.Beleg, PruefVerweisArt.Buchung }, hinweis.Verweise.Select(verweis => verweis.Art).ToArray());
    }

    [TestMethod]
    public void BelegDoppelt_IsQuietForAnotherNumber_OrABelegLaidToItsBuchung()
    {
        var buchung = Ausgabe(Elektro, "RE-2026-0262", Tag(10, 14), 280m);
        var anderer = new PruefBeleg(Guid.NewGuid(), "neu.pdf", DateTimeOffset.UnixEpoch);
        var zugeordnet = new PruefBeleg(Guid.NewGuid(), "RE.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var grundlagen = Grundlagen([buchung]) with
        {
            Belege = [anderer, zugeordnet],
            Erkennungen = [new PruefErkennung(anderer.Id, Elektro.Id, null, "RE-2026-0263"), new PruefErkennung(zugeordnet.Id, Elektro.Id, null, "RE-2026-0262")],
        };

        Assert.IsEmpty(Finde(new BelegDoppeltRegel(), grundlagen));
    }

    [TestMethod]
    public void BelegFehlt_FindsAConfirmedBuchungWithoutBeleg()
    {
        var hinweis = Finde(new BelegFehltRegel(), Grundlagen([Ausgabe(Elektro, "RE-1", Tag(3, 2), 100m) with { Belege = 0 }])).Single();

        Assert.AreEqual(PruefSchwere.Hinweis, hinweis.Schwere);
    }

    [TestMethod]
    public void BelegFehlt_IsQuietForAStorno_AVorschlag_TheTakeover_AndOneWithBeleg()
    {
        var storno = Ausgabe(Elektro, "RE-1", Tag(3, 2), -100m) with { Belege = 0, IstStorno = true };
        var vorschlag = Ausgabe(Elektro, "RE-2", Tag(3, 2), 100m) with { Belege = 0, Status = BuchungStatus.Vorschlag };
        var uebernahme = Ausgabe(Elektro, "Übernahme 1/2026 Z7", Tag(3, 2), 100m) with { Belege = 0, Herkunft = Herkunft.Uebernahme };
        var mitBeleg = Ausgabe(Elektro, "RE-3", Tag(3, 2), 100m);
        var spesen = Ausgabe(Netzbetreiber, "KA-2026-1", Tag(3, 31), 18.60m, "VSt0") with { Belege = 0, Herkunft = Herkunft.Bank };

        Assert.IsEmpty(Finde(new BelegFehltRegel(), Grundlagen([storno, vorschlag, uebernahme, mitBeleg, spesen])));
    }

    [TestMethod]
    public void BelegFehlt_FindsAnInvoiceWithVorsteuer_AlsoWhenItCameFromTheBankStatement()
    {
        var abbuchung = Ausgabe(Netzbetreiber, "NB-2026-104", Tag(4, 3), 18.40m) with { Belege = 0, Herkunft = Herkunft.Bank };

        Assert.HasCount(1, Finde(new BelegFehltRegel(), Grundlagen([abbuchung])));
    }

    [TestMethod]
    public void BelegWartet_FindsABelegWaitingForWeeks_NotOneOfYesterday_NorOneBooked()
    {
        var alt = new PruefBeleg(Guid.NewGuid(), "Rechnung-Oktober.pdf", new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));
        var frisch = new PruefBeleg(Guid.NewGuid(), "heute.pdf", new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero));
        var gebucht = new PruefBeleg(Guid.NewGuid(), "gebucht.pdf", new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero), Guid.NewGuid());
        var verworfen = new PruefBeleg(Guid.NewGuid(), "privat.pdf", new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero), Verworfen: true);

        var hinweis = Finde(new BelegWartetRegel(), Grundlagen([]) with { Belege = [alt, frisch, gebucht, verworfen] }).Single();

        Assert.AreEqual(alt.Id.ToString(), hinweis.Verweise.Single().Kennung);
        StringAssert.Contains(hinweis.Text, "42 Tagen");
    }

    [TestMethod]
    public void BelegWartet_LeavesOutBelegeThatArrivedLongAfterThePeriod()
    {
        var spaeter = new PruefBeleg(Guid.NewGuid(), "November.pdf", new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero));
        var grundlagen = Grundlagen([], umfang: PruefUmfang.FuerZeitraum(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 2))) with { Belege = [spaeter] };

        Assert.IsEmpty(Finde(new BelegWartetRegel(), grundlagen));
    }

    [TestMethod]
    public void VorlageFehlt_FindsEachMissingPeriodOnItsOwnKey()
    {
        var vorlage = Guid.NewGuid();
        var grundlagen = Grundlagen([]) with
        {
            FehlendeVorlagen =
            [
                new PruefFehlendeVorlage(vorlage, "Netzkosten Musterwiese", "September 2026", Tag(9, 1), Tag(9, 30), 18.40m),
                new PruefFehlendeVorlage(vorlage, "Netzkosten Musterwiese", "Oktober 2026", Tag(10, 1), Tag(10, 31), 18.40m),
            ],
        };

        var hinweise = Finde(new VorlageFehltRegel(), grundlagen);

        Assert.HasCount(2, hinweise.Select(hinweis => hinweis.Schluessel).Distinct());
        StringAssert.Contains(hinweise[0].Text, "fehlt die Buchung für September 2026");
    }

    [TestMethod]
    public void VorlageFehlt_IsQuietWhenNothingIsMissing() => Assert.IsEmpty(Finde(new VorlageFehltRegel(), Grundlagen([])));
}
