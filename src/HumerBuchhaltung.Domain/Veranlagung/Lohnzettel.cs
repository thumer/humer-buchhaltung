using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>Who paid the Bezüge of a Lohnzettel (L 16).</summary>
public enum LohnzettelArt
{
    /// <summary>An employer: salary or wages from an employment.</summary>
    Arbeitgeber,

    /// <summary>A health insurance fund paying Krankengeld or similar under § 69 Abs. 2 EStG.</summary>
    Krankenkasse,

    /// <summary>The Arbeitsmarktservice or the Bauarbeiter-Urlaubs- und Abfertigungskasse paying under § 69 EStG.</summary>
    Arbeitsmarktservice,

    /// <summary>A pension fund or the pension insurance.</summary>
    Pension,

    /// <summary>Any other office that pays Bezüge and transmits a Lohnzettel.</summary>
    Sonstige,
}

/// <summary>
/// A Lohnzettel as entered. The amounts are those printed on the L 16; an optional amount left out counts as 0 €, as an empty
/// field of the form does. <see cref="Bruttobezuege"/>, <see cref="SteuerpflichtigeBezuege"/> and
/// <see cref="AnrechenbareLohnsteuer"/> are required, because the Veranlagung builds on them.
/// </summary>
public sealed record LohnzettelData(
    int? Jahr,
    string? BezugsauszahlendeStelle,
    LohnzettelArt? Art,
    DateOnly? Von,
    DateOnly? Bis,
    decimal? Bruttobezuege,
    decimal? SteuerfreieBezuege,
    decimal? SonstigeBezuege,
    decimal? SvBeitraegeSonstigeBezuege,
    decimal? SvBeitraegeLaufendeBezuege,
    decimal? UebrigeAbzuege,
    decimal? SteuerpflichtigeBezuege,
    decimal? AnrechenbareLohnsteuer,
    decimal? Pendlerpauschale,
    decimal? Pendlereuro,
    int? HomeofficeTage,
    decimal? HomeofficePauschaleArbeitgeber,
    Guid? BelegId,
    string? Notiz);

/// <summary>
/// The yearly Lohnzettel (L 16) of one paying office for one period of a Veranlagungsjahr, as the person copies it from the
/// paper or PDF the office sent: the Kennzahlen the office transmitted to the tax office, and what later rules of the
/// Arbeitnehmerveranlagung depend on (Homeoffice days, the Homeoffice-Pauschale the employer paid, Pendlerpauschale, several
/// offices in one year). The office transmits the same figures to the tax office; this copy is for comparing and for those
/// rules, never a report of its own.
/// </summary>
/// <remarks>
/// <para>
/// Two Lohnzettel of the same office in one year are two rows (one per period of employment). <see cref="BelegId"/> names the
/// Beleg that is the PDF or photo of this Lohnzettel: while it does, that Beleg counts as zugeordnet and waits for no Buchung.
/// </para>
/// <para>
/// <see cref="Version"/> grows with every change and guards against lost updates.
/// </para>
/// </remarks>
public sealed class Lohnzettel : IBuchhaltungsdaten
{
    /// <summary>Telearbeitstage of a year; a leap year has 366 days.</summary>
    public const int MaxHomeofficeTage = 366;

    private Lohnzettel()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>The Veranlagungsjahr the Lohnzettel is for; <see cref="Von"/> and <see cref="Bis"/> lie in it.</summary>
    public int Jahr { get; private set; }

    /// <summary>The bezugsauszahlende Stelle as printed on the Lohnzettel: employer, health insurance fund, AMS, pension office.</summary>
    public string BezugsauszahlendeStelle { get; private set; } = string.Empty;

    public LohnzettelArt Art { get; private set; }

    /// <summary>First day of the period the Lohnzettel covers.</summary>
    public DateOnly Von { get; private set; }

    /// <summary>Last day of the period the Lohnzettel covers; not before <see cref="Von"/>.</summary>
    public DateOnly Bis { get; private set; }

    /// <summary>Kennzahl 210: Bruttobezüge.</summary>
    public decimal Bruttobezuege { get; private set; }

    /// <summary>Kennzahl 215: steuerfreie Bezüge, as printed on the Lohnzettel.</summary>
    public decimal SteuerfreieBezuege { get; private set; }

    /// <summary>Kennzahl 220: sonstige Bezüge (13th and 14th salary) within the Jahressechstel, before Sozialversicherung.</summary>
    public decimal SonstigeBezuege { get; private set; }

