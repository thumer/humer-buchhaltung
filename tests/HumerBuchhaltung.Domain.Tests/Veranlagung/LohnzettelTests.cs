using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>The rules of a Lohnzettel (L 16) as entered from the paper. All figures fictitious.</summary>
[TestClass]
public sealed class LohnzettelTests
{
    private static readonly Guid MandantId = Guid.CreateVersion7();

    /// <summary>One employer for the whole of 2025, every field filled.</summary>
    private static LohnzettelData Ganzjaehrig() =>
        new(
            2025,
            "Beispiel Werkstätten GmbH",
            LohnzettelArt.Arbeitgeber,
            new DateOnly(2025, 1, 1),
            new DateOnly(2025, 12, 31),
            Bruttobezuege: 41_250.00m,
            SteuerfreieBezuege: 310.00m,
            SonstigeBezuege: 5_890.00m,
            SvBeitraegeSonstigeBezuege: 1_006.19m,
            SvBeitraegeLaufendeBezuege: 6_040.52m,
            UebrigeAbzuege: 372.00m,
            SteuerpflichtigeBezuege: 28_637.48m,
            AnrechenbareLohnsteuer: 3_871.25m,
            Pendlerpauschale: 372.00m,
            Pendlereuro: 24.00m,
            HomeofficeTage: 42,
            HomeofficePauschaleArbeitgeber: 126.00m,
            BelegId: null,
            Notiz: "Ausdruck vom Februar.");

    private static (string Field, FieldErrorCode Code)[] Errors(LohnzettelData data) =>
        [.. Lohnzettel.Validate(data).Select(error => (error.Field, error.Code))];

    [TestMethod]
    public void Validate_AWholeYearOfAnEmployer_HasNoErrors()
    {
        Assert.IsEmpty(Lohnzettel.Validate(Ganzjaehrig()));
    }

