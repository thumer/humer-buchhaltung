using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

/// <summary>The life of an invoice: draft, issued and fixed, paid, cancelled by a Stornorechnung. Fictitious values.</summary>
[TestClass]
public sealed class RechnungTests
{
    private static readonly Guid Mandant = Guid.Parse("00000000-0000-7000-8000-0000000000a1");
    private static readonly Guid Kunde = Guid.Parse("00000000-0000-7000-8000-0000000000b1");
    private static readonly Guid Provision = Guid.Parse("00000000-0000-7000-8000-0000000000c1");
    private static readonly Confirmation Person = new(Guid.Parse("00000000-0000-7000-8000-0000000000d1"), new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));

    private static RechnungData Entwurf(params RechnungPositionData[] positionen) =>
        new(Kunde, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "Vermittlungsprovision November 2026", null, positionen);

    private static RechnungPositionData Zeile(decimal preis, string? schluessel = "KU", Guid? fall = null) =>
        new("Vermittlungsprovision PV-Anlage Musterhof", 1m, null, preis, schluessel, Provision, fall);

    private static Rechnung Ausgestellt(decimal preis = 600m)
    {
        var rechnung = Rechnung.Entwurf(Guid.CreateVersion7(), Mandant, Entwurf(Zeile(preis)), Person.At);
        rechnung.Ausstellen(Ausstellung(rechnung, new RechnungNummer("2026-001", 2026, 1)));
        return rechnung;
    }

    private static RechnungAusstellung Ausstellung(Rechnung rechnung, RechnungNummer nummer) =>
        new(
            nummer,
            new DateOnly(2026, 12, 3),
            new DateOnly(2026, 12, 17),
            new RechnungEmpfaenger("Anlagenbau Muster GmbH", null, "Industriestraße 3", "4600", "Wels", "AT", "ATU11223344"),
            UmsatzsteuerStatus.Kleinunternehmer,
            "Umsatzsteuerfrei aufgrund der Kleinunternehmerregelung gemäß § 6 Abs. 1 Z 27 UStG.",
            Rechnungsbetraege.Berechnen(rechnung.Positionen.Select(position => new RechnungsPositionWerte(position.Menge, position.Einzelpreis, 0m))),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Person);

    [TestMethod]
    public void Entwurf_HasNoNumber_AndChangesFreely()
    {
        var rechnung = Rechnung.Entwurf(Guid.CreateVersion7(), Mandant, Entwurf(Zeile(600m)), Person.At);

        rechnung.ChangeEntwurf(Entwurf(Zeile(600m), Zeile(250m)));

        Assert.IsNull(rechnung.Nummer);
        Assert.AreEqual(RechnungStatus.Entwurf, rechnung.Status);
        Assert.AreEqual(2, rechnung.Positionen.Count);
        Assert.AreEqual(250m, rechnung.Positionen[1].Netto);
        rechnung.EnsureDeletable();
    }

    [TestMethod]
    public void Ausstellen_FixesNumberRecipientAndAmounts()
    {
        var rechnung = Ausgestellt();

        Assert.AreEqual(("2026-001", 2026, (int?)1), (rechnung.Nummer, rechnung.NummerJahr!.Value, rechnung.NummerLaufend));
        Assert.AreEqual(RechnungStatus.Ausgestellt, rechnung.Status);
        Assert.AreEqual(600m, rechnung.SummeBrutto);
        Assert.AreEqual("Anlagenbau Muster GmbH", rechnung.EmpfaengerName);
        Assert.AreEqual(600m, rechnung.Positionen.Single().Brutto);
        Assert.AreEqual("Rechnung 2026-001", rechnung.DisplayLabel);
    }

    [TestMethod]
    public void Ausgestellt_NeverChangesAndIsNeverDeleted()
    {
        var rechnung = Ausgestellt();

        var change = Assert.ThrowsExactly<RuleViolationException>(() => rechnung.ChangeEntwurf(Entwurf(Zeile(700m))));
        var delete = Assert.ThrowsExactly<RuleViolationException>(rechnung.EnsureDeletable);
        var again = Assert.ThrowsExactly<RuleViolationException>(() => rechnung.Ausstellen(Ausstellung(rechnung, new RechnungNummer("2026-002", 2026, 2))));

        Assert.AreEqual(RuleViolation.RechnungAusgestellt, change.Violation);
        Assert.AreEqual(RuleViolation.RechnungAusgestellt, delete.Violation);
        Assert.AreEqual(RuleViolation.RechnungAusgestellt, again.Violation);
        Assert.AreEqual("2026-001", rechnung.Nummer);
    }

    [TestMethod]
    public void Ausstellen_AnIncompleteLine_IsRefused()
    {
        var rechnung = Rechnung.Entwurf(Guid.CreateVersion7(), Mandant, Entwurf(Zeile(600m, schluessel: null)), Person.At);

        Assert.ThrowsExactly<ArgumentException>(() => rechnung.Ausstellen(Ausstellung(rechnung, new RechnungNummer("2026-001", 2026, 1))));
        Assert.AreEqual(RechnungStatus.Entwurf, rechnung.Status);
    }

    [TestMethod]
    public void Bezahlen_AndTakingItBack()
    {
        var rechnung = Ausgestellt();

        rechnung.Bezahlen(new DateOnly(2026, 12, 10), Zahlungsweg.Bank);
        Assert.AreEqual((RechnungStatus.Bezahlt, (DateOnly?)new DateOnly(2026, 12, 10)), (rechnung.Status, rechnung.BezahltAm));
        Assert.ThrowsExactly<RuleViolationException>(() => rechnung.Bezahlen(new DateOnly(2026, 12, 11), Zahlungsweg.Bank), "Paid once.");

        rechnung.ZahlungZuruecknehmen();
        Assert.AreEqual((RechnungStatus.Ausgestellt, (DateOnly?)null), (rechnung.Status, rechnung.BezahltAm));
        rechnung.Bezahlen(new DateOnly(2026, 11, 20), Zahlungsweg.Bank);
        Assert.AreEqual(new DateOnly(2026, 11, 20), rechnung.BezahltAm, "A customer may pay on the order, before the invoice.");
        Assert.ThrowsExactly<ArgumentException>(() => Ausgestellt().Bezahlen(new DateOnly(2026, 12, 10), Zahlungsweg.Entnahme), "Paid with money.");
    }

    [TestMethod]
    public void Storno_HasItsOwnNumber_TheNegatedAmounts_AndRefersToTheOriginal()
    {
        var original = Ausgestellt(480m);

        var storno = Rechnung.Storno(Guid.CreateVersion7(), original, new RechnungNummer("2026-002", 2026, 2), new DateOnly(2026, 12, 20), null, Guid.CreateVersion7(), Guid.CreateVersion7(), Person);
        original.Stornieren();

        Assert.AreEqual((RechnungArt.Stornorechnung, "2026-002", original.Id), (storno.Art, storno.Nummer, storno.StornoVonId!.Value));
        Assert.AreEqual(-480m, storno.SummeBrutto);
        Assert.AreEqual(-480m, storno.Positionen.Single().Netto);
        Assert.AreEqual(RechnungStatus.Storniert, original.Status);
        Assert.AreEqual(480m, original.SummeBrutto, "The original stays as it was.");
        Assert.ThrowsExactly<RuleViolationException>(original.Stornieren, "Cancelled once.");
        Assert.ThrowsExactly<RuleViolationException>(() => Rechnung.Storno(Guid.CreateVersion7(), storno, new RechnungNummer("2026-003", 2026, 3), new DateOnly(2026, 12, 20), null, Guid.CreateVersion7(), null, Person), "A Stornorechnung is not cancelled.");
    }

    [TestMethod]
    public void Korrekturentwurf_TakesOverTheLines_AsANewDraft()
    {
        var fall = Guid.CreateVersion7();
        var original = Rechnung.Entwurf(Guid.CreateVersion7(), Mandant, Entwurf(Zeile(600m, fall: fall)), Person.At);
        original.Ausstellen(Ausstellung(original, new RechnungNummer("2026-001", 2026, 1)));

        var korrektur = Rechnung.Korrekturentwurf(Guid.CreateVersion7(), original, Person.At);

        Assert.AreEqual((RechnungStatus.Entwurf, original.Id, (string?)null), (korrektur.Status, korrektur.KorrekturVonId!.Value, korrektur.Nummer));
        Assert.AreEqual(fall, korrektur.Positionen.Single().VermittlungsfallId);
    }

    [TestMethod]
    public void Validate_ACaseTwiceOnOneInvoice_IsRefused()
    {
        var fall = Guid.CreateVersion7();

        var errors = Rechnung.Validate(Entwurf(Zeile(600m, fall: fall), Zeile(300m, fall: fall)));

        Assert.AreEqual(new FieldError("positionen", FieldErrorCode.Duplicate), errors.Single());
    }

    [TestMethod]
    public void Validate_PeriodEndBeforeStart_IsRefused()
    {
        var errors = Rechnung.Validate(Entwurf(Zeile(1m)) with { LeistungVon = new DateOnly(2026, 12, 2), LeistungBis = new DateOnly(2026, 12, 1) });

        Assert.AreEqual(new FieldError("leistungBis", FieldErrorCode.Inconsistent), errors.Single());
    }

    [TestMethod]
    public void Entwurf_KeepsItsDates_IssuingFixesItsOwn_AndACorrectionStartsWithout()
    {
        var geplant = Entwurf(Zeile(600m)) with { Rechnungsdatum = new DateOnly(2026, 12, 1), FaelligAm = new DateOnly(2026, 12, 31) };
        var verkehrt = Rechnung.Validate(geplant with { FaelligAm = new DateOnly(2026, 11, 30) });
        var rechnung = Rechnung.Entwurf(Guid.CreateVersion7(), Mandant, geplant, Person.At);
        var gespeichert = (rechnung.Rechnungsdatum, rechnung.FaelligAm);

        rechnung.Ausstellen(Ausstellung(rechnung, new RechnungNummer("2026-001", 2026, 1)));
        var korrektur = Rechnung.Korrekturentwurf(Guid.CreateVersion7(), rechnung, Person.At);

        Assert.AreEqual(new FieldError("faelligAm", FieldErrorCode.Inconsistent), verkehrt.Single());
        Assert.AreEqual(((DateOnly?)new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 31)), gespeichert);
        Assert.AreEqual(((DateOnly?)new DateOnly(2026, 12, 3), (DateOnly?)new DateOnly(2026, 12, 17)), (rechnung.Rechnungsdatum, rechnung.FaelligAm), "Issuing fixes the dates it is given.");
        Assert.AreEqual(((DateOnly?)null, (DateOnly?)null), (korrektur.Rechnungsdatum, korrektur.FaelligAm));
    }

    [TestMethod]
    public void Vermittlungsfall_IsSettledOnce_AndThenOnlyItsNoteChanges()
    {
        var daten = new VermittlungsfallData("PV-Anlage Musterhof", "Erika Beispiel", "Musterort", Kunde, "A-77", new DateOnly(2026, 10, 2), 20_000m, 3m, null, VermittlungsfallStand.AuftragErteilt, null);
        var fall = Vermittlungsfall.Create(Guid.CreateVersion7(), Mandant, daten, Person.At);
        var rechnung = Guid.CreateVersion7();

        fall.AbrechnenMitRechnung(rechnung);
        fall.Change(daten with { Notiz = "Rechnung geschickt." });

        Assert.AreEqual(600m, fall.Provision.Betrag);
        Assert.AreEqual(VermittlungsfallStatus.Abgerechnet, fall.Status(bezahlt: false));
        Assert.AreEqual(VermittlungsfallStatus.Bezahlt, fall.Status(bezahlt: true));
        Assert.AreEqual(RuleViolation.FallAbgerechnet, Assert.ThrowsExactly<RuleViolationException>(() => fall.AbrechnenMitRechnung(Guid.CreateVersion7())).Violation);
        Assert.AreEqual(RuleViolation.FallAbgerechnet, Assert.ThrowsExactly<RuleViolationException>(() => fall.GutschriftZuordnen(Guid.CreateVersion7())).Violation);
        Assert.ThrowsExactly<RuleViolationException>(() => fall.Change(daten with { Auftragssumme = 21_000m }));

        fall.RechnungFreigeben(rechnung);
        Assert.AreEqual(VermittlungsfallStatus.AuftragErteilt, fall.Status(bezahlt: false), "A Stornorechnung frees the case.");
    }

    [TestMethod]
    public void Vermittlungsfall_WithAnOrder_NeedsAuftraggeberAndCommission()
    {
        var errors = Vermittlungsfall.Validate(new VermittlungsfallData("PV-Anlage Musterhof", null, null, null, null, null, null, 3.125m, null, VermittlungsfallStand.AuftragErteilt, null));

        CollectionAssert.AreEquivalent(
            new[] { new FieldError("auftraggeberId", FieldErrorCode.Required), new FieldError("auftragssumme", FieldErrorCode.Required), new FieldError("provisionssatzProzent", FieldErrorCode.OutOfRange) },
            errors.ToArray());
    }

    [TestMethod]
    public void Vermittlungsfall_Beraten_IsNotSettled()
    {
        var fall = Vermittlungsfall.Create(Guid.CreateVersion7(), Mandant, new VermittlungsfallData("Beratung Dachanlage", null, null, null, null, null, null, null, null, VermittlungsfallStand.Beraten, null), Person.At);

        Assert.AreEqual(RuleViolation.FallOhneAuftrag, Assert.ThrowsExactly<RuleViolationException>(() => fall.AbrechnenMitRechnung(Guid.CreateVersion7())).Violation);
        Assert.AreEqual(VermittlungsfallStatus.Beraten, fall.Status(bezahlt: false));
    }
}