    /// <summary>Kennzahl 225: Sozialversicherungsbeiträge on the sonstigen Bezüge of Kennzahl 220.</summary>
    public decimal SvBeitraegeSonstigeBezuege { get; private set; }

    /// <summary>Kennzahl 230: Sozialversicherungsbeiträge on the laufenden Bezüge.</summary>
    public decimal SvBeitraegeLaufendeBezuege { get; private set; }

    /// <summary>Kennzahl 243: übrige Abzüge, as printed on the Lohnzettel.</summary>
    public decimal UebrigeAbzuege { get; private set; }

    /// <summary>Kennzahl 245: steuerpflichtige Bezüge, the base of the Lohnsteuer of the laufenden Bezüge. Never above Kennzahl 210.</summary>
    public decimal SteuerpflichtigeBezuege { get; private set; }

    /// <summary>Kennzahl 260: anrechenbare (einbehaltene) Lohnsteuer.</summary>
    public decimal AnrechenbareLohnsteuer { get; private set; }

    /// <summary>The Pendlerpauschale the employer considered, for the year.</summary>
    public decimal Pendlerpauschale { get; private set; }

    /// <summary>The Pendlereuro the employer considered, for the year.</summary>
    public decimal Pendlereuro { get; private set; }

    /// <summary>
    /// Days worked at home in the period: „Homeoffice-Tage“ on the Lohnzettel up to 2024, „Telearbeitstage“ from 2025. One
    /// field for both names; the rules of the year decide what the days count for.
    /// </summary>
    public int HomeofficeTage { get; private set; }

    /// <summary>
    /// The Homeoffice- or Telearbeitspauschale the employer paid tax-free in the period; what is left up to the limit of the
    /// year can be claimed as Werbungskosten.
    /// </summary>
    public decimal HomeofficePauschaleArbeitgeber { get; private set; }

    /// <summary>The Beleg of the same Mandant that is the PDF or photo of this Lohnzettel, if laid to it.</summary>
    public Guid? BelegId { get; private set; }

