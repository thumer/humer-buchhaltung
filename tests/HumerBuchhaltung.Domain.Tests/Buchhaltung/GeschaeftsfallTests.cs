using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

/// <summary>
/// The rule for „the same business case“ with invented, realistic cases: a bill of a network operator booked from the bank
/// statement first and from its document later, a monthly fee, a credit note. Every name, number and amount is invented.
/// </summary>
[TestClass]
public sealed class GeschaeftsfallTests
{
    private static readonly Guid Netzbetreiber = Guid.Parse("0193a7c0-0000-7000-8000-000000000001");
    private static readonly Guid Versicherung = Guid.Parse("0193a7c0-0000-7000-8000-000000000002");

    /// <summary>The bill as booked in the Belegprüfung: its Beleg, its number with leading zeros, not paid.</summary>
    private static GeschaeftsfallSeite Dokument(
        decimal brutto = 129.90m,
        string? belegnummer = "0000482915",
        string belegdatum = "2026-10-02",
        Guid? partner = null,
        BuchungArt? art = BuchungArt.Ausgabe) =>
        new(art, brutto, partner ?? Netzbetreiber, belegnummer, DateOnly.Parse(belegdatum), null, HatBeleg: true, HatBankzeile: false);

    /// <summary>The same bill as made from the bank line: paid on the day of the line, no Beleg, another number.</summary>
    private static GeschaeftsfallSeite Bank(
        decimal brutto = 129.90m,
        string? belegnummer = "NB-2026-109",
        string zahlung = "2026-10-12",
        Guid? partner = null,
        string text = "Zahlungsempfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: NB-2026-109",
        BuchungArt? art = BuchungArt.Ausgabe) =>
        new(art, brutto, partner ?? Netzbetreiber, belegnummer, DateOnly.Parse(zahlung), DateOnly.Parse(zahlung), HatBeleg: false, HatBankzeile: true, [text]);

    [TestMethod]
    public void Vergleichen_DocumentAndBankBuchungOfOneBill_IsLikely()
    {
        var vergleich = Geschaeftsfall.Vergleichen(Dokument(), Bank());

        Assert.IsNotNull(vergleich);
        Assert.AreEqual(GeschaeftsfallStaerke.Wahrscheinlich, vergleich.Staerke);
        CollectionAssert.AreEqual(
            new[] { GeschaeftsfallGrund.GleicherBetrag, GeschaeftsfallGrund.GleicherPartner, GeschaeftsfallGrund.ZahlungKurzDanach, GeschaeftsfallGrund.ErgaenzenSich },
            vergleich.Gruende.ToArray());
    }

    [TestMethod]
    public void Vergleichen_NumberWithLeadingZerosAgainstTheShortOne_IsSure()
    {
        var vergleich = Geschaeftsfall.Vergleichen(Dokument(belegnummer: "0000482915"), Bank(belegnummer: "482915"));

        Assert.IsNotNull(vergleich);
        Assert.AreEqual(GeschaeftsfallStaerke.Sicher, vergleich.Staerke);
        CollectionAssert.Contains(vergleich.Gruende.ToArray(), GeschaeftsfallGrund.GleicheBelegnummer);
    }

    [TestMethod]
    public void Vergleichen_NumberOfTheDocumentInTheTextOfTheBankLine_IsSure()
    {
        var bank = Bank(belegnummer: "Lastschrift Oktober", text: "Zahlungsempfänger: Netzbetreiber Beispiel GmbH Verwendungszweck: RE 482915 vom 02.10.2026");

        var vergleich = Geschaeftsfall.Vergleichen(bank, Dokument());

        Assert.IsNotNull(vergleich);
        Assert.AreEqual(GeschaeftsfallStaerke.Sicher, vergleich.Staerke);
        CollectionAssert.Contains(vergleich.Gruende.ToArray(), GeschaeftsfallGrund.BelegnummerInBankzeile);
    }

    [TestMethod]
    public void Vergleichen_SamePartnerAndNumberTwiceAsDocument_IsLikelyAtLeast()
    {
        var vergleich = Geschaeftsfall.Vergleichen(Dokument(), Dokument(belegnummer: "482915", belegdatum: "2026-10-09"));

        Assert.IsNotNull(vergleich);
        Assert.IsTrue(vergleich.Staerke >= GeschaeftsfallStaerke.Wahrscheinlich);
    }

