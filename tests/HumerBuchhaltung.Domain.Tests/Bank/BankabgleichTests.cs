using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>The matching rules: candidates, their reasons and rank, collective and part payments, returned payments. Invented figures.</summary>
[TestClass]
public sealed class BankabgleichTests
{
    private static readonly Guid Netz = Guid.Parse("00000000-0000-7000-8000-0000000000a1");
    private static readonly Guid Strom = Guid.Parse("00000000-0000-7000-8000-0000000000a2");
    private static readonly Guid Elektro = Guid.Parse("00000000-0000-7000-8000-0000000000a3");

    private static readonly AbgleichPartner[] Partner =
    [
        new(Netz, "Netzbetreiber Beispiel GmbH", ["DE89 3704 0044 0532 0130 00"]),
        new(Strom, "Stromabnehmer Muster AG", []),
        new(Elektro, "Elektro Probe", []),
    ];

    private static AbgleichZeile Zeile(int monat, int tag, decimal betrag, string text) =>
        new(Guid.NewGuid(), new DateOnly(2026, monat, tag), betrag, text, Buchungstext.Zerlegen(text));

    private static AbgleichBuchung Buchung(Guid partner, BuchungArt art, string belegnummer, int monat, int tag, decimal brutto, DateOnly? bezahlt = null, decimal zugeordnet = 0m) =>
        new(Guid.NewGuid(), art, partner, belegnummer, new DateOnly(2026, monat, tag), null, bezahlt, Zahlungsweg.Bank, brutto, zugeordnet);

    private static IReadOnlyList<AbgleichKandidat> Kandidaten(AbgleichZeile zeile, params AbgleichBuchung[] buchungen) =>
        Bankabgleich.Kandidaten(zeile, buchungen, Bankabgleich.PartnerErkennen(zeile.Teile, Partner, []));

    [TestMethod]
    public void Kandidaten_ExactAmountPartnerByIbanAndNumber_IsClearAndFirst()
    {
        var zeile = Zeile(10, 17, -12.19m, "Zahlungsempfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: NB-2026-109 IBAN Zahlungsempfänger: DE89370400440532013000");
        var richtig = Buchung(Netz, BuchungArt.Ausgabe, "NB-2026-109", 10, 3, 12.19m);
        var andere = Buchung(Netz, BuchungArt.Ausgabe, "NB-2026-108", 9, 3, 12.19m);

        var kandidaten = Kandidaten(zeile, andere, richtig);

        Assert.AreEqual(richtig.Id, kandidaten[0].Posten.Single().BuchungId);
        Assert.IsTrue(kandidaten[0].Eindeutig);
        CollectionAssert.IsSubsetOf(
            new[] { Abgleichsgrund.BetragGleich, Abgleichsgrund.PartnerIban, Abgleichsgrund.Belegnummer },
            kandidaten[0].Gruende.Select(grund => grund.Grund).ToArray());
        Assert.IsFalse(kandidaten[1].Eindeutig);
    }

    [TestMethod]
    public void Kandidaten_WrongDirection_IsNoCandidate()
    {
        var zeile = Zeile(10, 17, 12.19m, "Auftraggeber: Netzbetreiber Beispiel GmbH IBAN Auftraggeber: DE89370400440532013000");

        Assert.IsEmpty(Kandidaten(zeile, Buchung(Netz, BuchungArt.Ausgabe, "NB-2026-109", 10, 3, 12.19m)));
    }

    [TestMethod]
    public void Kandidaten_CreditNoteOfASupplier_ComesInLikeAnEinnahme()
    {
        var zeile = Zeile(10, 20, 30m, "Auftraggeber: Elektro Probe Zahlungsreferenz: GU-2026-7");
        var gutschrift = Buchung(Elektro, BuchungArt.Ausgabe, "GU-2026-7", 10, 18, -30m);

        Assert.AreEqual(gutschrift.Id, Kandidaten(zeile, gutschrift).Single().Posten.Single().BuchungId);
    }