    public string? Notiz { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Lohnzettel {Jahr}, {BezugsauszahlendeStelle}");

    /// <summary>
    /// The errors of an input, field by field: required values, dates within the year and in order, amounts in whole cents
    /// and not negative, Kennzahl 245 not above Kennzahl 210, Homeoffice days within the period. Whether
    /// <see cref="LohnzettelData.BelegId"/> names a Beleg that may be laid to the Lohnzettel decides the service.
    /// </summary>
    public static IReadOnlyList<FieldError> Validate(LohnzettelData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("bezugsauszahlendeStelle", data.BezugsauszahlendeStelle, Limits.Text)
            .Defined("art", data.Art)
            .Optional("notiz", data.Notiz, Limits.Note);

        if (data.Jahr is not { } jahr)
        {
            check.Add("jahr", FieldErrorCode.Required);
        }
        else
        {
            check.Year("jahr", jahr);
        }

        var jahrGueltig = data.Jahr is >= 2000 and <= 2100;
        Tag(check, "von", data.Von, jahrGueltig ? data.Jahr : null);
        Tag(check, "bis", data.Bis, jahrGueltig ? data.Jahr : null);
        if (data is { Von: { } von, Bis: { } bis } && bis < von)
        {
            check.Add("bis", FieldErrorCode.Inconsistent);
        }

        Betrag(check, "bruttobezuege", data.Bruttobezuege, required: true);
        Betrag(check, "steuerfreieBezuege", data.SteuerfreieBezuege, required: false);
        Betrag(check, "sonstigeBezuege", data.SonstigeBezuege, required: false);
        Betrag(check, "svBeitraegeSonstigeBezuege", data.SvBeitraegeSonstigeBezuege, required: false);
        Betrag(check, "svBeitraegeLaufendeBezuege", data.SvBeitraegeLaufendeBezuege, required: false);
        Betrag(check, "uebrigeAbzuege", data.UebrigeAbzuege, required: false);
        Betrag(check, "steuerpflichtigeBezuege", data.SteuerpflichtigeBezuege, required: true);
        Betrag(check, "anrechenbareLohnsteuer", data.AnrechenbareLohnsteuer, required: true);
        Betrag(check, "pendlerpauschale", data.Pendlerpauschale, required: false);
        Betrag(check, "pendlereuro", data.Pendlereuro, required: false);
        Betrag(check, "homeofficePauschaleArbeitgeber", data.HomeofficePauschaleArbeitgeber, required: false);

        // Kennzahl 245 is what remains of Kennzahl 210 after deductions; it cannot be more.
        if (data is { SteuerpflichtigeBezuege: { } steuerpflichtig, Bruttobezuege: { } brutto }
            && steuerpflichtig > brutto
            && !check.Errors.Any(error => error.Field is "steuerpflichtigeBezuege" or "bruttobezuege"))
        {
            check.Add("steuerpflichtigeBezuege", FieldErrorCode.Inconsistent);
        }

        if (data.HomeofficeTage is < 0 or > MaxHomeofficeTage)
        {
            check.Add("homeofficeTage", FieldErrorCode.OutOfRange);
        }
        else if (data is { HomeofficeTage: { } tage, Von: { } beginn, Bis: { } ende } && ende >= beginn && tage > ende.DayNumber - beginn.DayNumber + 1)
        {
            check.Add("homeofficeTage", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public static Lohnzettel Create(Guid id, Guid mandantId, LohnzettelData data, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Lohnzettel needs its ID and its Mandant.", nameof(id));
        }

        ThrowIfInvalid(Validate(data));
        var lohnzettel = new Lohnzettel { Id = id, MandantId = mandantId, CreatedAt = createdAt };
        lohnzettel.Apply(data);
        return lohnzettel;
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public void Change(LohnzettelData data)
    {
        ThrowIfInvalid(Validate(data));
        Apply(data);
        Version++;
    }

    public LohnzettelData ToData() =>
        new(
            Jahr,
            BezugsauszahlendeStelle,
            Art,
            Von,
            Bis,
            Bruttobezuege,
            SteuerfreieBezuege,
            SonstigeBezuege,
            SvBeitraegeSonstigeBezuege,
            SvBeitraegeLaufendeBezuege,
            UebrigeAbzuege,
            SteuerpflichtigeBezuege,
            AnrechenbareLohnsteuer,
            Pendlerpauschale,
            Pendlereuro,
            HomeofficeTage,
            HomeofficePauschaleArbeitgeber,
            BelegId,
            Notiz);

    /// <summary>A day of the year; with <paramref name="jahr"/> known, it must lie in it.</summary>
    private static void Tag(Checker check, string field, DateOnly? value, int? jahr)
    {
        var errors = check.Errors.Count;
        check.Day(field, value, required: true);
        if (check.Errors.Count == errors && value is { } tag && jahr is { } year && tag.Year != year)
        {
            check.Add(field, FieldErrorCode.OutOfRange);
        }
    }

    /// <summary>An amount of the Lohnzettel: not negative, whole cents.</summary>
    private static void Betrag(Checker check, string field, decimal? value, bool required)
    {
        if (value is < 0m)
        {
            check.Add(field, FieldErrorCode.OutOfRange);
            return;
        }

        check.Money(field, value, required);
    }

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The Lohnzettel is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }

    private void Apply(LohnzettelData data)
    {
        Jahr = data.Jahr!.Value;
        BezugsauszahlendeStelle = Checker.Clean(data.BezugsauszahlendeStelle)!;
        Art = data.Art!.Value;
        Von = data.Von!.Value;
        Bis = data.Bis!.Value;
        Bruttobezuege = data.Bruttobezuege!.Value;
        SteuerfreieBezuege = data.SteuerfreieBezuege ?? 0m;
        SonstigeBezuege = data.SonstigeBezuege ?? 0m;
        SvBeitraegeSonstigeBezuege = data.SvBeitraegeSonstigeBezuege ?? 0m;
        SvBeitraegeLaufendeBezuege = data.SvBeitraegeLaufendeBezuege ?? 0m;
        UebrigeAbzuege = data.UebrigeAbzuege ?? 0m;
        SteuerpflichtigeBezuege = data.SteuerpflichtigeBezuege!.Value;
        AnrechenbareLohnsteuer = data.AnrechenbareLohnsteuer!.Value;
        Pendlerpauschale = data.Pendlerpauschale ?? 0m;
        Pendlereuro = data.Pendlereuro ?? 0m;
        HomeofficeTage = data.HomeofficeTage ?? 0;
        HomeofficePauschaleArbeitgeber = data.HomeofficePauschaleArbeitgeber ?? 0m;
        BelegId = data.BelegId;
        Notiz = Checker.Clean(data.Notiz);
    }
}
