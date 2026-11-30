using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class PeriodenzuordnungTests
{
    // December electricity: service until 31.12.2025, credit note 10.01.2026, paid 14.01.2026.
    private static readonly Vorgangsdaten StromDezember = new(KategorieKind.Einnahme, D("2026-01-10"), D("2025-12-31"), D("2026-01-14"));

    [TestMethod]
    public void UmsatzsteuerStichtag_Istbesteuerung_Einnahme_CountsOnTheDayOfPayment()
    {
        var stichtag = Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Istbesteuerung, StromDezember);

        Assert.AreEqual(D("2026-01-14"), stichtag);
        Assert.AreEqual("2026-Q1", Voranmeldungszeitraum.Containing(stichtag!.Value, UvaZeitraum.Quartal).Kennung);
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Istbesteuerung_Unpaid_BelongsToNoPeriodYet()
    {
        var unpaid = StromDezember with { Zahlungsdatum = null };

        Assert.IsNull(Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Istbesteuerung, unpaid));
        Assert.IsNull(Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Istbesteuerung, unpaid with { Kind = KategorieKind.Ausgabe }));
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Sollbesteuerung_InvoiceAfterTheMonth_MovesOneMonth()
    {
        // Service in December, invoice only in January: the tax arises one month later.
        var stichtag = Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, StromDezember);

        Assert.AreEqual(D("2026-01-10"), stichtag);
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Sollbesteuerung_InvoiceWithinTheMonth_CountsInTheMonthOfService()
    {
        var invoicedInDecember = StromDezember with { Belegdatum = D("2025-12-31") };

        var stichtag = Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, invoicedInDecember);

        Assert.AreEqual(D("2025-12-31"), stichtag);
        Assert.AreEqual("2025-Q4", Voranmeldungszeitraum.Containing(stichtag!.Value, UvaZeitraum.Quartal).Kennung);
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Sollbesteuerung_InvoiceMuchLater_MovesAtMostOneMonth()
    {
        var invoicedInMarch = StromDezember with { Belegdatum = D("2026-03-05") };

        Assert.AreEqual(D("2026-01-31"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, invoicedInMarch));
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Sollbesteuerung_WithoutLeistungsdatum_TakesTheBelegdatum()
    {
        var withoutService = new Vorgangsdaten(KategorieKind.Einnahme, D("2025-12-20"), null, null);

        Assert.AreEqual(D("2025-12-20"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, withoutService));
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Istbesteuerung_Ausgabe_CountsOnTheDayOfPayment()
    {
        var invoice = new Vorgangsdaten(KategorieKind.Ausgabe, D("2025-12-20"), D("2025-12-15"), D("2026-01-05"));

        Assert.AreEqual(D("2026-01-05"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Istbesteuerung, invoice));
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Istbesteuerung_AusgabePaidBeforeTheInvoice_CountsWhenTheInvoiceIsThere()
    {
        var prepaid = new Vorgangsdaten(KategorieKind.Ausgabe, D("2026-01-08"), D("2026-01-08"), D("2025-12-29"));

        Assert.AreEqual(D("2026-01-08"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Istbesteuerung, prepaid));
    }

    [TestMethod]
    public void UmsatzsteuerStichtag_Sollbesteuerung_Ausgabe_CountsWhenServiceAndInvoiceAreThere()
    {
        var invoice = new Vorgangsdaten(KategorieKind.Ausgabe, D("2026-01-03"), D("2025-12-15"), D("2026-02-01"));

        Assert.AreEqual(D("2026-01-03"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, invoice));
        Assert.AreEqual(D("2025-12-31"), Periodenzuordnung.UmsatzsteuerStichtag(Versteuerungsart.Sollbesteuerung, invoice with { Belegdatum = D("2025-12-31") }));
    }

    [TestMethod]
    public void EinnahmenAusgabenJahr_WithoutAssignment_CountsInTheYearOfPayment()
    {
        // Arrange: a payment two weeks after the turn of the year for a December service, nobody assigned it.
        // Act and Assert: the payment year counts; the application never applies the 15-day rule by itself.
        Assert.AreEqual(2026, Periodenzuordnung.EinnahmenAusgabenJahr(D("2026-01-14"), zugeordnetesJahr: null, D("2025-12-31")));
        Assert.AreEqual(2025, Periodenzuordnung.EinnahmenAusgabenJahr(D("2025-12-30"), zugeordnetesJahr: null, D("2026-01-31")));
    }

    [TestMethod]
    public void EinnahmenAusgabenJahr_Unpaid_BelongsToNoYearYet()
    {
        Assert.IsNull(Periodenzuordnung.EinnahmenAusgabenJahr(null, zugeordnetesJahr: 2025, D("2025-12-31")));
    }

    [TestMethod]
    public void EinnahmenAusgabenJahr_AssignedToTheYearItBelongsTo_CountsThere()
    {
        Assert.AreEqual(2025, Periodenzuordnung.EinnahmenAusgabenJahr(D("2026-01-15"), zugeordnetesJahr: 2025, D("2025-12-31")));
        Assert.AreEqual(2026, Periodenzuordnung.EinnahmenAusgabenJahr(D("2025-12-17"), zugeordnetesJahr: 2026, D("2026-01-31")));
    }

    [TestMethod]
    public void EinnahmenAusgabenJahr_AssignmentTheDatesNoLongerAllow_CountsInTheYearOfPayment()
    {
        // Paid on 16 January: outside the 15 days, the stored assignment does not count.
        Assert.AreEqual(2026, Periodenzuordnung.EinnahmenAusgabenJahr(D("2026-01-16"), zugeordnetesJahr: 2025, D("2025-12-31")));
    }

    [TestMethod]
    [DataRow("2026-01-01", 2025)]
    [DataRow("2026-01-15", 2025)]
    [DataRow("2026-01-16", null)]
    [DataRow("2026-02-01", null)]
    public void JahreswechselJahr_PaidShortlyAfterTheYear_IsTheYearOfTheLeistung(string paid, int? expected)
    {
        Assert.AreEqual(expected, Periodenzuordnung.JahreswechselJahr(D(paid), D("2025-12-31")));
    }

    [TestMethod]
    [DataRow("2025-12-17", 2026)]
    [DataRow("2025-12-31", 2026)]
    [DataRow("2025-12-16", null)]
    public void JahreswechselJahr_PaidShortlyBeforeTheYear_IsTheYearOfTheLeistung(string paid, int? expected)
    {
        Assert.AreEqual(expected, Periodenzuordnung.JahreswechselJahr(D(paid), D("2026-01-31")));
    }

    [TestMethod]
    public void JahreswechselJahr_SameYearTwoYearsApartOrWithoutLeistung_IsNone()
    {
        Assert.IsNull(Periodenzuordnung.JahreswechselJahr(D("2026-01-05"), D("2026-01-02")));
        Assert.IsNull(Periodenzuordnung.JahreswechselJahr(D("2026-01-05"), D("2024-12-31")));
        Assert.IsNull(Periodenzuordnung.JahreswechselJahr(D("2026-01-05"), null));
        Assert.IsNull(Periodenzuordnung.JahreswechselJahr(null, D("2025-12-31")));
    }
    [TestMethod]
    [DataRow(Versteuerungsart.Istbesteuerung)]
    [DataRow(Versteuerungsart.Sollbesteuerung)]
    public void UmsatzsteuerStichtag_Erwerb_IsTheInvoice_AtTheLatestThe15thOfTheMonthAfter_WhateverThePayment(Versteuerungsart art)
    {
        Vorgangsdaten Erwerb(string beleg, string? leistung, string? zahlung) =>
            new(KategorieKind.Ausgabe, D(beleg), leistung is null ? null : D(leistung), zahlung is null ? null : D(zahlung), InnergemeinschaftlicherErwerb: true);

        Assert.AreEqual(D("2026-10-19"), Periodenzuordnung.UmsatzsteuerStichtag(art, Erwerb("2026-10-19", "2026-10-16", "2026-11-03")));
        Assert.AreEqual(D("2026-11-15"), Periodenzuordnung.UmsatzsteuerStichtag(art, Erwerb("2026-12-20", "2026-10-16", null)), "Invoice late: the 15th of the month after the acquisition.");
        Assert.AreEqual(D("2026-09-30"), Periodenzuordnung.UmsatzsteuerStichtag(art, Erwerb("2026-09-30", null, null)), "Without Leistungsdatum and unpaid: the invoice.");
    }
    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