    [TestMethod]
    public void Kandidaten_TwoEqualAmountsWithoutMoreToTellThemApart_NeitherIsClear()
    {
        var zeile = Zeile(10, 12, 50m, "Auftraggeber: Unbekannt Verwendungszweck: Danke");

        var kandidaten = Kandidaten(zeile, Buchung(Strom, BuchungArt.Einnahme, "A-1", 10, 5, 50m), Buchung(Elektro, BuchungArt.Einnahme, "B-2", 10, 6, 50m));

        Assert.HasCount(2, kandidaten);
        Assert.IsTrue(kandidaten.All(kandidat => !kandidat.Eindeutig));
    }

    [TestMethod]
    public void Kandidaten_BuchungPaidAlready_OnlyNearItsDayOfPayment()
    {
        var zeile = Zeile(10, 20, -336m, "Empfänger: Elektro Probe Zahlungsreferenz: Werkstatt");
        var amTag = Buchung(Elektro, BuchungArt.Ausgabe, "RE-1", 10, 14, 336m, bezahlt: new DateOnly(2026, 10, 20));
        var weitWeg = Buchung(Elektro, BuchungArt.Ausgabe, "RE-2", 10, 14, 336m, bezahlt: new DateOnly(2026, 8, 1));

        var kandidaten = Kandidaten(zeile, amTag, weitWeg);

        Assert.AreEqual(amTag.Id, kandidaten.Single().Posten.Single().BuchungId);
        Assert.IsTrue(kandidaten[0].Gruende.Any(grund => grund.Grund == Abgleichsgrund.ZahlungsdatumGleich));
    }

    [TestMethod]
    public void Kandidaten_OneLineForTwoCreditNotes_IsACollectivePayment()
    {
        var zeile = Zeile(10, 12, 201.20m, "Auftraggeber: Stromabnehmer Muster AG Verwendungszweck: Gutschriften GS-2026-0901 GS-2026-0902");
        var wiese = Buchung(Strom, BuchungArt.Einnahme, "GS-2026-0901", 10, 5, 158.59m);
        var haus = Buchung(Strom, BuchungArt.Einnahme, "GS-2026-0902", 10, 5, 42.61m);
        var andere = Buchung(Strom, BuchungArt.Einnahme, "GS-2026-0801", 9, 5, 100m);

        var sammel = Kandidaten(zeile, wiese, haus, andere).First();

        Assert.AreEqual(KandidatArt.Sammelzahlung, sammel.Art);
        CollectionAssert.AreEquivalent(new[] { wiese.Id, haus.Id }, sammel.Posten.Select(posten => posten.BuchungId).ToArray());
        Assert.AreEqual(201.20m, sammel.Posten.Sum(posten => posten.Betrag));
        Assert.IsTrue(sammel.Eindeutig, "Amount, partner by name and both numbers in the text.");
    }

    [TestMethod]
    public void Kandidaten_PartOfAnOpenAmount_OnlyWithPartnerByIbanOrNumber()
    {
        var mitNummer = Zeile(10, 20, -100m, "Empfänger: Elektro Probe Zahlungsreferenz: RE-2026-0300 Anzahlung");
        var ohne = Zeile(10, 20, -100m, "Empfänger: Elektro Probe Zahlungsreferenz: Anzahlung");
        var rechnung = Buchung(Elektro, BuchungArt.Ausgabe, "RE-2026-0300", 10, 15, 400m);

        var teil = Kandidaten(mitNummer, rechnung).Single();
        Assert.AreEqual(KandidatArt.Teilzahlung, teil.Art);
        Assert.AreEqual(-100m, teil.Posten.Single().Betrag);
        Assert.IsFalse(teil.Eindeutig);
        Assert.IsEmpty(Kandidaten(ohne, rechnung), "A name alone is not enough for a part.");
    }

