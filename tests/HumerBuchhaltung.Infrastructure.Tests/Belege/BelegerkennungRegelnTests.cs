using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Tests.Belege;

/// <summary>
/// The mapping rules of the Belegerkennung against invented recognition results, built the way a
/// service returns them: a monthly credit note of an electricity buyer with Übergang der Steuerschuld,
/// an invoice with 20 % and 10 %, a till receipt of an unknown shop, a document that does not add up,
/// an invoice from abroad without tax. Every name, number and amount is invented.
/// </summary>
[TestClass]
public sealed class BelegerkennungRegelnTests
{
    private static readonly Guid Einspeisung = Guid.NewGuid();
    private static readonly Guid Material = Guid.NewGuid();
    private static readonly Guid Bewirtung = Guid.NewGuid();
    private static readonly Guid Abnehmer = Guid.NewGuid();
    private static readonly Guid Gasthaus = Guid.NewGuid();
    private static readonly Guid Baumarkt = Guid.NewGuid();
    private static readonly Guid Ausland = Guid.NewGuid();
    private static readonly Guid Tracker = Guid.NewGuid();
    private static readonly Guid Dach = Guid.NewGuid();
    private static readonly Guid Speicher = Guid.NewGuid();
    private static readonly Guid Wiese = Guid.NewGuid();
    private static readonly Guid Haus = Guid.NewGuid();
    private const string TrackerZaehlpunkt = "AT0030000000000000000000000012345";

    private static readonly ErkennungsKontext Kontext = new(
        "Muster Anna u Bernd",
        "ATU 1234 5678",
        [
            new ErkennungsPartner(Abnehmer, "Stromabnehmer Muster AG", "ATU87654321", Einspeisung, "RC"),
            new ErkennungsPartner(Gasthaus, "Gasthaus Zur Musterlinde", null, Bewirtung, "VSt10"),
            new ErkennungsPartner(Baumarkt, "Baumarkt Beispiel GmbH", "ATU11112222", Material, "VSt20"),
            new ErkennungsPartner(Ausland, "Muster Software GmbH", "DE123456789", Material, null),
        ],
        [
            new ErkennungsKategorie(Einspeisung, "Einspeisung", KategorieKind.Einnahme, true, false),
            new ErkennungsKategorie(Material, "Kleinmaterial", KategorieKind.Ausgabe, true, false),
            new ErkennungsKategorie(Bewirtung, "Bewirtung", KategorieKind.Ausgabe, true, false),
        ],
        [
            new ErkennungsAnlage(Tracker, "PV Tracker", Wiese, "Musterwiese", "Feldweg", [TrackerZaehlpunkt]),
            new ErkennungsAnlage(Dach, "PV Dach", Haus, "Wohnhaus", "Musterweg 1", ["AT0030000000000000000000000067890"]),
            new ErkennungsAnlage(Speicher, "Speicher", Haus, "Wohnhaus", "Musterweg 1", []),
        ],
        Herkunft.Upload);

    private static Erkannt<T> E<T>(T wert, double konfidenz = 0.95) => new(wert, konfidenz, new ErkannteStelle(1, [1, 1, 2, 1, 2, 2, 1, 2]));

    private static DateOnly Day(int month, int day) => new(2026, month, day);

    private static ErkannterBeleg Gutschrift() => new()
    {
        Quelle = "Test",
        Seiten = 1,
        Belegart = E(ErkannteBelegart.Gutschrift),
        AusstellerName = E("STROMABNEHMER MUSTER A.G."),
        AusstellerUid = E("ATU 8765 4321"),
        EmpfaengerName = E("Muster Anna u Bernd"),
        EmpfaengerUid = E("ATU12345678"),
        Belegnummer = E(" GS-2026-11-0042 "),
        Belegdatum = E(Day(12, 3)),
        LeistungVon = E(Day(11, 1)),
        LeistungBis = E(Day(11, 30)),
        Positionen = [new ErkanntePosition(E("Einspeisung November 2026, 1.204 kWh"), E(168.56m))],
        SummeNetto = E(168.56m),
        SummeUmsatzsteuer = E(0m),
        SummeBrutto = E(168.56m),
        Waehrung = E("EUR"),
        UebergangSteuerschuld = E(true, 0.92),
        Zaehlpunkt = E(TrackerZaehlpunkt.Insert(8, " "), 0.88),
        Iban = E("AT00 0000 0000 0000 0000"),
    };

