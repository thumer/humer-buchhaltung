using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Stammdaten;

public enum Gewinnermittlung
{
    /// <summary>No business income is determined, for example for an Arbeitnehmerveranlagung.</summary>
    Keine,

    EinnahmenAusgabenRechnung,
    Basispauschalierung,
}

public enum UmsatzsteuerStatus
{
    /// <summary>Not an Unternehmer in the sense of the Umsatzsteuergesetz.</summary>
    KeinUnternehmer,

    /// <summary>Kleinunternehmerbefreiung: invoices without Umsatzsteuer, no Vorsteuer.</summary>
    Kleinunternehmer,

    Regelbesteuerung,
}

public enum UvaZeitraum
{
    Keiner,
    Monat,
    Quartal,
}

/// <summary>A Steuerprofil as entered. <see cref="Versteuerungsart"/> came later; omitted, it is the Istbesteuerung.</summary>
public sealed record SteuerprofilData(
    DateOnly? ValidFrom,
    Gewinnermittlung? Gewinnermittlung,
    UmsatzsteuerStatus? Umsatzsteuer,
    bool VerzichtAufKleinunternehmerbefreiung,
    UvaZeitraum? UvaZeitraum,
    string? Note,
    Versteuerungsart? Versteuerungsart = null);

/// <summary>
/// How a Mandant is taxed from a given day on. A change (for example leaving the
/// Kleinunternehmerbefreiung) is a new profile with its own start date; earlier periods keep theirs.
/// </summary>
public sealed class Steuerprofil : IStammdaten<Steuerprofil, SteuerprofilData>
{
    private Steuerprofil()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public Gewinnermittlung Gewinnermittlung { get; private set; }

    public UmsatzsteuerStatus Umsatzsteuer { get; private set; }

    /// <summary>
    /// The turnover would allow the Kleinunternehmerbefreiung, but it was waived in order to
    /// deduct Vorsteuer. The waiver binds for five years.
    /// </summary>
    public bool VerzichtAufKleinunternehmerbefreiung { get; private set; }

    public UvaZeitraum UvaZeitraum { get; private set; }

    /// <summary>
    /// Whether the Umsatzsteuer arises with the payment (Istbesteuerung, the default and how small
    /// businesses like the PV-Firma book) or with the service (Sollbesteuerung). Decides the
    /// Voranmeldungszeitraum of a Buchung (<see cref="Periodenzuordnung.UmsatzsteuerStichtag"/>).
    /// </summary>
    public Versteuerungsart Versteuerungsart { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => $"Steuerprofil ab {ValidFrom:dd.MM.yyyy}";

    /// <summary>Newest first.</summary>
    public string SortKey => (DateOnly.MaxValue.DayNumber - ValidFrom.DayNumber).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

    public static string? UniqueField => "validFrom";

    public static IReadOnlyList<FieldError> Validate(SteuerprofilData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Given("validFrom", data.ValidFrom)
            .Defined("gewinnermittlung", data.Gewinnermittlung)
            .Defined("umsatzsteuer", data.Umsatzsteuer)
            .Defined("uvaZeitraum", data.UvaZeitraum)
            .Optional("note", data.Note, Limits.Note);

        if (data.Versteuerungsart is { } versteuerungsart && !Enum.IsDefined(versteuerungsart))
        {
            check.Add("versteuerungsart", FieldErrorCode.InvalidValue);
        }

        if (data.VerzichtAufKleinunternehmerbefreiung && data.Umsatzsteuer is not UmsatzsteuerStatus.Regelbesteuerung)
        {
            // Whoever waives the exemption is taxed regularly.
            check.Add("verzichtAufKleinunternehmerbefreiung", FieldErrorCode.Inconsistent);
        }

        if (data.Umsatzsteuer is UmsatzsteuerStatus.KeinUnternehmer or UmsatzsteuerStatus.Kleinunternehmer
            && data.UvaZeitraum is Stammdaten.UvaZeitraum.Monat or Stammdaten.UvaZeitraum.Quartal)
        {
            // Without Umsatzsteuer there is no Umsatzsteuervoranmeldung.
            check.Add("uvaZeitraum", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(SteuerprofilData data) => [];

    public static Steuerprofil Create(Guid id, Guid mandantId, SteuerprofilData data)
    {
        var profile = new Steuerprofil { Id = id, MandantId = mandantId };
        profile.Apply(data);
        return profile;
    }

    public void Apply(SteuerprofilData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ValidFrom = data.ValidFrom!.Value;
        Gewinnermittlung = data.Gewinnermittlung!.Value;
        Umsatzsteuer = data.Umsatzsteuer!.Value;
        VerzichtAufKleinunternehmerbefreiung = data.VerzichtAufKleinunternehmerbefreiung;
        UvaZeitraum = data.UvaZeitraum!.Value;
        Note = Checker.Clean(data.Note);
        Versteuerungsart = data.Versteuerungsart ?? Versteuerungsart.Istbesteuerung;
    }

    public SteuerprofilData ToData() =>
        new(ValidFrom, Gewinnermittlung, Umsatzsteuer, VerzichtAufKleinunternehmerbefreiung, UvaZeitraum, Note, Versteuerungsart);

    /// <summary>
    /// The profile that applies on <paramref name="day"/>: the one that started last on or before it.
    /// Null when the Mandant has no profile yet that early.
    /// </summary>
    public static Steuerprofil? ValidOn(IEnumerable<Steuerprofil> profiles, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return profiles.Where(profile => profile.ValidFrom <= day).MaxBy(profile => profile.ValidFrom);
    }

    /// <summary>
    /// Whether the Mandant determines a profit in <paramref name="jahr"/>: a profile in force during the year (the one valid on
    /// 1 January and every one starting later in the year) has a Gewinnermittlung. Null when the Mandant has no profile at
    /// all; then the kind of Mandant decides (everything but a Privatperson), as the menu does (<c>src/app/bereiche.ts</c>).
    /// </summary>
    public static bool? GewinnermittlungImJahr(IEnumerable<Steuerprofil> profiles, int jahr)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var alle = profiles.ToList();
        if (alle.Count == 0)
        {
            return null;
        }

        var beginn = new DateOnly(jahr, 1, 1);
        var ende = new DateOnly(jahr, 12, 31);
        var bisher = ValidOn(alle, beginn);
        return alle.Where(profil => profil.ValidFrom > beginn && profil.ValidFrom <= ende).Append(bisher).OfType<Steuerprofil>()
            .Any(profil => profil.Gewinnermittlung != Gewinnermittlung.Keine);
    }

    /// <summary>
    /// The Versteuerungsart on <paramref name="day"/>; without a profile for that day the Istbesteuerung,
    /// which is the legal default for the small businesses kept here.
    /// </summary>
    public static Versteuerungsart VersteuerungsartOn(IEnumerable<Steuerprofil> profiles, DateOnly day) =>
        ValidOn(profiles, day)?.Versteuerungsart ?? Versteuerungsart.Istbesteuerung;
}