    [TestMethod]
    public void Validate_AnEmptyInput_NamesEveryRequiredField()
    {
        var empty = new LohnzettelData(null, "  ", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

        CollectionAssert.AreEquivalent(
            new[]
            {
                ("bezugsauszahlendeStelle", FieldErrorCode.Required),
                ("art", FieldErrorCode.Required),
                ("jahr", FieldErrorCode.Required),
                ("von", FieldErrorCode.Required),
                ("bis", FieldErrorCode.Required),
                ("bruttobezuege", FieldErrorCode.Required),
                ("steuerpflichtigeBezuege", FieldErrorCode.Required),
                ("anrechenbareLohnsteuer", FieldErrorCode.Required),
            },
            Errors(empty));
    }

    [TestMethod]
    public void Validate_OnlyTheRequiredFields_IsEnough_AndTheRestCountsAsZero()
    {
        var knapp = new LohnzettelData(
            2025, "Muster-Krankenkasse", LohnzettelArt.Krankenkasse, new DateOnly(2025, 10, 6), new DateOnly(2025, 10, 31),
            812.44m, null, null, null, null, null, 812.44m, 61.10m, null, null, null, null, null, null);

        var lohnzettel = Lohnzettel.Create(Guid.CreateVersion7(), MandantId, knapp, DateTimeOffset.UnixEpoch);

        Assert.IsEmpty(Lohnzettel.Validate(knapp));
        Assert.AreEqual(
            (0m, 0m, 0m, 0m, 0m, 0m, 0m, 0, 0m),
            (lohnzettel.SteuerfreieBezuege, lohnzettel.SonstigeBezuege, lohnzettel.SvBeitraegeSonstigeBezuege, lohnzettel.SvBeitraegeLaufendeBezuege,
                lohnzettel.UebrigeAbzuege, lohnzettel.Pendlerpauschale, lohnzettel.Pendlereuro, lohnzettel.HomeofficeTage, lohnzettel.HomeofficePauschaleArbeitgeber));
        Assert.IsNull(lohnzettel.Notiz);
    }

    [TestMethod]
    public void Validate_TextsAndKind_AreCheckedForLengthAndKnownValues()
    {
        var data = Ganzjaehrig() with
        {
            BezugsauszahlendeStelle = new string('x', Limits.Text + 1),
            Art = (LohnzettelArt)99,
            Notiz = new string('n', Limits.Note + 1),
        };

        CollectionAssert.AreEquivalent(
            new[] { ("bezugsauszahlendeStelle", FieldErrorCode.TooLong), ("art", FieldErrorCode.InvalidValue), ("notiz", FieldErrorCode.TooLong) },
            Errors(data));
    }

    [TestMethod]
    [DataRow(1999)]
    [DataRow(2101)]
    public void Validate_AYearOutsideTheRange_IsInvalidYear_AndTheDaysAreNotComparedToIt(int jahr)
    {
        CollectionAssert.AreEquivalent(new[] { ("jahr", FieldErrorCode.InvalidYear) }, Errors(Ganzjaehrig() with { Jahr = jahr }));
    }

    [TestMethod]
    public void Validate_DaysOutsideTheYear_AreOutOfRange()
    {
        var data = Ganzjaehrig() with { Von = new DateOnly(2024, 12, 31), Bis = new DateOnly(2026, 1, 1) };

        CollectionAssert.AreEquivalent(new[] { ("von", FieldErrorCode.OutOfRange), ("bis", FieldErrorCode.OutOfRange) }, Errors(data));
    }

    [TestMethod]
    public void Validate_ADayOutsideTheSupportedYears_IsInvalidYear()
    {
        var data = Ganzjaehrig() with { Von = new DateOnly(1999, 12, 31) };

        CollectionAssert.AreEquivalent(new[] { ("von", FieldErrorCode.InvalidYear) }, Errors(data));
    }

    [TestMethod]
    public void Validate_BisBeforeVon_IsInconsistent_TheSameDayIsFine()
    {
        var verkehrt = Ganzjaehrig() with { Von = new DateOnly(2025, 6, 30), Bis = new DateOnly(2025, 6, 1), HomeofficeTage = 0 };
        var einTag = Ganzjaehrig() with { Von = new DateOnly(2025, 6, 30), Bis = new DateOnly(2025, 6, 30), HomeofficeTage = 1 };

        CollectionAssert.AreEquivalent(new[] { ("bis", FieldErrorCode.Inconsistent) }, Errors(verkehrt));
        Assert.IsEmpty(Errors(einTag));
    }

    [TestMethod]
    [DataRow("bruttobezuege")]
    [DataRow("steuerfreieBezuege")]
    [DataRow("sonstigeBezuege")]
    [DataRow("svBeitraegeSonstigeBezuege")]
    [DataRow("svBeitraegeLaufendeBezuege")]
    [DataRow("uebrigeAbzuege")]
    [DataRow("steuerpflichtigeBezuege")]
    [DataRow("anrechenbareLohnsteuer")]
    [DataRow("pendlerpauschale")]
    [DataRow("pendlereuro")]
    [DataRow("homeofficePauschaleArbeitgeber")]
    public void Validate_EachAmount_IsNeverNegative_AndInWholeCents(string field)
    {
        CollectionAssert.AreEquivalent(new[] { (field, FieldErrorCode.OutOfRange) }, Errors(WithAmount(field, -0.01m)));
        CollectionAssert.AreEquivalent(new[] { (field, FieldErrorCode.NotWholeCents) }, Errors(WithAmount(field, 12.345m)));
        Assert.IsEmpty(Errors(WithAmount(field, field == "bruttobezuege" ? 28_637.48m : 0m)), "Zero is a valid amount (and 210 may equal 245).");
    }

    [TestMethod]
    public void Validate_AnAmountOfOneHundredBillion_IsOutOfRange()
    {
        CollectionAssert.AreEquivalent(new[] { ("pendlereuro", FieldErrorCode.OutOfRange) }, Errors(Ganzjaehrig() with { Pendlereuro = 100_000_000_000m }));
    }

    [TestMethod]
    public void Validate_SteuerpflichtigeBezuegeAboveBruttobezuege_IsInconsistent()
    {
        var data = Ganzjaehrig() with { SteuerpflichtigeBezuege = 41_250.01m };

        CollectionAssert.AreEquivalent(new[] { ("steuerpflichtigeBezuege", FieldErrorCode.Inconsistent) }, Errors(data));
    }

    [TestMethod]
    public void Validate_SteuerpflichtigeBezuege_AreNotComparedWhileOneOfTheTwoIsWrong()
    {
        var data = Ganzjaehrig() with { Bruttobezuege = -1m };

        CollectionAssert.AreEquivalent(new[] { ("bruttobezuege", FieldErrorCode.OutOfRange) }, Errors(data));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(367)]
    public void Validate_HomeofficeTageOutsideZeroTo366_AreOutOfRange(int tage)
    {
        CollectionAssert.AreEquivalent(new[] { ("homeofficeTage", FieldErrorCode.OutOfRange) }, Errors(Ganzjaehrig() with { HomeofficeTage = tage }));
    }

    [TestMethod]
    public void Validate_MoreHomeofficeTageThanThePeriodHasDays_IsInconsistent()
    {
        var maerz = Ganzjaehrig() with { Von = new DateOnly(2025, 3, 1), Bis = new DateOnly(2025, 3, 31) };

        CollectionAssert.AreEquivalent(new[] { ("homeofficeTage", FieldErrorCode.Inconsistent) }, Errors(maerz with { HomeofficeTage = 32 }));
        Assert.IsEmpty(Errors(maerz with { HomeofficeTage = 31 }));
        Assert.IsEmpty(Errors(Ganzjaehrig() with { HomeofficeTage = 365 }));
    }

    [TestMethod]
    public void Validate_ALeapYear_Has366Days()
    {
        var schaltjahr = Ganzjaehrig() with { Jahr = 2028, Von = new DateOnly(2028, 1, 1), Bis = new DateOnly(2028, 12, 31), HomeofficeTage = 366 };

        Assert.IsEmpty(Errors(schaltjahr));
        CollectionAssert.AreEquivalent(new[] { ("homeofficeTage", FieldErrorCode.Inconsistent) }, Errors(Ganzjaehrig() with { HomeofficeTage = 366 }));
    }

    [TestMethod]
    public void Create_KeepsEveryField_TrimsTheTexts_AndNamesItByYearAndOffice()
    {
        var belegId = Guid.CreateVersion7();
        var data = Ganzjaehrig() with { BezugsauszahlendeStelle = "  Beispiel Werkstätten GmbH ", BelegId = belegId, Notiz = " Ausdruck vom Februar. " };

        var lohnzettel = Lohnzettel.Create(Guid.CreateVersion7(), MandantId, data, DateTimeOffset.UnixEpoch);

        Assert.AreEqual(Ganzjaehrig() with { BelegId = belegId }, lohnzettel.ToData());
        Assert.AreEqual((MandantId, 0, DateTimeOffset.UnixEpoch), (lohnzettel.MandantId, lohnzettel.Version, lohnzettel.CreatedAt));
        Assert.AreEqual("Lohnzettel 2025, Beispiel Werkstätten GmbH", lohnzettel.DisplayLabel);
    }

    [TestMethod]
    public void Create_AnInvalidInput_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Lohnzettel.Create(Guid.CreateVersion7(), MandantId, Ganzjaehrig() with { Bruttobezuege = null }, DateTimeOffset.UnixEpoch));
        Assert.ThrowsExactly<ArgumentException>(() => Lohnzettel.Create(Guid.Empty, MandantId, Ganzjaehrig(), DateTimeOffset.UnixEpoch));
        Assert.ThrowsExactly<ArgumentException>(() => Lohnzettel.Create(Guid.CreateVersion7(), Guid.Empty, Ganzjaehrig(), DateTimeOffset.UnixEpoch));
    }

    [TestMethod]
    public void Change_TakesTheNewFigures_AndRaisesTheVersion_AnInvalidOneChangesNothing()
    {
        var lohnzettel = Lohnzettel.Create(Guid.CreateVersion7(), MandantId, Ganzjaehrig(), DateTimeOffset.UnixEpoch);

        lohnzettel.Change(Ganzjaehrig() with { AnrechenbareLohnsteuer = 3_900.00m, HomeofficeTage = 60 });
        Assert.ThrowsExactly<ArgumentException>(() => lohnzettel.Change(Ganzjaehrig() with { HomeofficeTage = 400 }));

        Assert.AreEqual((3_900.00m, 60, 1), (lohnzettel.AnrechenbareLohnsteuer, lohnzettel.HomeofficeTage, lohnzettel.Version));
    }

    private static LohnzettelData WithAmount(string field, decimal value)
    {
        var data = Ganzjaehrig();
        return field switch
        {
            "bruttobezuege" => data with { Bruttobezuege = value },
            "steuerfreieBezuege" => data with { SteuerfreieBezuege = value },
            "sonstigeBezuege" => data with { SonstigeBezuege = value },
            "svBeitraegeSonstigeBezuege" => data with { SvBeitraegeSonstigeBezuege = value },
            "svBeitraegeLaufendeBezuege" => data with { SvBeitraegeLaufendeBezuege = value },
            "uebrigeAbzuege" => data with { UebrigeAbzuege = value },
            "steuerpflichtigeBezuege" => data with { SteuerpflichtigeBezuege = value },
            "anrechenbareLohnsteuer" => data with { AnrechenbareLohnsteuer = value },
            "pendlerpauschale" => data with { Pendlerpauschale = value },
            "pendlereuro" => data with { Pendlereuro = value },
            "homeofficePauschaleArbeitgeber" => data with { HomeofficePauschaleArbeitgeber = value },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Not an amount of the Lohnzettel."),
        };
    }
}