    [TestMethod]
    public void Vergleichen_PaidSomeWeeksLaterWithAnotherNumber_IsOnlyPossible()
    {
        var vergleich = Geschaeftsfall.Vergleichen(Dokument(belegdatum: "2026-10-02"), Bank(zahlung: "2026-10-27"));

        Assert.IsNotNull(vergleich);
        Assert.AreEqual(GeschaeftsfallStaerke.Moeglich, vergleich.Staerke);
        CollectionAssert.Contains(vergleich.Gruende.ToArray(), GeschaeftsfallGrund.ZahlungSpaeter);
    }

    [TestMethod]
    public void Vergleichen_MonthlyFeeEachWithItsOwnBelegAndBankLine_StaysQuiet()
    {
        var oktober = Dokument(brutto: 45m, belegnummer: "VS-2026-10", belegdatum: "2026-10-01", partner: Versicherung) with { HatBankzeile = true, Zahlungsdatum = new DateOnly(2026, 10, 5) };
        var november = Dokument(brutto: 45m, belegnummer: "VS-2026-11", belegdatum: "2026-11-01", partner: Versicherung) with { HatBankzeile = true, Zahlungsdatum = new DateOnly(2026, 11, 5) };

        Assert.IsNull(Geschaeftsfall.Vergleichen(oktober, november));
    }

    [TestMethod]
    public void Vergleichen_MonthlyFeeDocumentAgainstTheNextMonthsDebit_StaysBelowLikely()
    {
        var dokument = Dokument(brutto: 45m, belegnummer: "VS-2026-10", belegdatum: "2026-10-01", partner: Versicherung);
        var naechsteAbbuchung = Bank(brutto: 45m, belegnummer: "VS-2026-11", zahlung: "2026-11-05", partner: Versicherung, text: "Zahlungsempfänger: Versicherung Beispiel AG Zahlungsreferenz: VS-2026-11");
        var eigeneAbbuchung = Bank(brutto: 45m, belegnummer: "VS-2026-10", zahlung: "2026-10-05", partner: Versicherung, text: "Zahlungsempfänger: Versicherung Beispiel AG Zahlungsreferenz: VS-2026-10");

        var falsch = Geschaeftsfall.Vergleichen(dokument, naechsteAbbuchung);
        var richtig = Geschaeftsfall.Vergleichen(dokument, eigeneAbbuchung);

        Assert.IsTrue(falsch is null || falsch.Staerke == GeschaeftsfallStaerke.Moeglich, "A month later and another number is no likely duplicate.");
        Assert.AreEqual(GeschaeftsfallStaerke.Sicher, richtig!.Staerke);
    }

    [TestMethod]
    public void Vergleichen_MonthlyFeeTwoDocumentsWithDifferentNumbers_StaysQuiet()
    {
        var oktober = Dokument(brutto: 45m, belegnummer: "VS-2026-10", belegdatum: "2026-10-01", partner: Versicherung);
        var november = Dokument(brutto: 45m, belegnummer: "VS-2026-11", belegdatum: "2026-11-01", partner: Versicherung);

        Assert.IsNull(Geschaeftsfall.Vergleichen(oktober, november));
    }

    [TestMethod]
    public void Vergleichen_CreditNoteOfTheSupplier_MatchesOnlyTheCreditNote()
    {
        var gutschrift = Dokument(brutto: -48m, belegnummer: "GS-2026-7");
        var rueckzahlung = Bank(brutto: -48m, belegnummer: "Gutschrift", zahlung: "2026-10-06");
        var einkauf = Bank(brutto: 48m, belegnummer: "Einkauf", zahlung: "2026-10-06");

        Assert.AreEqual(GeschaeftsfallStaerke.Wahrscheinlich, Geschaeftsfall.Vergleichen(gutschrift, rueckzahlung)!.Staerke);
        Assert.IsNull(Geschaeftsfall.Vergleichen(gutschrift, einkauf), "A purchase is not its credit note.");
    }

