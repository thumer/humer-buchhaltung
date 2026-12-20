using HumerBuchhaltung.Domain.Bank;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>The everyday lines a bank writes on its own: fees, interest, KESt. Invented texts and figures.</summary>
[TestClass]
public sealed class KontoabschlussTests
{
    private static readonly Guid Bank = Guid.Parse("00000000-0000-7000-8000-0000000000b1");
    private static readonly Guid Andere = Guid.Parse("00000000-0000-7000-8000-0000000000b2");

    private static AbgleichZeile Zeile(decimal betrag, string text, string? bankname = null) =>
        new(Guid.NewGuid(), new DateOnly(2026, 11, 30), betrag, text, Buchungstext.Zerlegen(text), bankname);

    [TestMethod]
    [DataRow(-7.90, "Zahlungsreferenz: Kontoführung November 2026", KontoabschlussArt.Spesen)]
    [DataRow(-1.20, "Zahlungsreferenz: Spesen", KontoabschlussArt.Spesen)]
    [DataRow(-3.00, "Zahlungsreferenz: Kartenentgelt 2026", KontoabschlussArt.Spesen)]
    [DataRow(0.42, "Zahlungsreferenz: Habenzinsen", KontoabschlussArt.Habenzinsen)]
    [DataRow(-4.18, "Zahlungsreferenz: Sollzinsen 4. Quartal", KontoabschlussArt.Sollzinsen)]
    [DataRow(-5.12, "Zahlungsreferenz: Überziehungszinsen", KontoabschlussArt.Sollzinsen)]
    [DataRow(-0.11, "Zahlungsreferenz: KESt", KontoabschlussArt.Kapitalertragsteuer)]
    [DataRow(-0.11, "Zahlungsreferenz: Kapitalertragsteuer Zinsen", KontoabschlussArt.Kapitalertragsteuer)]
    public void Erkennen_TheBanksOwnLines_ByTheirText(double betrag, string text, KontoabschlussArt art) =>
        Assert.AreEqual(art, Kontoabschluss.Erkennen(Zeile((decimal)betrag, text)));

    [TestMethod]
    [DataRow(-7.90, "Zahlungsempfänger: Elektro Probe Zahlungsreferenz: Spesen Oktober")]
    [DataRow(-7.90, "Zahlungsreferenz: Spesen IBAN Zahlungsempfänger: AT680000000000007733")]
    [DataRow(7.90, "Zahlungsreferenz: Spesenersatz")]
    [DataRow(-120.00, "Zahlungsreferenz: Miete November")]
    [DataRow(-12.00, "Zahlungsreferenz: Zinssatz neu")]
    public void Erkennen_ALineWithAnotherSideOrAnotherPurpose_IsNone(double betrag, string text) =>
        Assert.IsNull(Kontoabschluss.Erkennen(Zeile((decimal)betrag, text)));

    [TestMethod]
    public void Bank_TheOnePartnerNamedLikeTheBankOfTheAccount()
    {
        var partner = new AbgleichPartner[] { new(Bank, "Musterbank AG", []), new(Andere, "Elektro Probe", []) };

        Assert.AreEqual(Bank, Kontoabschluss.Bank(Zeile(-7.90m, "Zahlungsreferenz: Spesen", "Musterbank"), partner));
        Assert.IsNull(Kontoabschluss.Bank(Zeile(-7.90m, "Zahlungsreferenz: Spesen"), partner), "Without a bank name in the account.");
        Assert.IsNull(Kontoabschluss.Bank(Zeile(-7.90m, "Zahlungsreferenz: Spesen", "Beispielbank"), partner), "Another bank than the partner.");
        Assert.IsNull(
            Kontoabschluss.Bank(Zeile(-7.90m, "Zahlungsreferenz: Spesen", "Musterbank"), [.. partner, new(Guid.NewGuid(), "Musterbank GmbH", [])]),
            "Two partners could be the bank.");
    }
}
