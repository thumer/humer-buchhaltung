namespace HumerBuchhaltung.Domain.Stammdaten;

public sealed record GeschaeftspartnerData(
    string? Name,
    string? Uid,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    bool IsCustomer,
    bool IsSupplier,
    string? Email,
    IReadOnlyList<string>? Ibans,
    IReadOnlyList<string>? SenderAddresses,
    Guid? DefaultKategorieId,
    string? Note,
    string? DefaultSteuerschluessel = null,
    string? AddressAddition = null);

/// <summary>
/// Someone the Mandant buys from or sells to. IBANs and sender addresses are how incoming
/// bank lines and e-mails are recognised as belonging to this partner.
/// </summary>
public sealed class Geschaeftspartner : IStammdaten<Geschaeftspartner, GeschaeftspartnerData>
{
    public const int MaxRecognitionEntries = 20;

    private Geschaeftspartner()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Uid { get; private set; }

    /// <summary>A line between name and street, for example „z. Hd. Buchhaltung“ or a department; printed on invoices.</summary>
    public string? AddressAddition { get; private set; }

    public string? Street { get; private set; }

    public string? PostalCode { get; private set; }

    public string? City { get; private set; }

    /// <summary>Two letters as in ISO 3166. Decides, together with the UID, how Umsatzsteuer is treated.</summary>
    public string Country { get; private set; } = "AT";

    public bool IsCustomer { get; private set; }

    public bool IsSupplier { get; private set; }

    public string? Email { get; private set; }

    public IReadOnlyList<string> Ibans { get; private set; } = [];

    public IReadOnlyList<string> SenderAddresses { get; private set; } = [];

    /// <summary>Suggested for new Buchungen with this partner.</summary>
    public Guid? DefaultKategorieId { get; private set; }

    /// <summary>Suggested for new Buchungen with this partner: the stable code of a tax key, for example "RC".</summary>
    public string? DefaultSteuerschluessel { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Name;

    public static IReadOnlyList<FieldError> Validate(GeschaeftspartnerData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("name", data.Name, Limits.Text)
            .Uid("uid", data.Uid)
            .Optional("addressAddition", data.AddressAddition, Limits.Text)
            .Optional("street", data.Street, Limits.Text)
            .PostalCode("postalCode", data.PostalCode)
            .Optional("city", data.City, Limits.Name)
            .Country("country", data.Country)
            .Email("email", data.Email)
            .Optional("note", data.Note, Limits.Note);

        var ibans = data.Ibans ?? [];
        var senders = data.SenderAddresses ?? [];
        if (ibans.Count > MaxRecognitionEntries)
        {
            check.Add("ibans", FieldErrorCode.TooMany, MaxRecognitionEntries);
        }

        if (senders.Count > MaxRecognitionEntries)
        {
            check.Add("senderAddresses", FieldErrorCode.TooMany, MaxRecognitionEntries);
        }

        foreach (var iban in ibans)
        {
            check.Iban("ibans", iban, required: true);
        }

        if (Checker.Clean(data.DefaultSteuerschluessel) is { } code && !Buchhaltung.SteuerschluesselCode.IsWellFormed(code))
        {
            check.Add("defaultSteuerschluessel", FieldErrorCode.InvalidValue);
        }

        foreach (var sender in senders)
        {
            if (Checker.Clean(sender) is null)
            {
                check.Add("senderAddresses", FieldErrorCode.InvalidEmail);
            }
            else
            {
                check.Email("senderAddresses", sender);
            }
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(GeschaeftspartnerData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.DefaultKategorieId is { } id ? [new Reference("defaultKategorieId", typeof(Kategorie), id)] : [];
    }

    public static Geschaeftspartner Create(Guid id, Guid mandantId, GeschaeftspartnerData data)
    {
        var partner = new Geschaeftspartner { Id = id, MandantId = mandantId };
        partner.Apply(data);
        return partner;
    }

    public void Apply(GeschaeftspartnerData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Uid = Checker.Compact(data.Uid);
        AddressAddition = Checker.Clean(data.AddressAddition);
        Street = Checker.Clean(data.Street);
        PostalCode = Checker.Clean(data.PostalCode);
        City = Checker.Clean(data.City);
        Country = Checker.Clean(data.Country)?.ToUpperInvariant() ?? "AT";
        IsCustomer = data.IsCustomer;
        IsSupplier = data.IsSupplier;
        Email = Checker.Clean(data.Email);
        Ibans = [.. (data.Ibans ?? []).Select(iban => Checker.Compact(iban)!).Distinct(StringComparer.Ordinal)];
        SenderAddresses =
        [
            .. (data.SenderAddresses ?? [])
                .Select(sender => Checker.Clean(sender)!.ToLowerInvariant())
                .Distinct(StringComparer.Ordinal),
        ];
        DefaultKategorieId = data.DefaultKategorieId;
        Note = Checker.Clean(data.Note);
        DefaultSteuerschluessel = Checker.Clean(data.DefaultSteuerschluessel);
    }

    public GeschaeftspartnerData ToData() =>
        new(Name, Uid, Street, PostalCode, City, Country, IsCustomer, IsSupplier, Email, Ibans, SenderAddresses, DefaultKategorieId, Note, DefaultSteuerschluessel, AddressAddition);
}
