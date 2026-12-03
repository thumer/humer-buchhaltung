using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>
/// What connects the books to the Veranlagung: the line of a Kategorie and of a piece of work equipment, the settings of a
/// year and the Einreichung with its chain of corrections. All values fictitious.
/// </summary>
[TestClass]
public sealed class VeranlagungAnbindungTests
{
    private static readonly Guid MandantId = Guid.CreateVersion7();
    private static readonly DateTimeOffset Am = new(2026, 3, 20, 9, 0, 0, TimeSpan.Zero);

    private static FieldErrorCode[] Codes(IReadOnlyList<FieldError> errors, string field) =>
        [.. errors.Where(error => error.Field == field).Select(error => error.Code)];

    private static KategorieData Kategorie(string? zeile, bool nichtAnsetzbar = false) =>
        new("Fachbücher", KategorieKind.Ausgabe, true, 10, [], null, NichtAnsetzbar: nichtAnsetzbar, VeranlagungZeile: zeile);

    private static WirtschaftsgutData Notebook(decimal? privatanteil, string? zeile, UebernahmeData? uebernahme = null) =>
        new(
            "Notebook Beispiel",
            null,
            null,
            new DateOnly(2025, 9, 8),
            new DateOnly(2025, 9, 8),
            1_349.00m,
            3,
            null,
            uebernahme,
            null,
            privatanteil,
            zeile);

    private static VeranlagungEinreichung Einreichung(VeranlagungEinreichung? berichtigt = null, int minuten = 0) =>
        VeranlagungEinreichung.Create(
            Guid.CreateVersion7(),
            MandantId,
            2025,
            new DateOnly(2026, 3, 20),
            [new VeranlagungEinreichungZeile(nameof(VeranlagungZeile.Fachliteratur), "720", 49.90m, 49.90m)],
            new LohnzettelSummen(1, 28_637.48m, 3_871.25m, 0m, 0m),
            189.00m,
            berichtigt,
            new Confirmation(Guid.CreateVersion7(), Am.AddMinutes(minuten)));

    [TestMethod]
    public void VeranlagungZeilen_TryParse_AcceptsOnlyTheExactName()
    {
        Assert.IsTrue(VeranlagungZeilen.TryParse(" Fachliteratur ", out var zeile));
        Assert.AreEqual(VeranlagungZeile.Fachliteratur, zeile);
        Assert.IsFalse(VeranlagungZeilen.TryParse("fachliteratur", out _));
        Assert.IsFalse(VeranlagungZeilen.TryParse("3", out _));
        Assert.IsFalse(VeranlagungZeilen.TryParse(null, out _));
    }

    [TestMethod]
    public void Kategorie_WithALineOfTheVeranlagung_KeepsIt()
    {
        var kategorie = Domain.Stammdaten.Kategorie.Create(Guid.CreateVersion7(), MandantId, Kategorie(" Fachliteratur "));

        Assert.AreEqual(VeranlagungZeile.Fachliteratur, kategorie.VeranlagungZeile);
        Assert.AreEqual("Fachliteratur", kategorie.ToData().VeranlagungZeile);
    }

