using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The rules of partners and of the evaluation of the year, each with what it finds and what it must not find. All values invented.</summary>
[TestClass]
public sealed class PartnerUndAuswertungRegelnTests
{
    [TestMethod]
    [DataRow("Elektro Probe", "Elektro-Probe GmbH")]
    [DataRow("Modulreinigung Beispiel e.U.", "Modulreinigung Beispiel")]
    [DataRow("Netzbetreiber Beispiel GmbH", "Netzbetreiber Beispeil GmbH")]
    [DataRow("Gasthaus Zur Musterlinde", "Gasthaus zur Musterlinde KG")]
    public void PartnerNamen_FastGleich_ForOtherSpellingsOfOneFirm(string links, string rechts) =>
        Assert.IsTrue(PartnerNamen.FastGleich(links, rechts));

    [TestMethod]
    [DataRow("Netzbetreiber Beispiel GmbH", "Netz Beispiel GmbH")]
    [DataRow("Solartechnik Muster GmbH", "Solarteile Muster GmbH")]
    [DataRow("Elba", "Alba")]
    [DataRow("Muster Energie GmbH", "Muster Energie Netz GmbH")]
    [DataRow("GmbH", "AG")]
    public void PartnerNamen_NotFastGleich_ForDifferentFirms(string links, string rechts) =>
        Assert.IsFalse(PartnerNamen.FastGleich(links, rechts));

