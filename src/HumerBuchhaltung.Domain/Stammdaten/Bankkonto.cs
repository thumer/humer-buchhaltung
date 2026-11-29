namespace HumerBuchhaltung.Domain.Stammdaten;

public sealed record BankkontoData(string? Label, string? Iban, string? Bic, string? BankName, string? AccountHolder, bool IsActive, string? Note);

/// <summary>A bank account payments of the Mandant run through.</summary>
public sealed class Bankkonto : IStammdaten<Bankkonto, BankkontoData>
{
    private Bankkonto()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Label { get; private set; } = string.Empty;

    /// <summary>Stored without blanks.</summary>
    public string Iban { get; private set; } = string.Empty;

    public string? Bic { get; private set; }

    public string? BankName { get; private set; }

    public string? AccountHolder { get; private set; }

    public bool IsActive { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Label;

    public static IReadOnlyList<FieldError> Validate(BankkontoData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Required("label", data.Label, Limits.Name)
            .Iban("iban", data.Iban, required: true)
            .Optional("bic", data.Bic, 11)
            .Optional("bankName", data.BankName, Limits.Name)
            .Optional("accountHolder", data.AccountHolder, Limits.Text)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(BankkontoData data) => [];

    public static Bankkonto Create(Guid id, Guid mandantId, BankkontoData data)
    {
        var account = new Bankkonto { Id = id, MandantId = mandantId };
        account.Apply(data);
        return account;
    }

    public void Apply(BankkontoData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Label = Checker.Clean(data.Label) ?? string.Empty;
        Iban = Checker.Compact(data.Iban) ?? string.Empty;
        Bic = Checker.Compact(data.Bic);
        BankName = Checker.Clean(data.BankName);
        AccountHolder = Checker.Clean(data.AccountHolder);
        IsActive = data.IsActive;
        Note = Checker.Clean(data.Note);
    }

    public BankkontoData ToData() => new(Label, Iban, Bic, BankName, AccountHolder, IsActive, Note);
}
