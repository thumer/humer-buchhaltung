namespace HumerBuchhaltung.Domain.Stammdaten;

public sealed record MandantStammdatenData(
    string? OfficialName,
    string? LegalForm,
    string? Street,
    string? PostalCode,
    string? City,
    string? Phone,
    string? Email,
    string? Steuernummer,
    string? Uid,
    string? Gln,
    string? Finanzamt,
    DateOnly? FoundedOn,
    string? Note);

/// <summary>
/// What a Mandant is called towards the tax office and on invoices: official name, address,
/// Steuernummer, UID. Exactly one record per Mandant; its key is the Mandant's ID. Unlike the
/// plain name of the Mandant it is only visible to people with access.
/// </summary>
public sealed class MandantStammdaten : IStammdaten<MandantStammdaten, MandantStammdatenData>
{
    private MandantStammdaten()
    {
    }

    /// <summary>Same value as <see cref="MandantId"/>.</summary>
    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string? OfficialName { get; private set; }

    public string? LegalForm { get; private set; }

    public string? Street { get; private set; }

    public string? PostalCode { get; private set; }

    public string? City { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? Steuernummer { get; private set; }

    public string? Uid { get; private set; }

    public string? Gln { get; private set; }

    public string? Finanzamt { get; private set; }

    public DateOnly? FoundedOn { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => OfficialName ?? "Stammdaten";

    public static MandantStammdatenData Empty { get; } =
        new(null, null, null, null, null, null, null, null, null, null, null, null, null);

    public static IReadOnlyList<FieldError> Validate(MandantStammdatenData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Optional("officialName", data.OfficialName, Limits.Text)
            .Optional("legalForm", data.LegalForm, Limits.Name)
            .Optional("street", data.Street, Limits.Text)
            .PostalCode("postalCode", data.PostalCode)
            .Optional("city", data.City, Limits.Name)
            .Optional("phone", data.Phone, Limits.Number)
            .Email("email", data.Email)
            .Optional("steuernummer", data.Steuernummer, Limits.Number)
            .Uid("uid", data.Uid)
            .Gln("gln", data.Gln)
            .Optional("finanzamt", data.Finanzamt, Limits.Name)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(MandantStammdatenData data) => [];

    public static MandantStammdaten Create(Guid id, Guid mandantId, MandantStammdatenData data)
    {
        if (id != mandantId)
        {
            throw new ArgumentException("The Stammdaten of a Mandant carry the Mandant's ID.", nameof(id));
        }

        var stammdaten = new MandantStammdaten { Id = id, MandantId = mandantId };
        stammdaten.Apply(data);
        return stammdaten;
    }

    public void Apply(MandantStammdatenData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        OfficialName = Checker.Clean(data.OfficialName);
        LegalForm = Checker.Clean(data.LegalForm);
        Street = Checker.Clean(data.Street);
        PostalCode = Checker.Clean(data.PostalCode);
        City = Checker.Clean(data.City);
        Phone = Checker.Clean(data.Phone);
        Email = Checker.Clean(data.Email);
        Steuernummer = Checker.Clean(data.Steuernummer);
        Uid = Checker.Compact(data.Uid);
        Gln = Checker.Compact(data.Gln);
        Finanzamt = Checker.Clean(data.Finanzamt);
        FoundedOn = data.FoundedOn;
        Note = Checker.Clean(data.Note);
    }

    public MandantStammdatenData ToData() =>
        new(OfficialName, LegalForm, Street, PostalCode, City, Phone, Email, Steuernummer, Uid, Gln, Finanzamt, FoundedOn, Note);
}
