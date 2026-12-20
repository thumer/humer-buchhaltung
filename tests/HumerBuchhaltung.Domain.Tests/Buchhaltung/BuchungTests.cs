using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class BuchungTests
{
    private static readonly Guid Mandant = Guid.NewGuid();
    private static readonly Guid Partner = Guid.NewGuid();
    private static readonly Guid Kategorie = Guid.NewGuid();
    private static readonly Guid Meldung = Guid.NewGuid();
    private static readonly Confirmation ByAnna = new(Guid.NewGuid(), new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero));
    private static readonly Confirmation ByBernd = new(Guid.NewGuid(), new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero));

    /// <summary>A fictitious invoice for maintenance with two tax rates.</summary>
    private static BuchungData Wartung(params BuchungPositionData[] positionen) =>
        new(
            BuchungArt.Ausgabe,
            Partner,
            " WR-2026-117 ",
            new DateOnly(2026, 10, 14),
            new DateOnly(2026, 10, 10),
            null,
            Zahlungsweg.Bank,
            null,
            null,
            positionen.Length > 0 ? positionen : [Line(250.00m, 50.00m, 300.00m), Line(40.00m, 4.00m, 44.00m, "VSt10")]);

    private static BuchungPositionData Line(decimal netto, decimal ust, decimal brutto, string code = "VSt20") =>
        new("Wartung Wechselrichter", Kategorie, code, netto, ust, brutto, null);

    private static FieldErrorCode[] Codes(IReadOnlyList<FieldError> errors, string field) =>
        [.. errors.Where(error => error.Field == field).Select(error => error.Code)];

    private static Buchung Recorded() => Buchung.Record(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Manuell, ByAnna);

    private static Buchung Reported()
    {
        var buchung = Recorded();
        buchung.MarkGemeldet(Meldung);
        return buchung;
    }

    [TestMethod]
    public void Validate_CompleteBuchung_HasNoErrors()
    {
        Assert.IsEmpty(Buchung.Validate(Wartung()));
    }

    [TestMethod]
    public void Validate_NettoAndUmsatzsteuerNotAddingUpToBrutto_IsRefusedForThatPosition()
    {
        var errors = Buchung.Validate(Wartung(Line(100.00m, 20.00m, 120.00m), Line(250.00m, 50.00m, 300.01m)));

        Assert.IsEmpty(Codes(errors, "positionen.0.brutto"));
        CollectionAssert.AreEqual(new[] { FieldErrorCode.AmountsDoNotAddUp }, Codes(errors, "positionen.1.brutto"));
    }

    [TestMethod]
    public void Validate_AmountWithMoreThanTwoDecimals_IsRefused()
    {
        var errors = Buchung.Validate(Wartung(Line(100.004m, 20.00m, 120.004m)));

        CollectionAssert.Contains(Codes(errors, "positionen.0.netto"), FieldErrorCode.NotWholeCents);
        CollectionAssert.Contains(Codes(errors, "positionen.0.brutto"), FieldErrorCode.NotWholeCents);
    }

    [TestMethod]
    public void Validate_WithoutPositions_IsRefused()
    {
        var errors = Buchung.Validate(Wartung() with { Positionen = [] });

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Required }, Codes(errors, "positionen"));
    }

    [TestMethod]
    public void Validate_MissingPartnerBelegnummerDateAndZahlungsweg_AreEachNamed()
    {
        var errors = Buchung.Validate(new BuchungData(null, null, " ", null, null, null, null, null, null, [Line(1m, 0m, 1m)]));

        CollectionAssert.AreEquivalent(
            new[] { "art", "geschaeftspartnerId", "belegnummer", "belegdatum", "zahlungsweg" },
            errors.Select(error => error.Field).ToArray());
    }

    [TestMethod]
    [DataRow("USt 20", DisplayName = "blank")]
    [DataRow("VSt20-neu", DisplayName = "hyphen")]
    [DataRow("SteuerschluesselZuLang", DisplayName = "too long")]
    public void Validate_SteuerschluesselOfAnotherShape_IsRefused(string code)
    {
        var errors = Buchung.Validate(Wartung(Line(10m, 2m, 12m, code)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidValue }, Codes(errors, "positionen.0.steuerschluessel"));
    }

    [TestMethod]
    [DataRow("-1")]
    [DataRow("100.01")]
    [DataRow("33.333")]
    public void Validate_PrivatanteilOutsideZeroToHundred_IsRefused(string percent)
    {
        var errors = Buchung.Validate(Wartung(Line(10m, 2m, 12m) with { PrivatanteilProzent = decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture) }));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.OutOfRange }, Codes(errors, "positionen.0.privatanteilProzent"));
    }

    [TestMethod]
    public void References_NamePartnerAndEveryKategorie()
    {
        var references = Buchung.References(Wartung());

        CollectionAssert.AreEqual(
            new[] { "geschaeftspartnerId", "positionen.0.kategorieId", "positionen.1.kategorieId" },
            references.Select(reference => reference.Field).ToArray());
    }

    [TestMethod]
    public void Record_InvalidInput_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            Buchung.Record(Guid.NewGuid(), Mandant, Wartung(Line(100m, 20m, 121m)), Herkunft.Manuell, ByAnna));
        Assert.ThrowsExactly<ArgumentException>(() =>
            Buchung.Record(Guid.NewGuid(), Mandant, Wartung() with { Positionen = [] }, Herkunft.Manuell, ByAnna));
    }

    [TestMethod]
    public void Record_IsGeprueft_AndNamesWhoConfirmedItAndWhen()
    {
        var buchung = Recorded();

        Assert.AreEqual(BuchungStatus.Geprueft, buchung.Status);
        Assert.AreEqual(ByAnna.UserId, buchung.ConfirmedBy);
        Assert.AreEqual(ByAnna.At, buchung.ConfirmedAt);
        Assert.AreEqual("WR-2026-117", buchung.Belegnummer);
        CollectionAssert.AreEqual(new[] { 1, 2 }, buchung.Positionen.Select(position => position.Nr).ToArray());
    }

    [TestMethod]
    public void Record_WithoutAPerson_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            Buchung.Record(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Manuell, new Confirmation(Guid.Empty, ByAnna.At)));
    }

    [TestMethod]
    public void Propose_IsAVorschlag_WithoutConfirmation_UntilAPersonConfirmsIt()
    {
        var buchung = Buchung.Propose(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Email, "Postfach-Import", ByAnna.At);
        Assert.AreEqual(BuchungStatus.Vorschlag, buchung.Status);
        Assert.IsNull(buchung.ConfirmedBy);

        buchung.Confirm(ByBernd);

        Assert.AreEqual(BuchungStatus.Geprueft, buchung.Status);
        Assert.AreEqual(ByBernd.UserId, buchung.ConfirmedBy);
        Assert.AreEqual("Postfach-Import", buchung.Urheber);
    }

    [TestMethod]
    public void Confirm_AConfirmedBuchung_IsRefused()
    {
        var buchung = Recorded();

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => buchung.Confirm(ByBernd));

        Assert.AreEqual(RuleViolation.InvalidStatusTransition, refused.Violation);
        Assert.AreEqual(ByAnna.UserId, buchung.ConfirmedBy);
    }

    [TestMethod]
    public void ChangeVorschlag_OnAConfirmedBuchung_IsRefused()
    {
        var buchung = Recorded();

        Assert.ThrowsExactly<RuleViolationException>(() => buchung.ChangeVorschlag(Wartung(Line(1m, 0.2m, 1.2m))));
    }

    [TestMethod]
    public void Change_ChangesLinesInPlace_ConfirmsAgain_AndRaisesTheVersion()
    {
        var buchung = Recorded();
        var version = buchung.Version;

        buchung.Change(Wartung(Line(300.00m, 60.00m, 360.00m)), ByBernd);

        var line = buchung.Positionen.Single();
        Assert.AreEqual(1, line.Nr);
        Assert.AreEqual(360.00m, line.Brutto);
        Assert.AreEqual(ByBernd.UserId, buchung.ConfirmedBy);
        Assert.IsGreaterThan(version, buchung.Version);
    }

    [TestMethod]
    public void Change_ReportedBuchung_IsAllowed_StaysReported_AndKnowsItDiffersFromItsReport()
    {
        // Arrange: reported with what the report read of it.
        var buchung = Recorded();
        var gelesen = new string('a', Buchung.GemeldetStandLength);
        buchung.MarkGemeldet(Meldung, gelesen);

        // Act
        buchung.Change(Wartung(Line(1m, 0.2m, 1.2m)), ByBernd);

        // Assert: changed, still reported with the same report; it differs once what the UVA reads of it differs.
        Assert.AreEqual(BuchungStatus.Gemeldet, buchung.Status);
        Assert.AreEqual(Meldung, buchung.MeldungId);
        Assert.AreEqual(1.2m, buchung.Positionen.Single().Brutto);
        Assert.IsFalse(buchung.WeichtVonMeldungAb(gelesen, null));
        Assert.IsTrue(buchung.WeichtVonMeldungAb(new string('b', Buchung.GemeldetStandLength), null));
    }

    [TestMethod]
    public void WeichtVonMeldungAb_ReportedBeforeFingerprints_GoesByAConfirmationAfterTheReport()
    {
        var buchung = Reported();
        var gemeldetUm = ByAnna.At.AddHours(1);

        var vorher = buchung.WeichtVonMeldungAb("egal", gemeldetUm);
        buchung.Change(Wartung(Line(1m, 0.2m, 1.2m)), ByBernd);

        Assert.IsFalse(vorher, "Confirmed before the report: as reported.");
        Assert.IsTrue(buchung.WeichtVonMeldungAb("egal", gemeldetUm), "Confirmed again after the report.");
        Assert.IsFalse(Recorded().WeichtVonMeldungAb("egal", gemeldetUm), "Not reported: nothing to differ from.");
    }

    [TestMethod]
    public void Change_FestgeschriebeneBuchung_IsRefused()
    {
        var buchung = Reported();
        buchung.Festschreiben();

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => buchung.Change(Wartung(), ByBernd));

        Assert.AreEqual(RuleViolation.BuchungLocked, refused.Violation);
    }

    [TestMethod]
    public void EnsureDeletable_ReportedBuchung_IsAllowed_FestgeschriebeneIsRefused()
    {
        var festgeschrieben = Reported();
        festgeschrieben.Festschreiben();

        Recorded().EnsureDeletable();
        Reported().EnsureDeletable();
        var refused = Assert.ThrowsExactly<RuleViolationException>(festgeschrieben.EnsureDeletable);

        Assert.AreEqual(RuleViolation.BuchungLocked, refused.Violation);
    }

    [TestMethod]
    public void MarkGemeldet_Vorschlag_IsRefused()
    {
        var buchung = Buchung.Propose(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Upload, null, ByAnna.At);

        Assert.ThrowsExactly<RuleViolationException>(() => buchung.MarkGemeldet(Meldung));
        Assert.IsNull(buchung.MeldungId);
    }

    [TestMethod]
    public void MarkGemeldet_Again_MovesToTheLaterReport_WithWhatItRead_AndTheSameReportChangesNothing()
    {
        var buchung = Reported();
        var berichtigung = Guid.NewGuid();
        var stand = new string('c', Buchung.GemeldetStandLength);

        buchung.MarkGemeldet(berichtigung, stand);
        var version = buchung.Version;
        buchung.MarkGemeldet(berichtigung, stand);

        Assert.AreEqual(berichtigung, buchung.MeldungId);
        Assert.AreEqual(stand, buchung.GemeldetStand);
        Assert.AreEqual(version, buchung.Version, "The same report again changes nothing.");
        Assert.ThrowsExactly<ArgumentException>(() => buchung.MarkGemeldet(berichtigung, "kurz"));
    }

    [TestMethod]
    public void MarkGemeldet_Festgeschrieben_IsRefused()
    {
        var buchung = Reported();
        buchung.Festschreiben();

        Assert.ThrowsExactly<RuleViolationException>(() => buchung.MarkGemeldet(Guid.NewGuid()));
        Assert.AreEqual(Meldung, buchung.MeldungId);
    }

    [TestMethod]
    public void Festschreiben_Vorschlag_IsRefused()
    {
        var buchung = Buchung.Propose(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Upload, null, ByAnna.At);

        Assert.ThrowsExactly<RuleViolationException>(buchung.Festschreiben);
    }

    [TestMethod]
    public void Unconfirm_ReportedBuchung_IsRefused_OpenOneBecomesAVorschlagAgain()
    {
        var open = Recorded();
        open.Unconfirm();

        Assert.AreEqual(BuchungStatus.Vorschlag, open.Status);
        Assert.IsNull(open.ConfirmedBy);
        Assert.ThrowsExactly<RuleViolationException>(() => Reported().Unconfirm());
    }

    [TestMethod]
    public void Storno_NegatesEveryAmount_RefersToTheOriginal_AndLeavesTheReportedOriginalAlone()
    {
        var original = Reported();
        var versionBefore = original.Version;

        var storno = Buchung.Storno(Guid.NewGuid(), original, new DateOnly(2026, 11, 20), null, "Doppelt verrechnet", ByBernd);

        Assert.AreEqual(original.Id, storno.StornoVonId);
        Assert.AreEqual(BuchungStatus.Geprueft, storno.Status);
        Assert.AreEqual(ByBernd.UserId, storno.ConfirmedBy);
        Assert.AreEqual(original.Belegnummer, storno.Belegnummer);
        Assert.AreEqual(new DateOnly(2026, 11, 20), storno.Belegdatum);
        CollectionAssert.AreEqual(original.Positionen.Select(position => -position.Brutto).ToArray(), storno.Positionen.Select(position => position.Brutto).ToArray());
        CollectionAssert.AreEqual(original.Positionen.Select(position => -position.Umsatzsteuer).ToArray(), storno.Positionen.Select(position => position.Umsatzsteuer).ToArray());
        Assert.IsTrue(storno.Positionen.All(position => position.Netto + position.Umsatzsteuer == position.Brutto));
        Assert.AreEqual(BuchungStatus.Gemeldet, original.Status);
        Assert.AreEqual(versionBefore, original.Version);
    }

    [TestMethod]
    public void Storno_OfAStorno_IsRefused()
    {
        var storno = Buchung.Storno(Guid.NewGuid(), Recorded(), new DateOnly(2026, 11, 20), null, null, ByBernd);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => Buchung.Storno(Guid.NewGuid(), storno, new DateOnly(2026, 11, 21), null, null, ByBernd));

        Assert.AreEqual(RuleViolation.StornoOfStorno, refused.Violation);
    }

    [TestMethod]
    public void Storno_OfAVorschlag_IsRefused()
    {
        var vorschlag = Buchung.Propose(Guid.NewGuid(), Mandant, Wartung(), Herkunft.Email, null, ByAnna.At);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => Buchung.Storno(Guid.NewGuid(), vorschlag, new DateOnly(2026, 11, 20), null, null, ByBernd));

        Assert.AreEqual(RuleViolation.StornoOfVorschlag, refused.Violation);
    }

    [TestMethod]
    public void Change_OfAStorno_IsRefused()
    {
        var storno = Buchung.Storno(Guid.NewGuid(), Recorded(), new DateOnly(2026, 11, 20), null, null, ByBernd);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => storno.Change(Wartung(), ByBernd));

        Assert.AreEqual(RuleViolation.StornoNotEditable, refused.Violation);
    }

    [TestMethod]
    public void DisplayLabel_NamesBelegnummerAndDate()
    {
        Assert.AreEqual("WR-2026-117 vom 14.10.2026", Recorded().DisplayLabel);
    }

    /// <summary>A fictitious grid invoice for December 2026, paid on 8 January 2027.</summary>
    private static BuchungData Netzrechnung(DateOnly zahlung) =>
        Wartung(Line(38.90m, 7.78m, 46.68m)) with { Belegdatum = new DateOnly(2027, 1, 3), Leistungsdatum = new DateOnly(2026, 12, 31), Zahlungsdatum = zahlung };

    [TestMethod]
    public void ZuordnenEaJahr_TheYearItsDatesAllow_IsStored_AndTakenBack()
    {
        var buchung = Buchung.Record(Guid.NewGuid(), Mandant, Netzrechnung(new DateOnly(2027, 1, 8)), Herkunft.Manuell, ByAnna);
        var version = buchung.Version;

        buchung.ZuordnenEaJahr(2026);
        Assert.AreEqual(2026, buchung.EaJahr);
        Assert.AreEqual(version + 1, buchung.Version);

        buchung.ZuordnenEaJahr(null);
        Assert.IsNull(buchung.EaJahr);
    }

    [TestMethod]
    public void ZuordnenEaJahr_AYearTheDatesDoNotAllow_IsRefused()
    {
        var spaet = Buchung.Record(Guid.NewGuid(), Mandant, Netzrechnung(new DateOnly(2027, 1, 16)), Herkunft.Manuell, ByAnna);

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => spaet.ZuordnenEaJahr(2026));

        Assert.AreEqual(RuleViolation.JahreswechselNichtMoeglich, refused.Violation);
        Assert.IsNull(spaet.EaJahr);
    }

    [TestMethod]
    public void ZuordnenEaJahr_ReportedBuchung_IsAllowed_FestgeschriebeneIsRefused()
    {
        // The year in the Einnahmen-Ausgaben-Rechnung is no part of the UVA report.
        var buchung = Buchung.Record(Guid.NewGuid(), Mandant, Netzrechnung(new DateOnly(2027, 1, 8)), Herkunft.Manuell, ByAnna);
        buchung.MarkGemeldet(Meldung);

        buchung.ZuordnenEaJahr(2026);
        buchung.Festschreiben();

        Assert.AreEqual(2026, buchung.EaJahr);
        var refused = Assert.ThrowsExactly<RuleViolationException>(() => buchung.ZuordnenEaJahr(null));
        Assert.AreEqual(RuleViolation.BuchungLocked, refused.Violation);
        Assert.AreEqual(2026, buchung.EaJahr);
    }

    [TestMethod]
    public void Change_ToDatesThatNoLongerAllowTheYear_DropsTheAssignment()
    {
        var buchung = Buchung.Record(Guid.NewGuid(), Mandant, Netzrechnung(new DateOnly(2027, 1, 8)), Herkunft.Manuell, ByAnna);
        buchung.ZuordnenEaJahr(2026);

        buchung.Change(Netzrechnung(new DateOnly(2027, 1, 9)), ByBernd, jahreswechselErlaubt: true);
        Assert.AreEqual(2026, buchung.EaJahr, "Still within 15 days and still recurring.");

        buchung.Change(Netzrechnung(new DateOnly(2027, 2, 2)), ByBernd, jahreswechselErlaubt: true);
        Assert.IsNull(buchung.EaJahr, "Paid in February: the year of payment counts again.");
    }

    [TestMethod]
    public void Record_VorsteuerNachgeholt_OnlyForAnAusgabe_FromTheFirstDayOfAPeriod()
    {
        var bezahlt = Wartung() with { Zahlungsdatum = new DateOnly(2026, 6, 20), Belegdatum = new DateOnly(2026, 6, 14), Leistungsdatum = null };

        var nachgeholt = Buchung.Record(Guid.NewGuid(), Mandant, bezahlt, Herkunft.Manuell, ByAnna, vorsteuerNachgeholtAb: new DateOnly(2026, 10, 1));

        Assert.AreEqual(new DateOnly(2026, 10, 1), nachgeholt.VorsteuerNachgeholtAb);
        Assert.AreEqual(new DateOnly(2026, 6, 20), nachgeholt.Zahlungsdatum, "Its own dates stay as they are.");
        Assert.ThrowsExactly<ArgumentException>(() => Buchung.Record(Guid.NewGuid(), Mandant, bezahlt with { Art = BuchungArt.Einnahme }, Herkunft.Manuell, ByAnna, new DateOnly(2026, 10, 1)));
        Assert.ThrowsExactly<ArgumentException>(() => Buchung.Record(Guid.NewGuid(), Mandant, bezahlt, Herkunft.Manuell, ByAnna, new DateOnly(2026, 10, 2)));
    }

    [TestMethod]
    public void Change_WithACatchUpDayForAnEinnahme_IsRefused_AndChangesNothing()
    {
        var buchung = Recorded();
        var vorher = buchung.ToData();

        Assert.ThrowsExactly<ArgumentException>(() => buchung.Change(Wartung() with { Art = BuchungArt.Einnahme, Belegnummer = "ANDERS" }, ByBernd, new DateOnly(2026, 10, 1)));

        Assert.AreEqual(vorher.Belegnummer, buchung.ToData().Belegnummer);
        Assert.AreEqual(BuchungArt.Ausgabe, buchung.Art);
    }

    [TestMethod]
    public void Unconfirm_ClearsTheCatchUp_ItIsDecidedAgainWhenConfirmed()
    {
        var vorschlag = Buchung.Propose(Guid.NewGuid(), Mandant, Wartung() with { Zahlungsdatum = new DateOnly(2026, 6, 20) }, Herkunft.Email, null, ByAnna.At);
        vorschlag.Confirm(ByAnna, new DateOnly(2026, 7, 1));
        Assert.AreEqual(new DateOnly(2026, 7, 1), vorschlag.VorsteuerNachgeholtAb);

        vorschlag.Unconfirm();

        Assert.IsNull(vorschlag.VorsteuerNachgeholtAb);
    }

    [TestMethod]
    public void Change_WithAKategorieNoLongerRecurring_DropsTheYearAssignment()
    {
        var buchung = Buchung.Record(Guid.NewGuid(), Mandant, Netzrechnung(new DateOnly(2027, 1, 8)), Herkunft.Manuell, ByAnna);
        buchung.ZuordnenEaJahr(2026);

        buchung.Change(Netzrechnung(new DateOnly(2027, 1, 8)), ByBernd, jahreswechselErlaubt: false);

        Assert.IsNull(buchung.EaJahr);
    }
}
