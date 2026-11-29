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

public sealed record SteuerprofilData(
    DateOnly? ValidFrom,
    Gewinnermittlung? Gewinnermittlung,
    UmsatzsteuerStatus? Umsatzsteuer,
    bool VerzichtAufKleinunternehmerbefreiung,
    UvaZeitraum? UvaZeitraum,
    string? Note);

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
    }

    public SteuerprofilData ToData() =>
        new(ValidFrom, Gewinnermittlung, Umsatzsteuer, VerzichtAufKleinunternehmerbefreiung, UvaZeitraum, Note);
}