    [TestMethod]
    public void T4d_PartnerAehnlich_FindsTheSamePartnerEnteredTwice_ByNameUidOrIban()
    {
        var doppelt = new PruefPartner(Guid.NewGuid(), "Elektro-Probe GmbH");
        var gleicheUid = new PruefPartner(Guid.NewGuid(), "Netzdienste Nord", "ATU 9999 9901");
        var gleicheIban = new PruefPartner(Guid.NewGuid(), "Versand Ost", Ibans: ["AT611904300234573201"]);
        var mitIban = new PruefPartner(Guid.NewGuid(), "Bank Beispiel", Ibans: ["AT611904300234573201"]);
        var grundlagen = Grundlagen([]);
        grundlagen = grundlagen with { Partner = [.. grundlagen.Partner, doppelt, gleicheUid, gleicheIban, mitIban] };

        var hinweise = Finde(new PartnerAehnlichRegel(), grundlagen);

        Assert.HasCount(3, hinweise);
        Assert.IsTrue(hinweise.All(hinweis => hinweis.Schwere == PruefSchwere.BitteAnsehen && hinweis.Verweise.Count == 2));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("„Elektro Probe“ und „Elektro-Probe GmbH“ heißen fast gleich", StringComparison.Ordinal)));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("dieselbe UID-Nummer ATU99999901", StringComparison.Ordinal)));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("dieselbe IBAN", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void PartnerAehnlich_IsQuietForDifferentPartners_AndInTheRunOfAPeriod()
    {
        var verwandt = new PruefPartner(Guid.NewGuid(), "Elektro-Probe GmbH");
        var grundlagen = Grundlagen([]);

        Assert.IsEmpty(Finde(new PartnerAehnlichRegel(), grundlagen), "The partners of the books differ.");
        Assert.IsEmpty(Finde(new PartnerAehnlichRegel(), grundlagen with
        {
            Partner = [.. grundlagen.Partner, verwandt],
            Umfang = PruefUmfang.FuerZeitraum(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 4)),
        }));
    }

    [TestMethod]
    public void T4d_PartnerBeleg_FindsAnotherPartnerRecognisedOnTheBeleg()
    {
        var buchung = Ausgabe(Netzbetreiber, "RE-77", Tag(5, 2), 120m);
        var beleg = new PruefBeleg(Guid.NewGuid(), "Rechnung-Mai.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var grundlagen = Grundlagen([buchung]) with { Belege = [beleg], Erkennungen = [new PruefErkennung(beleg.Id, Elektro.Id, null, "RE-77")] };

        var hinweis = Finde(new PartnerBelegRegel(), grundlagen).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "hat die Erkennung „Elektro Probe“ gefunden");
        CollectionAssert.AreEqual(new[] { PruefVerweisArt.Buchung, PruefVerweisArt.Beleg, PruefVerweisArt.Geschaeftspartner }, hinweis.Verweise.Select(verweis => verweis.Art).ToArray());
    }

    [TestMethod]
    public void T4d_PartnerBeleg_FindsADifferentNameReadOnTheBeleg_AndHintsAtAnotherSpelling()
    {
        var anders = Ausgabe(Elektro, "RE-1", Tag(5, 2), 120m);
        var geschrieben = Ausgabe(Netzbetreiber, "NB-1", Tag(5, 3), 18m);
        var belegAnders = new PruefBeleg(Guid.NewGuid(), "a.pdf", DateTimeOffset.UnixEpoch, anders.Id);
        var belegGeschrieben = new PruefBeleg(Guid.NewGuid(), "b.pdf", DateTimeOffset.UnixEpoch, geschrieben.Id);
        var grundlagen = Grundlagen([anders, geschrieben]) with
        {
            Belege = [belegAnders, belegGeschrieben],
            Erkennungen =
            [
                new PruefErkennung(belegAnders.Id, null, "Haustechnik Beispiel OG, UID ATU99999903", "RE-1"),
                new PruefErkennung(belegGeschrieben.Id, null, "Netzbetreiber Beispeil", "NB-1"),
            ],
        };

        var hinweise = Finde(new PartnerBelegRegel(), grundlagen);

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == anders.Id.ToString()).Schwere);
        StringAssert.Contains(hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == anders.Id.ToString()).Text, "steht „Haustechnik Beispiel OG“");
        Assert.AreEqual(PruefSchwere.Hinweis, hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == geschrieben.Id.ToString()).Schwere);
    }

    [TestMethod]
    public void PartnerBeleg_TheShortNameAgainstTheFullName_IsOnlyAHint()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(5, 2), 120m);
        var beleg = new PruefBeleg(Guid.NewGuid(), "a.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var grundlagen = Grundlagen([buchung]) with
        {
            Belege = [beleg],
            Erkennungen = [new PruefErkennung(beleg.Id, null, "Elektro Probe Haustechnik GmbH, UID ATU99999905", "RE-1")],
        };

        Assert.AreEqual(PruefSchwere.Hinweis, Finde(new PartnerBelegRegel(), grundlagen).Single().Schwere);
    }

    [TestMethod]
    public void PartnerBeleg_IsQuietForTheBookedPartner_OrItsNameWithAnotherLegalForm()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(5, 2), 120m);
        var erkannt = new PruefBeleg(Guid.NewGuid(), "a.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var gelesen = new PruefBeleg(Guid.NewGuid(), "b.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var nurUid = new PruefBeleg(Guid.NewGuid(), "c.pdf", DateTimeOffset.UnixEpoch, buchung.Id);
        var grundlagen = Grundlagen([buchung]) with
        {
            Belege = [erkannt, gelesen, nurUid],
            Erkennungen =
            [
                new PruefErkennung(erkannt.Id, Elektro.Id, null, "RE-1"),
                new PruefErkennung(gelesen.Id, null, "ELEKTRO PROBE GmbH", "RE-1"),
                new PruefErkennung(nurUid.Id, null, "UID ATU99999904", "RE-1"),
            ],
        };

        Assert.IsEmpty(Finde(new PartnerBelegRegel(), grundlagen));
    }

    [TestMethod]
    public void KategorieOhneZeile_FindsOneHintPerKategorie_NotPerPosition()
    {
        var kategorie = new PruefKategorie(Guid.NewGuid(), "Pacht Dachfläche", KategorieKind.Ausgabe);
        var grundlagen = Grundlagen([]) with
        {
            Kategorien = [kategorie],
            NichtZugeordnet =
            [
                new PruefNichtZugeordnet(Guid.NewGuid(), 1, kategorie.Id, kategorie.Name, NichtZugeordnetGrund.KeineZeile),
                new PruefNichtZugeordnet(Guid.NewGuid(), 1, kategorie.Id, kategorie.Name, NichtZugeordnetGrund.KeineZeile),
            ],
        };

        var hinweis = Finde(new KategorieOhneZeileRegel(), grundlagen).Single();

        Assert.AreEqual((PruefSchwere.Fehler, PruefVerweisArt.Kategorie), (hinweis.Schwere, hinweis.Verweise.Single().Art));
        StringAssert.Contains(hinweis.Text, "führt 2026 in keine Zeile der Einnahmen-Ausgaben-Rechnung; 2 Positionen zählen dort nirgends");
    }

    [TestMethod]
    public void KategorieOhneZeile_IsQuietWhenEveryPositionCounts() => Assert.IsEmpty(Finde(new KategorieOhneZeileRegel(), Grundlagen([])));

    [TestMethod]
    public void GwgAlsAusgabe_FindsAPurchaseAboveTheLimitOfTheYear_AsAnExpense()
    {
        var buchung = Ausgabe(Elektro, "RE-5", Tag(6, 2), 1450m, kategorie: Kleinmaterial);
        var grundlagen = Grundlagen([buchung]) with
        {
            Auswertungsposten = [new PruefAuswertungsposten(buchung.Id, 1, null, PostenHinweis.UeberGwgGrenze, 1450m, "Wechselrichter", "Material")],
        };

        var hinweis = Finde(new GwgAlsAusgabeRegel(), grundlagen).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "in „Wareneinsatz und Material“ – mehr als die Grenze für geringwertige Wirtschaftsgüter (1.000,00 € netto im Jahr 2026)");
    }

    [TestMethod]
    public void GwgAlsAusgabe_AndAnschaffungAlsAusgabe_AreQuietForOtherHints()
    {
        var grundlagen = Grundlagen([]) with
        {
            Auswertungsposten = [new PruefAuswertungsposten(Guid.NewGuid(), 1, null, PostenHinweis.FuenfzehnTageRegel, 40m, "Gutschrift", "Erloese")],
        };

        Assert.IsEmpty(Finde(new GwgAlsAusgabeRegel(), grundlagen));
        Assert.IsEmpty(Finde(new AnschaffungAlsAusgabeRegel(), grundlagen));
    }

    [TestMethod]
    public void AnschaffungAlsAusgabe_FindsTheCostCountedTwice()
    {
        var buchung = Ausgabe(Solarteile, "SM-1088", Tag(8, 18), 2890m, kategorie: Instandhaltung);
        var grundlagen = Grundlagen([buchung]) with
        {
            Auswertungsposten = [new PruefAuswertungsposten(buchung.Id, 1, null, PostenHinweis.AnschaffungAlsAusgabe, 2890m, "Wechselrichter 15 kW", "Instandhaltung")],
        };

        Assert.AreEqual(PruefSchwere.Fehler, Finde(new AnschaffungAlsAusgabeRegel(), grundlagen).Single().Schwere);
    }

    [TestMethod]
    public void AnlageOhneAbschreibung_FindsAPlantWithIncomeButNoDepreciation_NotOneWithBoth()
    {
        var ohne = new PruefAnlagenergebnis(Guid.NewGuid(), "PV Dach", 812.40m, 0m);
        var mit = new PruefAnlagenergebnis(Guid.NewGuid(), "PV Tracker", 2_410.00m, 1_780.00m);
        var ohneEinnahmen = new PruefAnlagenergebnis(Guid.NewGuid(), "Speicher", 0m, 0m);

        var hinweis = Finde(new AnlageOhneAbschreibungRegel(), Grundlagen([]) with { Anlagenergebnisse = [ohne, mit, ohneEinnahmen] }).Single();

        Assert.AreEqual((PruefSchwere.Hinweis, ohne.TechnischeAnlageId.ToString()), (hinweis.Schwere, hinweis.Verweise.Single().Kennung));
    }

    [TestMethod]
    public void Grenze_IsAnErrorOnceExceeded_AHintWhileNear_AndADecisionLapsesWhenItIsExceeded()
    {
        var nahe = new PruefGrenze(PruefGrenzeArt.Kleinunternehmer, false, 46_000m, 55_000m, 60_500m);
        var ueber = nahe with { Ueberschritten = true, Betrag = 56_000m };
        var sofort = nahe with { Ueberschritten = true, Betrag = 61_000m };
        var gsvg = new PruefGrenze(PruefGrenzeArt.GsvgEinkuenfte, true, 7_100m, 6_613.20m);

        var hinweisNahe = Finde(new GrenzeRegel(), Grundlagen([]) with { Grenzen = [nahe] }).Single();
        var hinweisUeber = Finde(new GrenzeRegel(), Grundlagen([]) with { Grenzen = [ueber] }).Single();
        var hinweisSofort = Finde(new GrenzeRegel(), Grundlagen([]) with { Grenzen = [sofort] }).Single();
        var hinweisGsvg = Finde(new GrenzeRegel(), Grundlagen([]) with { Grenzen = [gsvg] }).Single();

        Assert.AreEqual((PruefSchwere.Hinweis, PruefSchwere.Fehler), (hinweisNahe.Schwere, hinweisUeber.Schwere));
        Assert.AreEqual(hinweisNahe.Schluessel, hinweisUeber.Schluessel);
        Assert.AreNotEqual(hinweisNahe.Stand, hinweisUeber.Stand);
        Assert.AreNotEqual(hinweisUeber.Stand, hinweisSofort.Stand);
        StringAssert.Contains(hinweisUeber.Text, "endet mit Jahresende");
        StringAssert.Contains(hinweisSofort.Text, "über der Toleranzgrenze von 60.500,00 €");
        StringAssert.Contains(hinweisGsvg.Text, "Die Einkünfte (Ergebnis nach Grundfreibetrag) liegen mit 7.100,00 € über der Grenze von 6.613,20 €");
        Assert.AreNotEqual(hinweisGsvg.Schluessel, hinweisUeber.Schluessel);
        Assert.IsEmpty(Finde(new GrenzeRegel(), Grundlagen([])));
    }
}
