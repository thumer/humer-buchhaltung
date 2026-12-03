using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

/// <summary>The mandatory details of § 11 UStG with fictitious issuers and customers.</summary>
[TestClass]
public sealed class PflichtangabenTests
{
    private static readonly Rechnungsregeln Regeln = Regelwerke.ForJahr(2026).Rechnungen!;

    private static readonly AusstellerAngaben Aussteller = new("Bernd Beispiel", "Musterweg 1", "4000", "Musterdorf", null, HatBankkonto: true);

    private static readonly EmpfaengerAngaben Kunde = new("Anlagenbau Muster GmbH", "Industriestraße 3", "4600", "Wels", "ATU11223344");

    private static RechnungsPruefung Pruefung(
        UmsatzsteuerStatus? status = UmsatzsteuerStatus.Kleinunternehmer,
        AusstellerAngaben? aussteller = null,
        EmpfaengerAngaben? empfaenger = null,
        decimal brutto = 600m,
        string schluessel = "KU",
        Rechnungsregeln? regeln = null,
        bool ohneRegeln = false) =>
        new(
            ohneRegeln ? null : regeln ?? Regeln,
            status,
            aussteller ?? Aussteller,
            empfaenger ?? Kunde,
            new DateOnly(2026, 12, 1),
            [new PositionAngaben("Vermittlungsprovision PV-Anlage Musterhof", schluessel, HatKategorie: true)],
            brutto);

    private static PflichtangabeCode[] Codes(IEnumerable<Pflichtangabe> befunde) => [.. befunde.Select(befund => befund.Code)];

    [TestMethod]
    public void Kleinunternehmer_Complete_HasNoFinding()
    {
        Assert.IsEmpty(Pflichtangaben.Pruefen(Pruefung()));
    }

    [TestMethod]
    public void Kleinunternehmer_NeedsNoUidOfItsOwn_NorTheCustomersAboveTenThousand()
    {
        var befunde = Pflichtangaben.Pruefen(Pruefung(brutto: 12_000m, empfaenger: Kunde with { Uid = null }));

        Assert.IsEmpty(befunde, "§ 11 Abs. 6 UStG: a Kleinunternehmer writes the reduced invoice whatever its amount (UStR 2000 Rz 1627).");
    }