    [TestMethod]
    public void Vergleichen_ArtUnknownOnOneSide_ComparesTheAmountWithoutSign()
    {
        var erkannt = Dokument(brutto: 48m, art: null);

        Assert.IsNotNull(Geschaeftsfall.Vergleichen(erkannt, Bank(brutto: -48m, zahlung: "2026-10-06")));
    }

    [TestMethod]
    public void Vergleichen_DifferentArt_IsNeverTheSame()
    {
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(), Bank(art: BuchungArt.Einnahme)));
    }

    [TestMethod]
    public void Vergleichen_DifferentAmountByOneCent_IsNeverTheSame()
    {
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(brutto: 129.90m), Bank(brutto: 129.91m)));
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(brutto: 129.90m), Bank(brutto: 129.91m, belegnummer: "0000482915", partner: Versicherung)));
    }

    [TestMethod]
    public void Vergleichen_SameDocumentOfTheSamePartnerWithAnotherAmount_IsLikelyWithoutTheAmount()
    {
        var vergleich = Geschaeftsfall.Vergleichen(Dokument(brutto: 129.90m), Dokument(brutto: 192.90m, belegnummer: "482915"));
        var ohneBetrag = Geschaeftsfall.Vergleichen(Dokument() with { Brutto = null }, Dokument(belegnummer: "482915"));

        Assert.AreEqual(GeschaeftsfallStaerke.Wahrscheinlich, vergleich!.Staerke);
        CollectionAssert.AreEqual(new[] { GeschaeftsfallGrund.GleicheBelegnummer, GeschaeftsfallGrund.GleicherPartner }, vergleich.Gruende.ToArray());
        Assert.IsNotNull(ohneBetrag);
    }

    [TestMethod]
    public void Vergleichen_OtherPartnerWithoutTheSameNumber_IsNeverTheSame()
    {
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(), Bank(partner: Versicherung)));
        Assert.IsNotNull(Geschaeftsfall.Vergleichen(Dokument(), Bank(partner: Versicherung, belegnummer: "482915")), "The same number still counts with a partner chosen differently.");
    }

    [TestMethod]
    public void Vergleichen_ZeroOrMissingAmount_IsNeverTheSame()
    {
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(brutto: 0m), Bank(brutto: 0m)));
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument() with { Brutto = null }, Bank()));
        Assert.IsNull(Geschaeftsfall.Vergleichen(Dokument(brutto: 0m, belegnummer: "X-1", partner: Versicherung), Dokument(brutto: 0m, belegnummer: "X-1")), "Another partner, the same number, nothing to compare.");
    }

    [TestMethod]
    public void ErsteBleibt_TheOneWithTheBeleg()
    {
        Assert.IsTrue(Geschaeftsfall.ErsteBleibt(Dokument(), Bank()));
        Assert.IsFalse(Geschaeftsfall.ErsteBleibt(Bank(), Dokument()));
        Assert.IsTrue(Geschaeftsfall.ErsteBleibt(Bank() with { HatBankzeile = false }, Bank()), "Without Beleg on either side, the one without a bank line.");
    }

    [TestMethod]
    public void Vergleichen_TwoBuchungenWithoutNumberOfOneDay_AreNotTheSameDocumentByTheirPlaceholder()
    {
        // Two feed-in credits of one partner on one day, each made from its bank line; one line was taken back since.
        var ohne = Belegnummern.BankPlaceholder(new DateOnly(2026, 10, 1));
        var eine = Bank(brutto: 15.00m, belegnummer: ohne, zahlung: "2026-10-01", text: "Auftraggeber: Netzbetreiber Beispiel GmbH Verwendungszweck: Einspeisung Anlage Nord");
        var andere = Bank(brutto: 16.80m, belegnummer: ohne, zahlung: "2026-10-01", text: "Auftraggeber: Netzbetreiber Beispiel GmbH Verwendungszweck: Einspeisung Anlage Süd") with { HatBankzeile = false, Bankzeilentexte = [] };

        Assert.IsNull(Geschaeftsfall.Vergleichen(eine, andere), "„Bank“ and the day says there is no number; it is not a number both share.");
    }
}
