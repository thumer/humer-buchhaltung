using System.Globalization;

namespace HumerBuchhaltung.Domain.Stammdaten;

/// <summary>A period of the exemption as entered: from (required), until (optional, open-ended without), a note.</summary>
public sealed record GsvgAusnahmeData(DateOnly? Von, DateOnly? Bis, string? Note);

/// <summary>
/// The person behind the Mandant is exempt from the GSVG pension and health insurance as a small self-employed person
/// (§ 4 Abs. 1 Z 7 GSVG, „Kleinunternehmerregelung“ of the SVS; the accident insurance stays): from <see cref="Von"/>, until
/// <see cref="Bis"/> or open-ended. This is about social insurance, not tax, so it is a kind of its own beside the
/// Steuerprofil. The exemption holds only while the yearly income and turnover stay within the limits of the rule set
/// (<see cref="Sozialversicherung.GsvgAusnahmegrenzen"/>); the application watches them for every year a period touches.
/// </summary>
public sealed class GsvgAusnahme : IStammdaten<GsvgAusnahme, GsvgAusnahmeData>
{
    private GsvgAusnahme()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public DateOnly Von { get; private set; }

    /// <summary>The last day of the exemption; null while it lasts.</summary>
    public DateOnly? Bis { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Bis is { } bis
        ? string.Create(CultureInfo.InvariantCulture, $"Ausnahme von der Pflichtversicherung {Von:dd.MM.yyyy} bis {bis:dd.MM.yyyy}")
        : string.Create(CultureInfo.InvariantCulture, $"Ausnahme von der Pflichtversicherung ab {Von:dd.MM.yyyy}");

    /// <summary>Newest first.</summary>
    public string SortKey => (DateOnly.MaxValue.DayNumber - Von.DayNumber).ToString("D8", CultureInfo.InvariantCulture);

    public static string? UniqueField => "von";

    public static IReadOnlyList<FieldError> Validate(GsvgAusnahmeData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Given("von", data.Von)
            .Day("von", data.Von, required: false)
            .Day("bis", data.Bis, required: false)
            .Optional("note", data.Note, Limits.Note);
        if (data is { Von: { } von, Bis: { } bis } && bis < von)
        {
            check.Add("bis", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(GsvgAusnahmeData data) => [];

    public static GsvgAusnahme Create(Guid id, Guid mandantId, GsvgAusnahmeData data)
    {
        var ausnahme = new GsvgAusnahme { Id = id, MandantId = mandantId };
        ausnahme.Apply(data);
        return ausnahme;
    }

    public void Apply(GsvgAusnahmeData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Von = data.Von!.Value;
        Bis = data.Bis;
        Note = Checker.Clean(data.Note);
    }

    public GsvgAusnahmeData ToData() => new(Von, Bis, Note);

    /// <summary>Whether the period touches <paramref name="jahr"/>: the limits are yearly, so any day of exemption in a year counts.</summary>
    public bool GiltIm(int jahr) => Von <= new DateOnly(jahr, 12, 31) && (Bis is not { } bis || bis >= new DateOnly(jahr, 1, 1));
}
