using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Sozialversicherung;

namespace HumerBuchhaltung.Infrastructure.Tests.Start;

/// <summary>The order in which the start page suggests the next step, as accepted in the prototype.</summary>
[TestClass]
public sealed class NaechsterSchrittRegelTests
{
    private static Frist UvaFrist(int tageBis) => new(FristArt.Uva, "UVA 4. Quartal 2026", new DateOnly(2027, 2, 15), tageBis, 2026, "2026-Q4");

    [TestMethod]
    public void Bestimme_EingangComesFirst_ThenBelege_WhateverElseIsOpen()
    {
        Assert.AreEqual(NaechsterSchritt.Eingang, NaechsterSchrittRegel.Bestimme(1, 3, UvaFrist(-5), 2, 4));
        Assert.AreEqual(NaechsterSchritt.Belege, NaechsterSchrittRegel.Bestimme(0, 3, UvaFrist(-5), 2, 4));
    }

    [TestMethod]
    public void Bestimme_ADeadlineWithinFourteenDaysOrPassed_GoesAheadOfMissingBuchungen()
    {
        Assert.AreEqual(NaechsterSchritt.Frist, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(14), 2, 4));
        Assert.AreEqual(NaechsterSchritt.Frist, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(0), 2, 4));
        Assert.AreEqual(NaechsterSchritt.Frist, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(-30), 0, 0));
        Assert.AreEqual(NaechsterSchritt.Fehlend, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(15), 2, 4), "Fifteen days is not close yet.");
    }

    [TestMethod]
    public void Bestimme_WithoutMissingBuchungen_SuggestsTheBelegeToHandIn_AndOtherwiseNothing()
    {
        Assert.AreEqual(NaechsterSchritt.OhneBeleg, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(77), 0, 1));
        Assert.AreEqual(NaechsterSchritt.Erledigt, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(77), 0, 0));
        Assert.AreEqual(NaechsterSchritt.Erledigt, NaechsterSchrittRegel.Bestimme(0, 0, null, 0, 0), "A Mandant without UVA has no deadline.");
    }

    [TestMethod]
    public void Bestimme_ForInvoices_TheExceededLimitThenOverdueThenOrdersThenDrafts_AfterEingangBelegeAndACloseDeadline()
    {
        Assert.AreEqual(NaechsterSchritt.Belege, NaechsterSchrittRegel.Bestimme(0, 1, null, 0, 0, ueberfaellig: 1, abrechnen: 2, entwuerfe: 1, grenzeUeberschritten: true));
        Assert.AreEqual(NaechsterSchritt.Frist, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(3), 0, 0, ueberfaellig: 1, abrechnen: 2, entwuerfe: 1, grenzeUeberschritten: true));
        Assert.AreEqual(NaechsterSchritt.Kleinunternehmer, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, ueberfaellig: 1, abrechnen: 2, entwuerfe: 1, grenzeUeberschritten: true));
        Assert.AreEqual(NaechsterSchritt.Ueberfaellig, NaechsterSchrittRegel.Bestimme(0, 0, UvaFrist(40), 1, 1, ueberfaellig: 1, abrechnen: 2, entwuerfe: 1));
        Assert.AreEqual(NaechsterSchritt.Abrechnen, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, abrechnen: 2, entwuerfe: 1));
        Assert.AreEqual(NaechsterSchritt.Entwurf, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, entwuerfe: 1));
        Assert.AreEqual(NaechsterSchritt.Fehlend, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1), "Without invoices the order stays as it was.");
    }

    [TestMethod]
    public void Bestimme_TheGsvgLimit_ExceededBesideTheKleinunternehmerLimit_NearAfterTheDrafts()
    {
        Assert.AreEqual(NaechsterSchritt.Kleinunternehmer, NaechsterSchrittRegel.Bestimme(0, 0, null, 0, 0, grenzeUeberschritten: true, gsvg: GsvgStufe.Ueberschritten));
        Assert.AreEqual(NaechsterSchritt.Sozialversicherung, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, ueberfaellig: 1, abrechnen: 2, entwuerfe: 1, gsvg: GsvgStufe.Ueberschritten), "A report within a month comes before the invoices.");
        Assert.AreEqual(NaechsterSchritt.Entwurf, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, entwuerfe: 1, gsvg: GsvgStufe.NaehertSich));
        Assert.AreEqual(NaechsterSchritt.Sozialversicherung, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, gsvg: GsvgStufe.NaehertSich), "Near the limit: before missing Buchungen.");
        Assert.AreEqual(NaechsterSchritt.Fehlend, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, gsvg: GsvgStufe.ImRahmen));
    }

    [TestMethod]
    public void Bestimme_TheVeranlagungOfTheYearBefore_LikeADeadlineWhenClose_OtherwiseBeforeMissingBuchungen()
    {
        var bald = new VeranlagungOffen(VeranlagungOffenArt.Offen, 2025, "Veranlagung 2025 offen", new DateOnly(2026, 6, 30), 10);
        var spaeter = new VeranlagungOffen(VeranlagungOffenArt.Offen, 2025, "Veranlagung 2025 offen", new DateOnly(2030, 12, 31), 1_489);
        var lohnzettel = new VeranlagungOffen(VeranlagungOffenArt.LohnzettelFehlt, 2025, "Lohnzettel 2025 fehlt", null, null);

        Assert.AreEqual(NaechsterSchritt.Belege, NaechsterSchrittRegel.Bestimme(0, 1, null, 1, 1, veranlagung: bald));
        Assert.AreEqual(NaechsterSchritt.Veranlagung, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, entwuerfe: 1, veranlagung: bald), "A close deadline comes before the invoices.");
        Assert.AreEqual(NaechsterSchritt.Entwurf, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, entwuerfe: 1, veranlagung: spaeter));
        Assert.AreEqual(NaechsterSchritt.Veranlagung, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1, veranlagung: spaeter));
        Assert.AreEqual(NaechsterSchritt.Veranlagung, NaechsterSchrittRegel.Bestimme(0, 0, null, 0, 1, veranlagung: lohnzettel));
        Assert.AreEqual(NaechsterSchritt.Fehlend, NaechsterSchrittRegel.Bestimme(0, 0, null, 1, 1), "Without anything open the order stays as it was.");
    }
}