    [TestMethod]
    public void Gutschrift_WithUebergangDerSteuerschuld_BecomesACompleteEinnahmeWithRC()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift(), Kontext);

        Assert.IsTrue(result.Vollstaendig, string.Join(", ", result.FehltFuerVorschlag));
        var buchung = result.Buchung;
        Assert.AreEqual(BuchungArt.Einnahme, buchung.Art);
        Assert.AreEqual(Abnehmer, buchung.GeschaeftspartnerId);
        Assert.AreEqual("GS-2026-11-0042", buchung.Belegnummer);
        Assert.AreEqual(Day(12, 3), buchung.Belegdatum);
        Assert.AreEqual(Day(11, 30), buchung.Leistungsdatum, "The end of the period is the day of the supply.");
        Assert.AreEqual(Zahlungsweg.Bank, buchung.Zahlungsweg);
        Assert.IsNull(buchung.Zahlungsdatum, "Paid is what the bank says, not the document.");
        Assert.AreEqual(Tracker, buchung.TechnischeAnlageId, "Found by the metering point number.");
        var position = buchung.Positionen!.Single();
        Assert.AreEqual(Einspeisung, position.KategorieId);
        Assert.AreEqual("RC", position.Steuerschluessel);
        Assert.AreEqual((168.56m, 0m, 168.56m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value));
        // The plant came from the metering point read with medium confidence: the one thing to look at.
        CollectionAssert.AreEqual(new[] { "Bitte mit dem Original vergleichen: Anlage." }, result.Hinweise.ToArray(), string.Join(" | ", result.Hinweise));
        Assert.AreEqual(ErkennungsSicherheit.Hoch, result.Felder.Single(feld => feld.Feld == "partnerId").Sicherheit);
        Assert.AreEqual(ErkennungsSicherheit.Mittel, result.Felder.Single(feld => feld.Feld == "anlageId").Sicherheit);
        Assert.AreEqual(1, result.Felder.Single(feld => feld.Feld == "belegnummer").Stelle!.Seite);
        Assert.IsTrue(result.Felder.Any(feld => feld.Feld == "iban"), "Payment details are shown beside the result.");
    }

    private static ErkannterBeleg VonUnbekannt(ErkannteBelegart art = ErkannteBelegart.Rechnung) => new()
    {
        Quelle = "Test",
        Belegart = E(art),
        AusstellerName = E("Muster Handel SE"),
        AusstellerUid = E("DE 987 654 321"),
        AusstellerAnschrift = E("Musterweg 5, 01067 Musterstadt"),
        Belegnummer = E("RE-1"),
        Belegdatum = E(Day(12, 23)),
        SummeNetto = E(50m),
        SummeUmsatzsteuer = E(0m),
        SummeBrutto = E(50m),
        Iban = E("DE02 1203 0000 0000 2020 51"),
    };

    [TestMethod]
    public void UnknownPartner_IsProposedWithWhatTheBelegSays_NeverCreated()
    {
        var result = BelegerkennungRegeln.Vorbereiten(VonUnbekannt(), Kontext);

        Assert.IsNull(result.Buchung.GeschaeftspartnerId);
        var neu = result.NeuerPartner!;
        Assert.AreEqual(
            ("Muster Handel SE", "DE987654321", "Musterweg 5", "01067", "Musterstadt", "DE"),
            (neu.Name, neu.Uid, neu.Street, neu.PostalCode, neu.City, neu.Country));
        CollectionAssert.AreEqual(new[] { "DE02120300000000202051" }, neu.Ibans.ToArray());
    }

    [TestMethod]
    public void KnownPartner_IsNotProposed()
    {
        Assert.IsNull(BelegerkennungRegeln.Vorbereiten(Gutschrift(), Kontext).NeuerPartner);
    }

    [TestMethod]
    public void SeveralPartnersThatFit_AreChosenFrom_NotAddedTo()
    {
        var doppelt = Kontext with
        {
            Partner = [new ErkennungsPartner(Guid.NewGuid(), "Muster Handel SE", null, null, null), new ErkennungsPartner(Guid.NewGuid(), "Muster Handel", null, null, null)],
        };
        var gleicheUid = Kontext with
        {
            Partner = [new ErkennungsPartner(Guid.NewGuid(), "Eins", "DE987654321", null, null), new ErkennungsPartner(Guid.NewGuid(), "Zwei", "DE987654321", null, null)],
        };

        Assert.IsNull(BelegerkennungRegeln.Vorbereiten(VonUnbekannt(), doppelt).NeuerPartner);
        Assert.IsNull(BelegerkennungRegeln.Vorbereiten(VonUnbekannt(), gleicheUid).NeuerPartner);
    }

    [TestMethod]
    [DataRow(ErkannteBelegart.Gutschrift)]
    [DataRow(ErkannteBelegart.Lieferantengutschrift)]
    public void IbanOfACredit_IsTheMandantsOwn_AndNotProposed(ErkannteBelegart art)
    {
        var neu = BelegerkennungRegeln.Vorbereiten(VonUnbekannt(art), Kontext).NeuerPartner!;

        Assert.AreEqual("Muster Handel SE", neu.Name);
        Assert.IsEmpty(neu.Ibans);
    }

    [TestMethod]
    public void CustomerOfAnOwnInvoice_IsProposedWithoutTheAddressAndIbanOfTheMandant()
    {
        var eigene = VonUnbekannt() with
        {
            AusstellerName = E("Muster Anna u Bernd"),
            AusstellerUid = E("ATU12345678"),
            EmpfaengerName = E("Neukunde Beispiel GmbH"),
        };

        var neu = BelegerkennungRegeln.Vorbereiten(eigene, Kontext).NeuerPartner!;

        Assert.AreEqual(("Neukunde Beispiel GmbH", null, null, null), (neu.Name, neu.Street, neu.City, neu.Country));
        Assert.IsEmpty(neu.Ibans);
    }

    [TestMethod]
    public void Rechnung_With20And10Percent_BecomesOnePositionPerRate_KeyByTheAmounts()
    {
        var beleg = new ErkannterBeleg
        {
            Quelle = "Test",
            Belegart = E(ErkannteBelegart.Rechnung),
            AusstellerName = E("Gasthaus zur Musterlinde"),
            Belegnummer = E("2026-1124-08"),
            Belegdatum = E(Day(11, 24)),
            Positionen =
            [
                new ErkanntePosition(E("Speisen"), E(38.18m), E(10m)),
                new ErkanntePosition(E("Getränke"), E(10.25m), E(20m)),
            ],
            Steuerzeilen =
            [
                new ErkannteSteuerzeile(E(10m), E(38.18m), E(3.82m)),
                new ErkannteSteuerzeile(E(20m), E(10.25m), E(2.05m)),
            ],
            SummeNetto = E(48.43m),
            SummeUmsatzsteuer = E(5.87m),
            SummeBrutto = E(54.30m),
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.IsTrue(result.Vollstaendig, string.Join(", ", result.FehltFuerVorschlag));
        Assert.AreEqual(BuchungArt.Ausgabe, result.Buchung.Art);
        Assert.AreEqual(Gasthaus, result.Buchung.GeschaeftspartnerId, "Found by the name, whatever the case.");
        var positionen = result.Buchung.Positionen!;
        Assert.HasCount(2, positionen);
        Assert.AreEqual(("Speisen", "VSt10", 38.18m, 3.82m, 42.00m), (positionen[0].Bezeichnung, positionen[0].Steuerschluessel, positionen[0].Netto!.Value, positionen[0].Umsatzsteuer!.Value, positionen[0].Brutto!.Value));
        Assert.AreEqual(("Getränke", "VSt20", 10.25m, 2.05m, 12.30m), (positionen[1].Bezeichnung, positionen[1].Steuerschluessel, positionen[1].Netto!.Value, positionen[1].Umsatzsteuer!.Value, positionen[1].Brutto!.Value));
        Assert.IsTrue(positionen.All(position => position.KategorieId == Bewirtung));

        // The key of the 20 % line differs from the partner's usual 10 %: worth a look, nothing more.
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("VSt10", StringComparison.Ordinal)), string.Join(" | ", result.Hinweise));
    }

    [TestMethod]
    public void Kassenbon_OfAnUnknownShop_LeavesThePartnerEmpty_AndNamesWhatWasRead()
    {
        var beleg = new ErkannterBeleg
        {
            Quelle = "Test",
            Belegart = E(ErkannteBelegart.Kassenbon, 0.93),
            AusstellerName = E("ELEKTROHANDEL BEISPIEL", 0.81),
            Belegdatum = E(Day(11, 18), 0.84),
            Positionen = [new ErkanntePosition(E("MC4 STECKER 4 ST", 0.7), Brutto: E(23.60m, 0.8))],
            Steuerzeilen = [new ErkannteSteuerzeile(E(20m, 0.83), Umsatzsteuer: E(3.93m, 0.65))],
            SummeBrutto = E(23.60m, 0.87),
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext with { BelegHerkunft = Herkunft.Foto });

        Assert.IsFalse(result.Vollstaendig);
        CollectionAssert.IsSubsetOf(new[] { "Geschäftspartner", "Belegnummer", "Kategorie" }, result.FehltFuerVorschlag.ToArray());
        Assert.IsNull(result.Buchung.GeschaeftspartnerId, "A partner is never guessed or created.");
        Assert.AreEqual("ELEKTROHANDEL BEISPIEL", result.NichtGefunden.Single(feld => feld.Feld == "partnerId").Gelesen);
        Assert.AreEqual(Zahlungsweg.Bar, result.Buchung.Zahlungsweg);
        Assert.AreEqual(Day(11, 18), result.Buchung.Zahlungsdatum, "A receipt is paid on the spot.");
        var position = result.Buchung.Positionen!.Single();
        Assert.AreEqual((19.67m, 3.93m, 23.60m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value), "Tax and total as printed, net follows.");
        Assert.AreEqual("VSt20", position.Steuerschluessel);
        Assert.IsNull(position.KategorieId);
        Assert.AreEqual(ErkennungsSicherheit.Niedrig, result.Felder.Single(feld => feld.Feld == "positionen.0.ust").Sicherheit);
    }

    [TestMethod]
    public void Betraege_ThatDoNotAddUp_KeepTaxAndTotalOfTheDocument_AndSaySo()
    {
        var beleg = new ErkannterBeleg
        {
            Quelle = "Test",
            Belegart = E(ErkannteBelegart.Rechnung),
            AusstellerName = E("Baumarkt Beispiel"),
            AusstellerUid = E("ATU99999999"),
            Belegnummer = E("R-778"),
            Belegdatum = E(Day(11, 6)),
            SummeNetto = E(100.00m),
            SummeUmsatzsteuer = E(20.00m),
            SummeBrutto = E(120.50m),
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.AreEqual(Baumarkt, result.Buchung.GeschaeftspartnerId, "The UID read fits no partner; the name without legal form does.");
        var position = result.Buchung.Positionen!.Single();
        Assert.AreEqual((100.50m, 20.00m, 120.50m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value));
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("passen nicht zusammen", StringComparison.Ordinal) && hinweis.Contains("120,50 €", StringComparison.Ordinal)), string.Join(" | ", result.Hinweise));
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("ATU99999999", StringComparison.Ordinal) && hinweis.Contains("ATU11112222", StringComparison.Ordinal)), "The UID read differs from the partner's.");
        Assert.IsFalse(result.Felder.Any(feld => feld.Feld == "positionen.0.netto"), "The net amount was calculated, not read.");

        // 20.00 on 100.50 is no rate of the year: the key is left to the person.
        Assert.IsNull(position.Steuerschluessel);
        Assert.IsFalse(result.Vollstaendig);
    }

    [TestMethod]
    public void Rechnung_FromAnotherEuCountryWithoutTax_LeavesTheKeyEmpty_AndNamesTheErwerb()
    {
        var beleg = new ErkannterBeleg
        {
            Quelle = "Test",
            Belegart = E(ErkannteBelegart.Rechnung),
            AusstellerName = E("Muster Software GmbH"),
            AusstellerUid = E("DE123456789"),
            Belegnummer = E("INV-2026-5501"),
            Belegdatum = E(Day(11, 2)),
            SummeNetto = E(49.00m),
            SummeUmsatzsteuer = E(0m),
            SummeBrutto = E(49.00m),
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.AreEqual(Ausland, result.Buchung.GeschaeftspartnerId);
        Assert.IsNull(result.Buchung.Positionen!.Single().Steuerschluessel);
        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "Steuerschlüssel");
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("Innergemeinschaftlicher Erwerb 20 %", StringComparison.Ordinal)), string.Join(" | ", result.Hinweise));
    }

    [TestMethod]
    public void Ausgabe_WithUebergangDerSteuerschuld_HasNoKeyInTheRuleSet_AndIsLeftToThePerson()
    {
        var beleg = Gutschrift() with { Belegart = E(ErkannteBelegart.Rechnung), AusstellerName = E("Baumarkt Beispiel GmbH"), AusstellerUid = E("ATU11112222") };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.AreEqual(BuchungArt.Ausgabe, result.Buchung.Art);
        Assert.IsNull(result.Buchung.Positionen!.Single().Steuerschluessel);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("Steuerberatung", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Gutschrift_WithoutHintOnUebergang_TakesThePartnersUsualZeroKey_ToBeChecked()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { UebergangSteuerschuld = null }, Kontext);

        Assert.AreEqual(BuchungArt.Einnahme, result.Buchung.Art, "The partner usually receives Einnahmen: self-billing.");
        Assert.AreEqual("RC", result.Buchung.Positionen!.Single().Steuerschluessel);
        Assert.AreEqual(ErkennungsSicherheit.Mittel, result.Felder.Single(feld => feld.Feld == "positionen.0.steuerschluessel").Sicherheit);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("übliche Schlüssel", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Einnahme_WithoutTaxAndWithoutUsualKey_LeavesTheKeyEmpty()
    {
        var kontext = Kontext with { Partner = [.. Kontext.Partner.Select(partner => partner.Id == Abnehmer ? partner with { DefaultSteuerschluessel = null } : partner)] };

        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { UebergangSteuerschuld = null }, kontext);

        Assert.IsNull(result.Buchung.Positionen!.Single().Steuerschluessel);
        Assert.IsFalse(result.Vollstaendig);
    }

    [TestMethod]
    public void Beleg_AddressedToAnotherUid_IsFlagged()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { EmpfaengerUid = E("ATU55556666") }, Kontext);

        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("ATU55556666", StringComparison.Ordinal) && hinweis.Contains("ATU12345678", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Rechnung_IssuedByTheMandantItself_IsAnEinnahmeFromItsRecipient()
    {
        var beleg = new ErkannterBeleg
        {
            Quelle = "Test",
            Belegart = E(ErkannteBelegart.Rechnung),
            AusstellerName = E("Muster Anna u. Bernd"),
            AusstellerUid = E("ATU12345678"),
            EmpfaengerName = E("Stromabnehmer Muster AG"),
            Belegnummer = E("AR-2026-002"),
            Belegdatum = E(Day(11, 10)),
            SummeNetto = E(150m),
            SummeUmsatzsteuer = E(30m),
            SummeBrutto = E(180m),
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.AreEqual(BuchungArt.Einnahme, result.Buchung.Art);
        Assert.AreEqual(Abnehmer, result.Buchung.GeschaeftspartnerId);
        Assert.AreEqual("USt20", result.Buchung.Positionen!.Single().Steuerschluessel);
    }

    [TestMethod]
    public void Anlage_ByTheSiteNamed_OnlyWhenItLeadsToExactlyOnePlant()
    {
        var wiese = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { Zaehlpunkt = null, Leistungsort = E("Anlage Musterwiese, Feldweg") }, Kontext);
        var haus = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { Zaehlpunkt = null, Leistungsort = E("Wohnhaus") }, Kontext);

        Assert.AreEqual(Tracker, wiese.Buchung.TechnischeAnlageId);
        Assert.IsNull(haus.Buchung.TechnischeAnlageId, "The house has two plants; which one is for a person to say.");
        Assert.IsTrue(haus.NichtGefunden.Any(feld => feld.Feld == "anlageId"));
        Assert.IsTrue(haus.Vollstaendig, "The plant is optional for a Vorschlag.");
    }

    [TestMethod]
    public void Waehrung_OtherThanEuro_PreventsAVorschlag()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { Waehrung = E("CHF") }, Kontext);

        Assert.IsFalse(result.Vollstaendig);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("CHF", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void NothingRead_LeavesEverythingEmpty_AndListsWhatIsMissing()
    {
        var result = BelegerkennungRegeln.Vorbereiten(new ErkannterBeleg { Quelle = "Test" }, Kontext);

        Assert.IsNull(result.Buchung.GeschaeftspartnerId);
        Assert.IsNull(result.Buchung.Belegnummer);
        Assert.IsNull(result.Buchung.Belegdatum);
        Assert.IsNull(result.Buchung.Positionen!.Single().Brutto);
        CollectionAssert.IsSubsetOf(new[] { "Geschäftspartner", "Belegnummer", "Belegdatum", "Beträge" }, result.FehltFuerVorschlag.ToArray());
    }

    private static ErkannterBeleg Rechnung(string aussteller, string? uid, decimal netto, decimal steuer, decimal brutto) => new()
    {
        Quelle = "Test",
        Belegart = E(ErkannteBelegart.Rechnung),
        AusstellerName = E(aussteller),
        AusstellerUid = uid is null ? null : E(uid),
        Belegnummer = E("R-2026-0815"),
        Belegdatum = E(Day(11, 12)),
        SummeNetto = E(netto),
        SummeUmsatzsteuer = E(steuer),
        SummeBrutto = E(brutto),
    };

    [TestMethod]
    public void Sonstiges_IsNoBelegForABuchung_AndMakesNoVorschlag()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 50m, 10m, 60m) with { Belegart = E(ErkannteBelegart.Sonstiges) }, Kontext);

        Assert.IsFalse(result.Vollstaendig);
        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "Belegart");
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("kein Beleg für eine Buchung", StringComparison.Ordinal)));
        Assert.AreEqual(ErkennungsSicherheit.Niedrig, result.Felder.Single(feld => feld.Feld == "art").Sicherheit);
    }

    [TestMethod]
    public void Lieferantengutschrift_IsAnAusgabeWithNegativeAmounts()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 50m, 10m, 60m) with { Belegart = E(ErkannteBelegart.Lieferantengutschrift) }, Kontext);

        Assert.AreEqual(BuchungArt.Ausgabe, result.Buchung.Art);
        Assert.AreEqual(Baumarkt, result.Buchung.GeschaeftspartnerId);
        var position = result.Buchung.Positionen!.Single();
        Assert.AreEqual((-50m, -10m, -60m, "VSt20"), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value, position.Steuerschluessel));
        Assert.IsTrue(result.Vollstaendig, string.Join(", ", result.FehltFuerVorschlag));
    }

    [TestMethod]
    public void Gutschrift_OfASupplier_ReadAsSelfBilling_IsLeftToThePerson()
    {
        // Classified as a customer's Gutschrift, but no Übergang der Steuerschuld and the partner usually supplies.
        var beleg = Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 50m, 10m, 60m) with { Belegart = E(ErkannteBelegart.Gutschrift) };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.IsFalse(result.Vollstaendig);
        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "Art");
        Assert.AreEqual(ErkennungsSicherheit.Mittel, result.Felder.Single(feld => feld.Feld == "art").Sicherheit);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("Bitte die Art wählen", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void LowConfidence_OfAFieldOfTheBuchung_HoldsTheVorschlagBack_ButKeepsTheValue()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { Belegnummer = E("GS-2026-11-0042", 0.41) }, Kontext);

        Assert.IsFalse(result.Vollstaendig);
        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "sicher erkannte Angaben (Belegnummer)");
        Assert.AreEqual("GS-2026-11-0042", result.Buchung.Belegnummer, "The form here starts with it, marked.");
        Assert.AreEqual(ErkennungsSicherheit.Niedrig, result.Felder.Single(feld => feld.Feld == "belegnummer").Sicherheit);
    }

    [TestMethod]
    public void MissingConfidence_HoldsNothingBack_ButAsksForALook()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { Belegnummer = new Erkannt<string>("GS-2026-11-0042") }, Kontext);

        Assert.IsTrue(result.Vollstaendig, string.Join(", ", result.FehltFuerVorschlag));
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.StartsWith("Bitte mit dem Original vergleichen", StringComparison.Ordinal) && hinweis.Contains("Belegnummer", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Positionen_ThatMissTheTotal_MakeNoVorschlag()
    {
        var beleg = Rechnung("Gasthaus Zur Musterlinde", null, 48.43m, 5.87m, 60.00m) with
        {
            Steuerzeilen =
            [
                new ErkannteSteuerzeile(E(10m), E(38.18m), E(3.82m)),
                new ErkannteSteuerzeile(E(20m), E(10.25m), E(2.05m)),
            ],
        };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "Beträge");
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("54,30 €", StringComparison.Ordinal) && hinweis.Contains("60,00 €", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Rechnung_FromAnotherEuCountry_OfAPartnerWithUsualErwerb_ProposesIGE20ToBeChecked()
    {
        var kontext = Kontext with { Partner = [.. Kontext.Partner.Select(partner => partner.Id == Ausland ? partner with { DefaultSteuerschluessel = "IGE20" } : partner)] };

        var result = BelegerkennungRegeln.Vorbereiten(Rechnung("Muster Software GmbH", "DE123456789", 49m, 0m, 49m), kontext);

        Assert.AreEqual("IGE20", result.Buchung.Positionen!.Single().Steuerschluessel);
        Assert.AreEqual(ErkennungsSicherheit.Mittel, result.Felder.Single(feld => feld.Feld == "positionen.0.steuerschluessel").Sicherheit);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("Bitte prüfen", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Rechnung_FromOutsideTheEu_WithoutTax_LeavesTheKeyEmpty()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Rechnung("Example Tools Ltd", "CHE123456789", 49m, 0m, 49m), Kontext);

        Assert.IsNull(result.Buchung.Positionen!.Single().Steuerschluessel);
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("außerhalb der EU", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Rechnung_WithoutTax_OfAPartnerWhoseUsualKeyHasTax_IsHeldBack()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 60m, 0m, 60m), Kontext);

        Assert.IsNull(result.Buchung.Positionen!.Single().Steuerschluessel);
        CollectionAssert.Contains(result.FehltFuerVorschlag.ToArray(), "Steuerschlüssel");
    }

    [TestMethod]
    public void Zahlung_IsOnlyAssumed_AndMarked()
    {
        var foto = BelegerkennungRegeln.Vorbereiten(Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 50m, 10m, 60m), Kontext with { BelegHerkunft = Herkunft.Foto });
        var bon = BelegerkennungRegeln.Vorbereiten(Rechnung("Baumarkt Beispiel GmbH", "ATU11112222", 50m, 10m, 60m) with { Belegart = E(ErkannteBelegart.Kassenbon) }, Kontext);

        Assert.AreEqual((Zahlungsweg.Bank, (DateOnly?)null), (foto.Buchung.Zahlungsweg, foto.Buchung.Zahlungsdatum), "A photo alone says nothing about the payment.");
        Assert.AreEqual(ErkennungsSicherheit.Mittel, foto.Felder.Single(feld => feld.Feld == "zahlungsweg").Sicherheit);
        Assert.AreEqual((Zahlungsweg.Bar, (DateOnly?)Day(11, 12)), (bon.Buchung.Zahlungsweg, bon.Buchung.Zahlungsdatum));
        Assert.AreEqual(ErkennungsSicherheit.Mittel, bon.Felder.Single(feld => feld.Feld == "zahlungsdatum").Sicherheit);
        Assert.IsTrue(bon.Hinweise.Any(hinweis => hinweis.Contains("Zahlungsdatum", StringComparison.Ordinal)), "The day decides the period: a look.");
    }

    [TestMethod]
    public void SeveralDocumentsOrPagesNotRead_AreNamed()
    {
        var result = BelegerkennungRegeln.Vorbereiten(Gutschrift() with { AnzahlDokumente = 2, Seiten = 3, SeitenDerDatei = 12 }, Kontext);

        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("mehrere Dokumente", StringComparison.Ordinal)));
        Assert.IsTrue(result.Hinweise.Any(hinweis => hinweis.Contains("12 Seiten, gelesen wurden 3", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void TwentyPercentEinnahme_NeverGetsAKeyReservedForTheEigenverbrauch()
    {
        var beleg = Rechnung("Muster Anna u Bernd", "ATU12345678", 250m, 50m, 300m) with { EmpfaengerName = E("Stromabnehmer Muster AG") };

        var result = BelegerkennungRegeln.Vorbereiten(beleg, Kontext);

        Assert.AreEqual(BuchungArt.Einnahme, result.Buchung.Art);
        Assert.AreEqual("USt20", result.Buchung.Positionen!.Single().Steuerschluessel);
    }

    [TestMethod]
    [DataRow(0.95, ErkennungsSicherheit.Hoch)]
    [DataRow(0.9, ErkennungsSicherheit.Hoch)]
    [DataRow(0.75, ErkennungsSicherheit.Mittel)]
    [DataRow(0.4, ErkennungsSicherheit.Niedrig)]
    public void Sicherheit_FollowsTheConfidence(double konfidenz, ErkennungsSicherheit expected)
    {
        Assert.AreEqual(expected, BelegerkennungRegeln.Sicherheit(konfidenz));
        Assert.AreEqual(ErkennungsSicherheit.Mittel, BelegerkennungRegeln.Sicherheit(null), "Without a confidence a value is to be checked.");
    }

    [TestMethod]
    [DataRow("Stromabnehmer Muster AG", "STROMABNEHMER MUSTER A.G.")]
    [DataRow("Modulreinigung Beispiel e.U.", "Modulreinigung Beispiel")]
    [DataRow("Elektro Prüfer GmbH", "Elektro Pruefer Ges.m.b.H.")]
    public void NormalisierterName_IgnoresCasePunctuationUmlautsAndLegalForm(string a, string b)
    {
        Assert.AreEqual(BelegerkennungRegeln.NormalisierterName(a), BelegerkennungRegeln.NormalisierterName(b));
    }
}