    [TestMethod]
    public void Regelbesteuerung_NeedsTheIssuersUid()
    {
        var befunde = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, schluessel: "USt20"));

        Assert.AreEqual(new Pflichtangabe(PflichtangabeCode.AusstellerUid, "aussteller.uid", true), befunde.Single());
    }

    [TestMethod]
    public void Regelbesteuerung_AboveTenThousandGross_HintsAtTheCustomersUid_WithoutBlocking()
    {
        var aussteller = Aussteller with { Uid = "ATU12345678" };
        var genau = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, aussteller, Kunde with { Uid = null }, brutto: 10_000m, schluessel: "USt20"));
        var darueber = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, aussteller, Kunde with { Uid = null }, brutto: 10_000.01m, schluessel: "USt20"));

        Assert.IsEmpty(genau, "Exactly 10.000 € does not exceed the limit.");
        Assert.AreEqual(new Pflichtangabe(PflichtangabeCode.EmpfaengerUid, "geschaeftspartnerId", false), darueber.Single());
    }

    [TestMethod]
    public void Regelbesteuerung_Kleinbetragsrechnung_MayLeaveOutTheCustomersAddress()
    {
        var aussteller = Aussteller with { Uid = "ATU12345678" };
        var ohneAnschrift = Kunde with { Strasse = null };
        var klein = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, aussteller, ohneAnschrift, brutto: 400m, schluessel: "USt20"));
        var gross = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, aussteller, ohneAnschrift, brutto: 400.01m, schluessel: "USt20"));

        Assert.IsFalse(klein.Single().Blockiert, "Up to 400 € gross only a hint (§ 11 Abs. 6 UStG).");
        Assert.IsTrue(gross.Single().Blockiert);
        Assert.AreEqual(PflichtangabeCode.EmpfaengerAnschrift, gross.Single().Code);
    }

    [TestMethod]
    public void Issuer_WithoutNameAddressOrBankAccount_IsBlocked()
    {
        var befunde = Pflichtangaben.Pruefen(Pruefung(aussteller: new AusstellerAngaben(null, "Musterweg 1", null, "Musterdorf", null, HatBankkonto: false)));

        CollectionAssert.AreEquivalent(new[] { PflichtangabeCode.AusstellerName, PflichtangabeCode.AusstellerAnschrift, PflichtangabeCode.Bankkonto }, Codes(befunde));
        Assert.IsTrue(befunde.All(befund => befund.Blockiert));
    }

    [TestMethod]
    public void Steuerschluessel_MustFitTheStatus()
    {
        Assert.AreEqual(PflichtangabeCode.PositionSteuerschluessel, Pflichtangaben.Pruefen(Pruefung(schluessel: "USt20")).Single().Code, "A Kleinunternehmer shows no tax.");
        Assert.AreEqual(PflichtangabeCode.PositionSteuerschluessel, Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, Aussteller with { Uid = "ATU12345678" }, schluessel: "KU")).Single().Code);
    }

    [TestMethod]
    public void In2024_AKleinunternehmerInvoiceIsRefused_ARegelbesteuerungInvoiceIsNot()
    {
        var regeln2024 = Regelwerke.ForJahr(2024).Rechnungen;

        var kleinunternehmer = Pflichtangaben.Pruefen(Pruefung(regeln: regeln2024));
        var regelbesteuerung = Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.Regelbesteuerung, Aussteller with { Uid = "ATU12345678" }, schluessel: "USt20", regeln: regeln2024));

        Assert.AreEqual(new Pflichtangabe(PflichtangabeCode.KleinunternehmerOhneRegel, "rechnungsdatum", true), kleinunternehmer.Single());
        Assert.IsEmpty(regelbesteuerung, "Kleinbetragsrechnung and the customer's UID are modelled for 2024.");
    }

    [TestMethod]
    public void WithoutRuleSetProfileOrUnternehmer_NothingIsIssued()
    {
        Assert.AreEqual(PflichtangabeCode.KeinRegelwerk, Pflichtangaben.Pruefen(Pruefung(ohneRegeln: true)).Single().Code);
        Assert.AreEqual(PflichtangabeCode.KeinSteuerprofil, Pflichtangaben.Pruefen(Pruefung(status: null)).Single().Code);
        Assert.AreEqual(PflichtangabeCode.KeinUnternehmer, Codes(Pflichtangaben.Pruefen(Pruefung(UmsatzsteuerStatus.KeinUnternehmer)))[0]);
    }

    [TestMethod]
    public void MissingServicePeriodLinesOrAmount_AreBlocking()
    {
        var befunde = Pflichtangaben.Pruefen(Pruefung() with
        {
            LeistungBis = null,
            Positionen = [new PositionAngaben(null, "KU", HatKategorie: false)],
            Brutto = 0m,
        });

        CollectionAssert.AreEquivalent(
            new[] { PflichtangabeCode.Leistungszeitraum, PflichtangabeCode.PositionBezeichnung, PflichtangabeCode.PositionKategorie, PflichtangabeCode.BetragNichtPositiv },
            Codes(befunde));
        Assert.AreEqual("positionen.0.bezeichnung", befunde.Single(befund => befund.Code == PflichtangabeCode.PositionBezeichnung).Field);
    }

    [TestMethod]
    public void Rechnungssteuer_DefaultsByStatus()
    {
        Assert.AreEqual("KU", Rechnungssteuer.Standard(UmsatzsteuerStatus.Kleinunternehmer));
        Assert.AreEqual("USt20", Rechnungssteuer.Standard(UmsatzsteuerStatus.Regelbesteuerung));
        Assert.IsNull(Rechnungssteuer.Standard(UmsatzsteuerStatus.KeinUnternehmer));
    }
}
