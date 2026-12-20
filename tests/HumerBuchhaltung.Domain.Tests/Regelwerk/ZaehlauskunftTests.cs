using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class ZaehlauskunftTests
{
    // A credit note for the electricity of November, dated 30.11.2026 and paid on 12.01.2027 (invented figures).
    private static readonly Vorgangsdaten Gutschrift = new(KategorieKind.Einnahme, D("2026-11-30"), D("2026-11-30"), D("2027-01-12"));

    [TestMethod]
    public void Bestimmen_PaidInTheNextQuarter_CountsByThePayment()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-09-28"), Leistungsdatum = D("2026-09-28"), Zahlungsdatum = D("2026-10-05") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten));

        Assert.AreEqual("2026-Q4", auskunft.UvaZeitraum);
        Assert.AreEqual("4. Quartal 2026", auskunft.UvaBezeichnung);
        Assert.AreEqual(Massgeblich.Zahlungsdatum, auskunft.UvaNach);
        Assert.AreEqual(D("2026-10-05"), auskunft.UvaTag);
        Assert.AreEqual(2026, auskunft.EaJahr);
        Assert.AreEqual(Massgeblich.Zahlungsdatum, auskunft.EaNach);
        Assert.IsTrue(auskunft.BelegdatumWoanders);
        Assert.AreEqual("Belegdatum 28.09.2026, bezahlt 05.10.2026: Maßgeblich ist der Zahlungstag – UVA 4. Quartal 2026, Einnahmen-Ausgaben-Rechnung 2026.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_PaidInTheNextYear_NamesBothDays()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Ist(Gutschrift));

        Assert.AreEqual("2027-Q1", auskunft.UvaZeitraum);
        Assert.AreEqual(2027, auskunft.EaJahr);
        Assert.IsFalse(auskunft.EaJahrZugeordnet);
        Assert.IsNull(auskunft.Jahreswechsel, "Its Kategorie is not regelmäßig wiederkehrend.");
        Assert.AreEqual("Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – UVA 1. Quartal 2027, Einnahmen-Ausgaben-Rechnung 2027.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_PaidInTheSamePeriod_SaysTheDayOfPayment()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Ist(Gutschrift with { Zahlungsdatum = D("2026-12-03") }));

        Assert.IsFalse(auskunft.BelegdatumWoanders);
        Assert.AreEqual("Zählt nach dem Zahlungstag 03.12.2026: UVA 4. Quartal 2026, Einnahmen-Ausgaben-Rechnung 2026.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_Unpaid_CountsOnlyWithThePayment()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Ist(Gutschrift with { Zahlungsdatum = null }));

        Assert.IsNull(auskunft.UvaZeitraum);
        Assert.AreEqual(ZaehltNicht.Unbezahlt, auskunft.UvaNicht);
        Assert.IsNull(auskunft.UvaNach);
        Assert.IsNull(auskunft.EaJahr);
        Assert.AreEqual(ZaehltNicht.Unbezahlt, auskunft.EaNicht);
        Assert.AreEqual("Noch unbezahlt: zählt erst mit der Zahlung, in dem Zeitraum, in dem sie bezahlt wird.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_AusgabePaidBeforeItsInvoice_UvaByTheInvoiceYearByThePayment()
    {
        // An annual fee paid in advance on 20.12.2026, invoice dated 08.01.2027: Vorsteuer needs the invoice, the year the payment.
        var daten = new Vorgangsdaten(KategorieKind.Ausgabe, D("2027-01-08"), null, D("2026-12-20"));

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten));

        Assert.AreEqual(Massgeblich.Belegdatum, auskunft.UvaNach);
        Assert.AreEqual("2027-Q1", auskunft.UvaZeitraum);
        Assert.AreEqual(2026, auskunft.EaJahr);
        Assert.AreEqual("UVA 1. Quartal 2027 nach dem Belegdatum 08.01.2027, Einnahmen-Ausgaben-Rechnung 2026 nach dem Zahlungstag 20.12.2026.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_Kleinunternehmer_OnlyTheEinnahmenAusgabenRechnung()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(Gutschrift, uva: null));

        Assert.IsNull(auskunft.UvaZeitraum);
        Assert.AreEqual(ZaehltNicht.KeineUva, auskunft.UvaNicht);
        Assert.AreEqual(2027, auskunft.EaJahr);
        Assert.IsTrue(auskunft.BelegdatumWoanders);
        Assert.AreEqual("Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – Einnahmen-Ausgaben-Rechnung 2027.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_KleinunternehmerUnpaid_SaysTheYearOfPayment()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(Gutschrift with { Zahlungsdatum = null }, uva: null));

        Assert.AreEqual("Noch unbezahlt: zählt in der Einnahmen-Ausgaben-Rechnung erst im Jahr, in dem sie bezahlt wird.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_WithoutGewinnermittlung_OnlyTheUva()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(Gutschrift, UvaZeitraum.Quartal, gewinnermittlung: false));

        Assert.AreEqual(ZaehltNicht.KeineGewinnermittlung, auskunft.EaNicht);
        Assert.IsNull(auskunft.EaJahr);
        Assert.AreEqual("Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – UVA 1. Quartal 2027.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_Privatperson_SaysNothing()
    {
        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(Gutschrift, uva: null, gewinnermittlung: false));

        Assert.AreEqual(ZaehltNicht.KeineUva, auskunft.UvaNicht);
        Assert.AreEqual(ZaehltNicht.KeineGewinnermittlung, auskunft.EaNicht);
        Assert.IsNull(auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_NoKennzahl_SaysSo()
    {
        var daten = new Vorgangsdaten(KategorieKind.Ausgabe, D("2026-05-04"), null, D("2026-05-04"));

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { OhneKennzahl = true });

        Assert.AreEqual(ZaehltNicht.KeineKennzahl, auskunft.UvaNicht);
        Assert.AreEqual("Zählt nach dem Zahlungstag 04.05.2026: Einnahmen-Ausgaben-Rechnung 2026; in der UVA zählt sie nicht, weil sie keine Kennzahl berührt.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_Sollbesteuerung_UvaByTheServiceYearByThePayment()
    {
        var daten = new Vorgangsdaten(KategorieKind.Einnahme, D("2026-11-20"), D("2026-11-15"), D("2027-01-12"));

        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(daten, UvaZeitraum.Quartal, versteuerungsart: Versteuerungsart.Sollbesteuerung));

        Assert.AreEqual(Massgeblich.Leistungsdatum, auskunft.UvaNach);
        Assert.AreEqual("2026-Q4", auskunft.UvaZeitraum);
        Assert.AreEqual(2027, auskunft.EaJahr);
        Assert.AreEqual("UVA 4. Quartal 2026 nach dem Leistungsdatum 15.11.2026, Einnahmen-Ausgaben-Rechnung 2027 nach dem Zahlungstag 12.01.2027.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_SollbesteuerungUnpaid_UvaCountsAlready()
    {
        var daten = new Vorgangsdaten(KategorieKind.Einnahme, D("2026-11-20"), D("2026-11-15"), null);

        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(daten, UvaZeitraum.Quartal, versteuerungsart: Versteuerungsart.Sollbesteuerung));

        Assert.AreEqual("2026-Q4", auskunft.UvaZeitraum);
        Assert.AreEqual(ZaehltNicht.Unbezahlt, auskunft.EaNicht);
        Assert.AreEqual("Zählt nach dem Leistungsdatum 15.11.2026: UVA 4. Quartal 2026; in der Einnahmen-Ausgaben-Rechnung zählt sie erst mit der Zahlung.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_SollbesteuerungInvoicedLate_DecidedByTheDeadline()
    {
        // Service in October, invoice only on 10.12.: at the latest the end of the following month counts.
        var daten = new Vorgangsdaten(KategorieKind.Einnahme, D("2026-12-10"), D("2026-10-20"), null);

        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(daten, UvaZeitraum.Monat, versteuerungsart: Versteuerungsart.Sollbesteuerung));

        Assert.AreEqual(Massgeblich.Frist, auskunft.UvaNach);
        Assert.AreEqual(D("2026-11-30"), auskunft.UvaTag);
        Assert.AreEqual("November 2026", auskunft.UvaBezeichnung);
    }

    [TestMethod]
    public void Bestimmen_RecurringPaidShortlyAfterTheTurnOfTheYear_MayCountInTheYearBefore()
    {
        // The December electricity, credit note 31.12.2026, paid 12.01.2027, its Kategorie regelmäßig wiederkehrend.
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true });

        Assert.AreEqual(2027, auskunft.EaJahr);
        Assert.AreEqual(new ZaehltJahreswechsel(
            2027,
            2026,
            JahreswechselEntscheidung.Offen,
            "Regelmäßig wiederkehrende Zahlung kurz nach dem Jahreswechsel: Sie kann in der Einnahmen-Ausgaben-Rechnung 2026 zählen; ohne Entscheidung zählt sie 2027. Für die UVA bleibt der Zahlungstag maßgeblich."), auskunft.Jahreswechsel);
    }

    [TestMethod]
    public void Bestimmen_RecurringAssigned_CountsInTheYearItBelongsTo()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true, ZugeordnetesJahr = 2026 });

        Assert.AreEqual(2026, auskunft.EaJahr);
        Assert.IsTrue(auskunft.EaJahrZugeordnet);
        Assert.AreEqual(Massgeblich.Zuordnung, auskunft.EaNach);
        Assert.AreEqual("2027-Q1", auskunft.UvaZeitraum, "The UVA keeps the day of payment.");
        Assert.AreEqual(JahreswechselEntscheidung.Zugeordnet, auskunft.Jahreswechsel!.Entscheidung);
        Assert.AreEqual("UVA 1. Quartal 2027 nach dem Zahlungstag 12.01.2027, Einnahmen-Ausgaben-Rechnung 2026 durch die Zuordnung zum Jahreswechsel.", auskunft.Satz);
    }

    [TestMethod]
    public void Bestimmen_RecurringPaidShortlyBeforeTheTurnOfTheYear_MayCountInTheYearAfter()
    {
        // The rent for January 2027, paid on 20.12.2026.
        var daten = new Vorgangsdaten(KategorieKind.Ausgabe, D("2026-12-15"), D("2027-01-31"), D("2026-12-20"));

        var auskunft = Zaehlauskunft.Bestimmen(Grundlagen(daten, uva: null) with { AlleWiederkehrend = true });

        Assert.AreEqual(2026, auskunft.Jahreswechsel!.Zahlungsjahr);
        Assert.AreEqual(2027, auskunft.Jahreswechsel.Zieljahr);
        Assert.AreEqual("Regelmäßig wiederkehrende Zahlung kurz vor dem Jahreswechsel: Sie kann in der Einnahmen-Ausgaben-Rechnung 2027 zählen; ohne Entscheidung zählt sie 2026.", auskunft.Jahreswechsel.Satz);
    }

    [TestMethod]
    public void Bestimmen_RecurringPaidOnTheSixteenthDay_NoTurnOfTheYear()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31"), Zahlungsdatum = D("2027-01-16") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true });

        Assert.IsNull(auskunft.Jahreswechsel);
        Assert.AreEqual(2027, auskunft.EaJahr);
    }

    [TestMethod]
    public void Bestimmen_NotRecurring_NoTurnOfTheYear()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        Assert.IsNull(Zaehlauskunft.Bestimmen(Ist(daten)).Jahreswechsel);
    }

    [TestMethod]
    public void Bestimmen_KeptConsciously_SaysSo()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true, BewusstImZahlungsjahr = true });

        Assert.AreEqual(JahreswechselEntscheidung.ImZahlungsjahr, auskunft.Jahreswechsel!.Entscheidung);
        Assert.AreEqual(2027, auskunft.EaJahr);
    }

    [TestMethod]
    public void Bestimmen_ClosedYear_OffersNoAssignment()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true, JahrEntscheidbar = jahr => jahr != 2026 });

        Assert.IsNull(auskunft.Jahreswechsel);
    }

    [TestMethod]
    public void Bestimmen_Storno_NeverAssigned()
    {
        var daten = Gutschrift with { Belegdatum = D("2026-12-31"), Leistungsdatum = D("2026-12-31") };

        var auskunft = Zaehlauskunft.Bestimmen(Ist(daten) with { AlleWiederkehrend = true, ZugeordnetesJahr = 2026, Storno = true });

        Assert.IsNull(auskunft.Jahreswechsel);
        Assert.AreEqual(2027, auskunft.EaJahr);
    }

    [TestMethod]
    public void UmsatzsteuerTag_SameDayForPaymentAndInvoice_ThePaymentDecides()
    {
        var tag = Periodenzuordnung.UmsatzsteuerTag(Versteuerungsart.Istbesteuerung, new Vorgangsdaten(KategorieKind.Ausgabe, D("2026-03-02"), null, D("2026-03-02")));

        Assert.AreEqual(new MassgeblicherTag(D("2026-03-02"), Massgeblich.Zahlungsdatum), tag);
    }

    [TestMethod]
    public void UmsatzsteuerTag_Erwerb_DecidedByTheDeadline()
    {
        // Acquisition on 03.02.2027, invoice only on 01.04.2027: the 15th of the following month.
        var daten = new Vorgangsdaten(KategorieKind.Ausgabe, D("2027-04-01"), D("2027-02-03"), D("2027-04-10"), InnergemeinschaftlicherErwerb: true);

        Assert.AreEqual(new MassgeblicherTag(D("2027-03-15"), Massgeblich.Frist), Periodenzuordnung.UmsatzsteuerTag(Versteuerungsart.Istbesteuerung, daten));
    }

    private static ZaehlGrundlagen Ist(Vorgangsdaten daten) => Grundlagen(daten, UvaZeitraum.Quartal);

    private static ZaehlGrundlagen Grundlagen(Vorgangsdaten daten, UvaZeitraum? uva, bool gewinnermittlung = true, Versteuerungsart versteuerungsart = Versteuerungsart.Istbesteuerung) =>
        new(versteuerungsart, daten, day => uva is { } art ? Voranmeldungszeitraum.Containing(day, art) : null, _ => gewinnermittlung);

    private static DateOnly D(string value) => DateOnly.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
