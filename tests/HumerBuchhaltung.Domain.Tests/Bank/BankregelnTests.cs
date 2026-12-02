using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>The parts of a bank text, part payments, learned rules and the steps of a bank line. Invented values.</summary>
[TestClass]
public sealed class BankregelnTests
{
    private static readonly Confirmation Durch = new(Guid.Parse("00000000-0000-7000-8000-00000000b001"), new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero));

    private static string Quartal(DateOnly tag) => $"{tag.Year}-Q{((tag.Month - 1) / 3) + 1}";

    [TestMethod]
    public void Zerlegen_OnlineBanking_KeepsTheLeadAndNamesThePayee()
    {
        var teile = Buchungstext.Zerlegen("Online Banking vom 20.10 um 08:41 Empfänger: Elektro Probe Zahlungsreferenz: RE-2026-0262 IBAN Empfänger: AT68 0000 0000 0000 7733 BIC Empfänger: BSPLATW1XXX");

        Assert.AreEqual("Online Banking vom 20.10 um 08:41", teile.Vorspann);
        Assert.AreEqual("Elektro Probe", teile.Gegenpartei);
        Assert.AreEqual("RE-2026-0262", teile.Zahlungsreferenz);
        Assert.AreEqual("AT680000000000007733", teile.GegenIban);
        Assert.AreEqual("BSPLATW1XXX", teile.GegenBic);
    }

    [TestMethod]
    public void Zerlegen_ColonInsideAValue_IsNoLabel()
    {
        var teile = Buchungstext.Zerlegen("Zahlungsreferenz: Rechnung 4711: Restbetrag Verwendungszweck: Mandat:X");

        Assert.AreEqual("Rechnung 4711: Restbetrag", teile.Zahlungsreferenz);
        Assert.AreEqual("Mandat:X", teile.Verwendungszweck);
        Assert.IsNull(teile.Mandat);
    }

    [TestMethod]
    public void Zerlegen_TextWithoutLabels_IsTheLead() =>
        Assert.AreEqual(new BankzeileTeile("Abschluss", null, null, null, null, null, null, null, null), Buchungstext.Zerlegen("  Abschluss "));

    [TestMethod]
    public void Vergleichsform_IgnoresCaseUmlautsAndPunctuation() =>
        Assert.AreEqual(Buchungstext.Vergleichsform("Gärtnerei Müller G.m.b.H."), Buchungstext.Vergleichsform("GAERTNEREI MUELLER G M B H"));

    [TestMethod]
    public void Teilzahlung_FirstPart_LeavesTheBuchungUnpaid()
    {
        var bild = Teilzahlung.Bewerten(-400m, [(new DateOnly(2026, 10, 20), -100m)], Quartal);

        Assert.AreEqual(Zahlungsstand.Teilweise, bild.Stand);
        Assert.AreEqual(-300m, bild.Offen);
        Assert.IsNull(bild.Zahlungstag);
    }

    [TestMethod]
    public void Teilzahlung_LastPartInTheSamePeriod_PaysOnItsDay()
    {
        var bild = Teilzahlung.Bewerten(-400m, [(new DateOnly(2026, 10, 20), -100m), (new DateOnly(2026, 11, 5), -300m)], Quartal);

        Assert.AreEqual(Zahlungsstand.Vollstaendig, bild.Stand);
        Assert.AreEqual(new DateOnly(2026, 11, 5), bild.Zahlungstag);
    }

    [TestMethod]
    public void Teilzahlung_PartsInTwoPeriods_MustBeSplit()
    {
        var bild = Teilzahlung.Bewerten(400m, [(new DateOnly(2026, 9, 28), 100m), (new DateOnly(2026, 10, 5), 300m)], Quartal);

        Assert.AreEqual(Zahlungsstand.Uneinheitlich, bild.Stand);
        Assert.IsNull(bild.Zahlungstag);
    }

    [TestMethod]
    public void Teilzahlung_MoreOrTheWrongWay_IsOverpaid()
    {
        Assert.AreEqual(Zahlungsstand.Ueberzahlt, Teilzahlung.Bewerten(400m, [(new DateOnly(2026, 10, 5), 401m)], Quartal).Stand);
        Assert.AreEqual(Zahlungsstand.Ueberzahlt, Teilzahlung.Bewerten(400m, [(new DateOnly(2026, 10, 5), -100m)], Quartal).Stand);
    }

    [TestMethod]
    public void MerkmalVon_IbanThenNameThenReference()
    {
        Assert.AreEqual((BankregelMerkmal.GegenIban, "AT510000000000002025"), Bankregel.MerkmalVon(Buchungstext.Zerlegen("Empfänger: Anna Muster IBAN Empfänger: AT510000000000002025")));
        Assert.AreEqual((BankregelMerkmal.Gegenpartei, "anna muster"), Bankregel.MerkmalVon(Buchungstext.Zerlegen("Empfänger: Anna Muster")));
        Assert.AreEqual((BankregelMerkmal.Text, "kontofuehrung november 2026"), Bankregel.MerkmalVon(Buchungstext.Zerlegen("Zahlungsreferenz: Kontoführung November 2026")));
        Assert.IsNull(Bankregel.MerkmalVon(BankzeileTeile.Leer));
    }

    [TestMethod]
    public void Regel_RecognisesLinesWithTheSameFeatureOnly()
    {
        var regel = Bankregel.FuerKeinenGeschaeftsfall(Guid.NewGuid(), Guid.NewGuid(), BankregelMerkmal.GegenIban, "AT510000000000002025", KeinGeschaeftsfallGrund.Privat, Durch);

        Assert.IsTrue(regel.Passt(Buchungstext.Zerlegen("Empfänger: Anna Muster IBAN Empfänger: AT51 0000 0000 0000 2025")));
        Assert.IsFalse(regel.Passt(Buchungstext.Zerlegen("Empfänger: Anna Muster IBAN Empfänger: AT230000000000009901")));
        Assert.ThrowsExactly<ArgumentException>(() => regel.LerneKeinenGeschaeftsfall(KeinGeschaeftsfallGrund.Rueckbuchung, Durch));
    }

    [TestMethod]
    public void Bankbewegung_StepsOnlyFromOpen_AndBackToOpen()
    {
        var zeile = new Bankzeile(new DateOnly(2026, 10, 2), null, -89.40m, "EUR", "Zahlungsempfänger: Versicherung Muster AG", null, Buchungstext.Zerlegen("Zahlungsempfänger: Versicherung Muster AG"));
        var bewegung = Bankbewegung.Erfassen(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), zeile, new string('a', 64));
        var gegen = Bankbewegung.Erfassen(Guid.NewGuid(), bewegung.MandantId, bewegung.BankkontoId, bewegung.BankimportId, zeile with { Betrag = 89.40m }, new string('b', 64));

        bewegung.KeinGeschaeftsfall(KeinGeschaeftsfallGrund.Privat, "Privat bezahlt", Durch);
        Assert.AreEqual(BankbewegungStand.KeinGeschaeftsfall, bewegung.Stand);
        Assert.AreEqual(Durch.UserId, bewegung.GeklaertVon);
        Assert.ThrowsExactly<RuleViolationException>(() => bewegung.Zuordnen(Durch));

        bewegung.Oeffnen();
        Assert.AreEqual(BankbewegungStand.Offen, bewegung.Stand);
        Assert.IsNull(bewegung.Grund);

        bewegung.AlsRueckbuchung(gegen, Durch);
        Assert.AreEqual(KeinGeschaeftsfallGrund.Rueckbuchung, bewegung.Grund);
        Assert.AreEqual(gegen.Id, bewegung.RueckbuchungZuId);
        Assert.ThrowsExactly<ArgumentException>(() => gegen.AlsRueckbuchung(gegen, Durch));
        Assert.ThrowsExactly<ArgumentException>(() => gegen.KeinGeschaeftsfall(KeinGeschaeftsfallGrund.Rueckbuchung, null, Durch));
    }
}
