using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class WirtschaftsgutTests
{
    private static readonly Guid Mandant = Guid.NewGuid();

    /// <summary>A fictitious inverter put into operation in 2023 and taken over with its book value of 31.12.2025.</summary>
    private static WirtschaftsgutData Wechselrichter(UebernahmeData? uebernahme = null) =>
        new(
            "Wechselrichter Musterwiese",
            null,
            null,
            new DateOnly(2023, 3, 20),
            new DateOnly(2023, 4, 1),
            12_000.00m,
            10,
            null,
            uebernahme ?? new UebernahmeData(new DateOnly(2025, 12, 31), 8_400.00m, 3_600.00m),
            null);

    private static FieldErrorCode[] Codes(IReadOnlyList<FieldError> errors, string field) =>
        [.. errors.Where(error => error.Field == field).Select(error => error.Code)];

    [TestMethod]
    public void Validate_TakenOverWithMatchingBookValue_HasNoErrors()
    {
        Assert.IsEmpty(Wirtschaftsgut.Validate(Wechselrichter()));
    }

    [TestMethod]
    public void Validate_BookValueAndDepreciationNotAddingUpToTheCost_IsRefused()
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter(new UebernahmeData(new DateOnly(2025, 12, 31), 8_400.00m, 3_599.99m)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(errors, "uebernahme.buchwert"));
    }

    [TestMethod]
    public void Validate_TakeOverWithoutItsDay_IsRefused()
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter(new UebernahmeData(null, 8_400.00m, 3_600.00m)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Required }, Codes(errors, "uebernahme.stichtag"));
    }

    [TestMethod]
    public void Validate_TakeOverBeforeOperation_IsRefused()
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter(new UebernahmeData(new DateOnly(2022, 12, 31), 12_000.00m, 0m)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(errors, "uebernahme.stichtag"));
    }

    [TestMethod]
    [DataRow(2025, 12, 30)]
    [DataRow(2025, 6, 30)]
    public void Validate_TakeOverOnAnotherDayThanTheEndOfAYear_IsRefused(int jahr, int monat, int tag)
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter(new UebernahmeData(new DateOnly(jahr, monat, tag), 8_400.00m, 3_600.00m)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidValue }, Codes(errors, "uebernahme.stichtag"));
    }

    [TestMethod]
    public void MitBuchwert_TheDepreciationUsedIsWhatIsMissingToTheCost()
    {
        var uebernahme = UebernahmeData.MitBuchwert(new DateOnly(2025, 12, 31), 8_400.00m, 12_000.00m);

        Assert.AreEqual(new UebernahmeData(new DateOnly(2025, 12, 31), 8_400.00m, 3_600.00m), uebernahme);
        Assert.IsNull(UebernahmeData.MitBuchwert(new DateOnly(2025, 12, 31), null, 12_000.00m).AfaBisher);
        Assert.IsNull(UebernahmeData.MitBuchwert(new DateOnly(2025, 12, 31), 8_400.00m, null).AfaBisher);
    }

    [TestMethod]
    public void MitBuchwert_AboveTheCost_IsRefusedByTheCheck()
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter(UebernahmeData.MitBuchwert(new DateOnly(2025, 12, 31), 12_000.01m, 12_000.00m)));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.OutOfRange }, Codes(errors, "uebernahme.afaBisher"));
    }

    [TestMethod]
    public void ToAbschreibungInput_TakesTheYearOfTheCutOff_AndTheAbgang()
    {
        var gut = Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter());
        gut.RecordAbgang(new AbgangData(new DateOnly(2026, 9, 30), AbgangArt.Verkauf, 1_500.00m, null));

        var input = gut.ToAbschreibungInput();

        Assert.AreEqual(
            new AbschreibungInput(12_000.00m, new DateOnly(2023, 4, 1), 10, new Anfangsbestand(2025, 8_400.00m), new DateOnly(2026, 9, 30)),
            input);
    }

    [TestMethod]
    public void AbschreibungInputFor_InvalidData_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Wirtschaftsgut.AbschreibungInputFor(Wechselrichter() with { NutzungsdauerJahre = null }, null));
    }

    [TestMethod]
    [DataRow("0", DisplayName = "nothing")]
    [DataRow("-5", DisplayName = "negative")]
    [DataRow("99.999", DisplayName = "fractions of a cent")]
    public void Validate_CostThatIsNotAPositiveAmount_IsRefused(string cost)
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter() with { Anschaffungskosten = decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture), Uebernahme = null });

        Assert.IsNotEmpty(Codes(errors, "anschaffungskosten"));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(101)]
    public void Validate_UsefulLifeOutsideOneToHundredYears_IsRefused(int years)
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter() with { NutzungsdauerJahre = years });

        CollectionAssert.AreEqual(new[] { FieldErrorCode.OutOfRange }, Codes(errors, "nutzungsdauerJahre"));
    }

    [TestMethod]
    public void Validate_BoughtAfterItWasPutIntoOperation_IsRefused()
    {
        var errors = Wirtschaftsgut.Validate(Wechselrichter() with { Anschaffungsdatum = new DateOnly(2023, 5, 1) });

        CollectionAssert.AreEqual(new[] { FieldErrorCode.Inconsistent }, Codes(errors, "anschaffungsdatum"));
    }

    [TestMethod]
    public void Create_InvalidInput_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter() with { Bezeichnung = null }));
    }

    [TestMethod]
    public void RecordAbgang_BeforeTheTakeOver_IsRefused()
    {
        var gut = Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter());

        Assert.ThrowsExactly<ArgumentException>(() => gut.RecordAbgang(new AbgangData(new DateOnly(2025, 6, 30), AbgangArt.Verkauf, 500m, null)));
        Assert.IsFalse(gut.IsDisposed);
    }

    [TestMethod]
    public void RecordAbgang_Twice_IsRefused_ButCanBeTakenBack()
    {
        var gut = Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter());
        gut.RecordAbgang(new AbgangData(new DateOnly(2026, 9, 30), AbgangArt.Ausscheiden, null, null));

        var refused = Assert.ThrowsExactly<RuleViolationException>(() => gut.RecordAbgang(new AbgangData(new DateOnly(2026, 10, 1), AbgangArt.Verkauf, 100m, null)));
        gut.RevokeAbgang();

        Assert.AreEqual(RuleViolation.WirtschaftsgutDisposed, refused.Violation);
        Assert.IsFalse(gut.IsDisposed);
        Assert.AreEqual(RuleViolation.WirtschaftsgutNotDisposed, Assert.ThrowsExactly<RuleViolationException>(gut.RevokeAbgang).Violation);
    }

    [TestMethod]
    public void RecordAbgang_WithNegativeProceeds_IsRefused()
    {
        var gut = Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter());

        Assert.ThrowsExactly<ArgumentException>(() => gut.RecordAbgang(new AbgangData(new DateOnly(2026, 9, 30), AbgangArt.Verkauf, -1m, null)));
    }

    [TestMethod]
    public void Change_ThatWouldPutTheDisposalBeforeOperation_IsRefused()
    {
        var gut = Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, Wechselrichter() with { Uebernahme = null });
        gut.RecordAbgang(new AbgangData(new DateOnly(2024, 1, 31), AbgangArt.Verkauf, 9_000m, null));

        Assert.ThrowsExactly<ArgumentException>(() => gut.Change(Wechselrichter() with { Inbetriebnahme = new DateOnly(2024, 6, 1), Anschaffungsdatum = null, Uebernahme = null }));
        Assert.AreEqual(new DateOnly(2023, 4, 1), gut.Inbetriebnahme);
    }

    [TestMethod]
    public void ToData_GivesBackWhatWasEntered()
    {
        var data = Wechselrichter();

        Assert.AreEqual(data, Wirtschaftsgut.Create(Guid.NewGuid(), Mandant, data).ToData());
    }
}
