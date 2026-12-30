using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Infrastructure.Tests.Belege;

/// <summary>
/// What becomes of the name, UID, address and IBAN of an unknown partner: the parts of the address told apart, the country
/// only where the document says it, and nothing that the Stammdaten would refuse. Every name and number is invented.
/// </summary>
[TestClass]
public sealed class PartnerVorschlagRegelnTests
{
    private const string Iban = "DE02120300000000202051";

    [TestMethod]
    [DataRow("Musterweg 5, 01067 Musterstadt, Deutschland", "Musterweg 5", "01067", "Musterstadt", "DE")]
    [DataRow("Musterweg 5\n01067 Musterstadt\nGERMANY", "Musterweg 5", "01067", "Musterstadt", "DE")]
    [DataRow("Musterweg 5 01067 Musterstadt Deutschland", "Musterweg 5", "01067", "Musterstadt", "DE")]
    [DataRow("Muster Handel SE, Musterweg 5, D-01067 Musterstadt", "Musterweg 5", "01067", "Musterstadt", "DE")]
    [DataRow("Halle 3, Musterweg 5, A-4020 Musterstadt an der Probe", "Halle 3, Musterweg 5", "4020", "Musterstadt an der Probe", "AT")]
    [DataRow("Musterweg 1200, 4020 Musterstadt, Österreich", "Musterweg 1200", "4020", "Musterstadt", "AT")]
    [DataRow("4020 Musterstadt", null, "4020", "Musterstadt", null)]
    [DataRow("Musterweg 5, 01067 Musterstadt", "Musterweg 5", "01067", "Musterstadt", null)]
    [DataRow("1 Sample Street, Dublin, Ireland", null, null, null, "IE")]
    [DataRow("", null, null, null, null)]
    [DataRow(null, null, null, null, null)]
    public void Anschrift_IsToldApart_AndTheCountryOnlyTakenWhereItStands(string? anschrift, string? strasse, string? plz, string? ort, string? land)
    {
        var vorschlag = PartnerVorschlagRegeln.Aus("Muster Handel SE", null, anschrift, null)!;

        Assert.AreEqual((strasse, plz, ort, land), (vorschlag.Street, vorschlag.PostalCode, vorschlag.City, vorschlag.Country));
    }

    [TestMethod]
    [DataRow("DE 123 456 789", "Musterweg 5, 01067 Musterstadt", "DE123456789", "DE", DisplayName = "The UID says the country")]
    [DataRow("ATU12345678", "Musterweg 5, 4020 Musterstadt", "ATU12345678", "AT", DisplayName = "An Austrian one")]
    [DataRow("ATU12345678", "Musterweg 5, 01067 Musterstadt", "ATU12345678", null, DisplayName = "An Austrian UID beside a foreign postal code")]
    [DataRow("ATU12345678", "Musterweg 5, 01067 Musterstadt, Deutschland", "ATU12345678", "DE", DisplayName = "The address comes first")]
    [DataRow("EL123456789", null, "EL123456789", "GR", DisplayName = "Greece writes EL")]
    [DataRow("EU123456789", null, "EU123456789", null, DisplayName = "EU is no country")]
    [DataRow("201/123/45678", null, null, null, DisplayName = "A tax number is no UID")]
    public void Uid_NamesTheCountry_WhereTheAddressDoesNot(string uid, string? anschrift, string? erwartet, string? land)
    {
        var vorschlag = PartnerVorschlagRegeln.Aus("Muster Handel SE", uid, anschrift, null)!;

        Assert.AreEqual((erwartet, land), (vorschlag.Uid, vorschlag.Country));
    }

    [TestMethod]
    public void Iban_IsTakenOnlyWithTheRightCheckDigits()
    {
        CollectionAssert.AreEqual(new[] { Iban }, PartnerVorschlagRegeln.Aus("Muster", null, null, "DE02 1203 0000 0000 2020 51")!.Ibans.ToArray());
        Assert.IsEmpty(PartnerVorschlagRegeln.Aus("Muster", null, null, "DE03 1203 0000 0000 2020 51")!.Ibans);
    }

    [TestMethod]
    [DataRow("Muster Handel SE, UID DE123456789", "Muster Handel SE", "DE123456789", "DE")]
    [DataRow("Muster, Probe & Co KG, UID ATU12345678", "Muster, Probe & Co KG", "ATU12345678", "AT")]
    [DataRow("Muster Handel SE", "Muster Handel SE", null, null)]
    public void Gelesen_OfAnOlderResult_GivesNameUidAndCountry(string gelesen, string name, string? uid, string? land)
    {
        var vorschlag = PartnerVorschlagRegeln.AusGelesen(gelesen)!;

        Assert.AreEqual((name, uid, land, null), (vorschlag.Name, vorschlag.Uid, vorschlag.Country, vorschlag.Street));
    }

    [TestMethod]
    [DataRow("UID DE123456789")]
    [DataRow("")]
    [DataRow(null)]
    public void Gelesen_WithoutAName_IsNoProposal(string? gelesen) => Assert.IsNull(PartnerVorschlagRegeln.AusGelesen(gelesen));

    [TestMethod]
    public void Name_IsOneLine_AndWithoutOneThereIsNoProposal()
    {
        Assert.AreEqual("Muster Handel SE", PartnerVorschlagRegeln.Aus(" Muster\n Handel  SE ", null, null, null)!.Name);
        Assert.IsNull(PartnerVorschlagRegeln.Aus("  ", "DE123456789", "Musterweg 5, 01067 Musterstadt", Iban));
        Assert.IsNull(PartnerVorschlagRegeln.Aus(new string('x', 201), null, null, null));
    }
}