    [TestMethod]
    public void Kandidaten_OutsideTheWindow_AreLeftOut()
    {
        var zeile = Zeile(10, 20, -50m, "Empfänger: Elektro Probe Zahlungsreferenz: Ersatzteil");

        Assert.IsEmpty(Kandidaten(zeile, Buchung(Elektro, BuchungArt.Ausgabe, "X-1", 3, 1, 50m), Buchung(Elektro, BuchungArt.Ausgabe, "X-2", 11, 30, 50m)));
    }

    [TestMethod]
    public void Rueckbuchungen_OppositeAmountOfTheSameSide_AreFound()
    {
        var lastschrift = Zeile(10, 2, -89.40m, "Zahlungsempfänger: Versicherung Muster AG Mandat: HP-4711 IBAN Zahlungsempfänger: AT850000000000004711");
        var andere = Zeile(10, 3, -89.40m, "Zahlungsempfänger: Anderes Muster IBAN Zahlungsempfänger: AT230000000000009901");
        var zurueck = Zeile(10, 6, 89.40m, "Auftraggeber: Versicherung Muster AG Mandat: HP-4711 IBAN Auftraggeber: AT850000000000004711");

        Assert.AreEqual(lastschrift.Id, Bankabgleich.Rueckbuchungen(zurueck, [lastschrift, andere, zurueck]).Single().Id);
        Assert.IsEmpty(Bankabgleich.Rueckbuchungen(lastschrift, [zurueck]), "Only an earlier line is reversed.");

        var zweiterEinzug = Zeile(10, 15, -89.40m, "Zahlungsempfänger: Versicherung Muster AG Mandat: HP-4711 IBAN Zahlungsempfänger: AT850000000000004711");
        Assert.IsEmpty(Bankabgleich.Rueckbuchungen(zweiterEinzug, [lastschrift, zurueck, zweiterEinzug]), "The return belongs to the first debit; the retry is a payment of its own.");
    }

    [TestMethod]
    public void PartnerErkennen_IbanBeforeRuleBeforeName()
    {
        var teile = Buchungstext.Zerlegen("Zahlungsempfänger: Stromabnehmer Muster AG IBAN Zahlungsempfänger: DE89370400440532013000");
        var regel = Bankregel.FuerPartner(Guid.NewGuid(), Guid.NewGuid(), BankregelMerkmal.GegenIban, "DE89370400440532013000", Elektro, null, null, new Confirmation(Guid.NewGuid(), DateTimeOffset.UnixEpoch));

        var erkannt = Bankabgleich.PartnerErkennen(teile, Partner, [regel]);

        CollectionAssert.AreEqual(
            new[] { (Netz, PartnerQuelle.Iban), (Elektro, PartnerQuelle.Regel), (Strom, PartnerQuelle.Name) },
            erkannt.Select(entry => (entry.PartnerId, entry.Quelle)).ToArray());
    }

    [TestMethod]
    [DataRow("netzbetreiber beispiel gmbh", "Netzbetreiber Beispiel GmbH", true)]
    [DataRow("netzbetreiber beispiel", "Netzbetreiber Beispiel GmbH", true)]
    [DataRow("elektro probe e u", "Elektro Probe", true)]
    [DataRow("probe", "Elektro Probe", false)]
    [DataRow("muster", "Stromabnehmer Muster AG", false)]
    public void NamePasst_SignificantWords(string gegenpartei, string name, bool passt) =>
        Assert.AreEqual(passt, Bankabgleich.NamePasst(gegenpartei, name));

    [TestMethod]
    [DataRow("NB-2026-109", "ZAHLUNGSREFERENZNB2026109", true)]
    [DataRow("1", "RECHNUNG1", false)]
    [DataRow("Juni", "MIETEJUNI", false)]
    public void BelegnummerImText_OnlyRealNumbers(string nummer, string text, bool passt) =>
        Assert.AreEqual(passt, Bankabgleich.BelegnummerImText(nummer, text));
}
