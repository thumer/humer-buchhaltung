using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class VorlageTests
{
    private static readonly Guid Partner = Guid.NewGuid();
    private static readonly Guid Kategorie = Guid.NewGuid();

    private static VorlageData Einspeisung() =>
        new("Gutschrift Einspeisung", BuchungArt.Einnahme, Partner, Kategorie, "RC", Rhythmus.Monatlich, 312.40m, Zahlungsweg.Bank, null, null, new DateOnly(2026, 1, 1), true, null);

    private static FieldErrorCode[] Codes(IReadOnlyList<FieldError> errors, string field) =>
        [.. errors.Where(error => error.Field == field).Select(error => error.Code)];

    [TestMethod]
    public void Validate_CompleteVorlage_HasNoErrors()
    {
        Assert.IsEmpty(Vorlage.Validate(Einspeisung()));
    }

    [TestMethod]
    public void Validate_MissingFields_AreEachNamed()
    {
        var errors = Vorlage.Validate(new VorlageData(null, null, null, null, null, null, null, null, null, null, null, false, null));

        CollectionAssert.AreEquivalent(
            new[] { "bezeichnung", "art", "geschaeftspartnerId", "kategorieId", "steuerschluessel", "rhythmus", "erwartetBrutto", "zahlungsweg", "erwartetAb" },
            errors.Select(error => error.Field).ToArray());
    }

    [TestMethod]
    public void Validate_ExpectedAmountWithFractionsOfACent_IsRefused()
    {
        var errors = Vorlage.Validate(Einspeisung() with { ErwartetBrutto = 312.405m });

        CollectionAssert.AreEqual(new[] { FieldErrorCode.NotWholeCents }, Codes(errors, "erwartetBrutto"));
    }

    [TestMethod]
    public void References_NamePartnerKategorieAndAnlage()
    {
        var references = Vorlage.References(Einspeisung() with { TechnischeAnlageId = Guid.NewGuid() });

        CollectionAssert.AreEqual(new[] { "geschaeftspartnerId", "kategorieId", "technischeAnlageId" }, references.Select(reference => reference.Field).ToArray());
    }

    [TestMethod]
    public void ToData_GivesBackWhatWasEntered()
    {
        var data = Einspeisung();

        Assert.AreEqual(data, Vorlage.Create(Guid.NewGuid(), Guid.NewGuid(), data).ToData());
    }
}