    [TestMethod]
    public void Kategorie_WithAnUnknownLine_IsRefused()
    {
        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidValue }, Codes(Domain.Stammdaten.Kategorie.Validate(Kategorie("Kennzahl720")), "veranlagungZeile"));
    }

    [TestMethod]
    public void Kategorie_NotToBeEntered_FeedsNoLine()
    {
        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(Domain.Stammdaten.Kategorie.Validate(Kategorie("Fachliteratur", nichtAnsetzbar: true)), "veranlagungZeile"));
    }

    [TestMethod]
    public void Wirtschaftsgut_WorkEquipmentWithPrivateShare_HasNoErrors()
    {
        var notebook = Wirtschaftsgut.Create(Guid.CreateVersion7(), MandantId, Notebook(20m, "DigitaleArbeitsmittel"));

        Assert.AreEqual(20m, notebook.PrivatanteilProzent);
        Assert.AreEqual(VeranlagungZeile.DigitaleArbeitsmittel, notebook.VeranlagungZeile);
        Assert.AreEqual("DigitaleArbeitsmittel", notebook.ToData().VeranlagungZeile);
    }

    [TestMethod]
    public void Wirtschaftsgut_OfABusiness_KeepsNoShareAndNoLine()
    {
        var anlage = Wirtschaftsgut.Create(Guid.CreateVersion7(), MandantId, Notebook(null, null));

        Assert.AreEqual(0m, anlage.PrivatanteilProzent);
        Assert.IsNull(anlage.VeranlagungZeile);
    }

    [TestMethod]
    public void Wirtschaftsgut_PrivateShareWithoutLine_IsRefused()
    {
        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(Wirtschaftsgut.Validate(Notebook(20m, null)), "privatanteilProzent"));
    }

    [TestMethod]
    public void Wirtschaftsgut_ALineThatIsNoWorkEquipment_IsRefused()
    {
        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidValue }, Codes(Wirtschaftsgut.Validate(Notebook(null, "Fachliteratur")), "veranlagungZeile"));
    }

    [TestMethod]
    public void Wirtschaftsgut_PrivateShareAboveAHundred_IsRefused()
    {
        Assert.IsNotEmpty(Codes(Wirtschaftsgut.Validate(Notebook(100.5m, "Arbeitsmittel")), "privatanteilProzent"));
    }

    [TestMethod]
    public void Wirtschaftsgut_FurnitureTakenOver_IsRefused()
    {
        var uebernahme = new UebernahmeData(new DateOnly(2025, 12, 31), 1_000.00m, 349.00m);

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(Wirtschaftsgut.Validate(Notebook(null, "ErgonomischesMobiliar", uebernahme)), "veranlagungZeile"));
    }

    [TestMethod]
    public void VeranlagungJahr_ChangedTwice_CountsItsVersion()
    {
        var jahr = VeranlagungJahr.Create(Guid.CreateVersion7(), MandantId, 2026, new VeranlagungJahrData(120.00m, false, " Vortrag laut Bescheid "));
        Assert.AreEqual(1, jahr.Version);
        Assert.AreEqual("Vortrag laut Bescheid", jahr.Notiz);

        jahr.Change(new VeranlagungJahrData(null, true, null));
        jahr.Change(new VeranlagungJahrData(null, true, null));

        Assert.AreEqual(3, jahr.Version);
        Assert.IsNull(jahr.MobiliarVortragStart);
        Assert.IsTrue(jahr.TelearbeitVereinbart);
    }

    [TestMethod]
    public void VeranlagungJahr_NegativeOrFractionalCarryForward_IsRefused()
    {
        Assert.IsNotEmpty(Codes(VeranlagungJahr.Validate(2026, new VeranlagungJahrData(-1m, false, null)), "mobiliarVortragStart"));
        Assert.IsNotEmpty(Codes(VeranlagungJahr.Validate(2026, new VeranlagungJahrData(1.001m, false, null)), "mobiliarVortragStart"));
    }

    [TestMethod]
    public void Einreichung_Validate_NeedsADayAfterTheYearAndNotInTheFuture()
    {
        var heute = new DateOnly(2026, 12, 3);

        Assert.IsEmpty(VeranlagungEinreichung.Validate(2025, new DateOnly(2026, 1, 2), heute));
        CollectionAssert.AreEqual(new[] { FieldErrorCode.Required }, Codes(VeranlagungEinreichung.Validate(2025, null, heute), "datum"));
        CollectionAssert.AreEqual(new[] { FieldErrorCode.OutOfRange }, Codes(VeranlagungEinreichung.Validate(2025, new DateOnly(2025, 12, 31), heute), "datum"));
        CollectionAssert.AreEqual(new[] { FieldErrorCode.OutOfRange }, Codes(VeranlagungEinreichung.Validate(2025, new DateOnly(2026, 12, 4), heute), "datum"));
    }

    [TestMethod]
    public void Einreichung_Create_KeepsTheFiguresOfThen()
    {
        var einreichung = Einreichung();

        Assert.AreEqual("Arbeitnehmerveranlagung 2025", einreichung.DisplayLabel);
        Assert.AreEqual(1, einreichung.LohnzettelAnzahl);
        Assert.AreEqual(28_637.48m, einreichung.SteuerpflichtigeBezuege);
        Assert.AreEqual(3_871.25m, einreichung.AnrechenbareLohnsteuer);
        Assert.AreEqual(189.00m, einreichung.MobiliarVortragInsFolgejahr);
        Assert.AreEqual(49.90m, einreichung.Zeilen.Single().Einzutragen);
    }

    [TestMethod]
    public void Einreichung_WithAnUnknownLine_IsNotCreated()
    {
        Assert.ThrowsExactly<ArgumentException>(() => VeranlagungEinreichung.Create(
            Guid.CreateVersion7(),
            MandantId,
            2025,
            new DateOnly(2026, 3, 20),
            [new VeranlagungEinreichungZeile("Kennzahl720", "720", 1m, 1m)],
            new LohnzettelSummen(0, 0m, 0m, 0m, 0m),
            0m,
            null,
            new Confirmation(Guid.CreateVersion7(), Am)));
    }

    [TestMethod]
    public void Einreichung_CorrectingATakenBackOne_IsNotCreated()
    {
        var erste = Einreichung();
        erste.Zuruecknehmen("Versehentlich markiert.", new Confirmation(Guid.CreateVersion7(), Am.AddHours(1)));

        Assert.ThrowsExactly<ArgumentException>(() => Einreichung(erste));
    }

    [TestMethod]
    public void Einreichung_TakenBackTwice_IsRefused()
    {
        var einreichung = Einreichung();
        einreichung.Zuruecknehmen(" Versehentlich markiert. ", new Confirmation(Guid.CreateVersion7(), Am.AddHours(1)));

        Assert.AreEqual("Versehentlich markiert.", einreichung.ZuruecknahmeGrund);
        var violation = Assert.ThrowsExactly<RuleViolationException>(() => einreichung.Zuruecknehmen("Noch einmal.", new Confirmation(Guid.CreateVersion7(), Am.AddHours(2))));
        Assert.AreEqual(RuleViolation.EinreichungZurueckgenommen, violation.Violation);
    }

    [TestMethod]
    public void Einreichung_TakenBackWithoutReason_IsRefused()
    {
        CollectionAssert.AreEqual(new[] { FieldErrorCode.Required }, Codes(VeranlagungEinreichung.ValidateZuruecknahme("  "), "grund"));
    }

    [TestMethod]
    public void Gueltige_FollowsTheCorrections()
    {
        var erste = Einreichung();
        var berichtigung = Einreichung(erste, minuten: 10);
        var zweite = Einreichung(berichtigung, minuten: 20);

        Assert.AreSame(zweite, VeranlagungEinreichung.Gueltige([zweite, erste, berichtigung]));
        Assert.AreEqual("Berichtigung Arbeitnehmerveranlagung 2025", zweite.DisplayLabel);
    }

    [TestMethod]
    public void Gueltige_ACorrectionTakenBack_LetsTheOneBeforeCountAgain()
    {
        var erste = Einreichung();
        var berichtigung = Einreichung(erste, minuten: 10);
        berichtigung.Zuruecknehmen("Falsche Zahl markiert.", new Confirmation(Guid.CreateVersion7(), Am.AddHours(1)));

        Assert.AreSame(erste, VeranlagungEinreichung.Gueltige([erste, berichtigung]));
    }

    [TestMethod]
    public void Gueltige_EveryOneTakenBack_IsNone()
    {
        var erste = Einreichung();
        erste.Zuruecknehmen("Versehentlich markiert.", new Confirmation(Guid.CreateVersion7(), Am.AddHours(1)));

        Assert.IsNull(VeranlagungEinreichung.Gueltige([erste]));
        Assert.IsNull(VeranlagungEinreichung.Gueltige([]));
    }
}
