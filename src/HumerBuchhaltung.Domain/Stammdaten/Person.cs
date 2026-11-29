namespace HumerBuchhaltung.Domain.Stammdaten;

public sealed record PersonData(
    string? FirstName,
    string? LastName,
    DateOnly? BirthDate,
    string? Sozialversicherungsnummer,
    string? Steuernummer,
    string? Street,
    string? PostalCode,
    string? City,
    string? Email,
    string? Note);

/// <summary>A natural person who matters to a Mandant: a Beteiligter, the owner, the taxpayer.</summary>
public sealed class Person : IStammdaten<Person, PersonData>
{
    private Person()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string? FirstName { get; private set; }

    public string LastName { get; private set; } = string.Empty;

    public DateOnly? BirthDate { get; private set; }

    public string? Sozialversicherungsnummer { get; private set; }

    public string? Steuernummer { get; private set; }

    public string? Street { get; private set; }

    public string? PostalCode { get; private set; }

    public string? City { get; private set; }

    public string? Email { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => FirstName is null ? LastName : $"{FirstName} {LastName}";

    public static IReadOnlyList<FieldError> Validate(PersonData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Optional("firstName", data.FirstName, Limits.Name)
            .Required("lastName", data.LastName, Limits.Name)
            .Sozialversicherungsnummer("sozialversicherungsnummer", data.Sozialversicherungsnummer)
            .Optional("steuernummer", data.Steuernummer, Limits.Number)
            .Optional("street", data.Street, Limits.Text)
            .PostalCode("postalCode", data.PostalCode)
            .Optional("city", data.City, Limits.Name)
            .Email("email", data.Email)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(PersonData data) => [];

    public static Person Create(Guid id, Guid mandantId, PersonData data)
    {
        var person = new Person { Id = id, MandantId = mandantId };
        person.Apply(data);
        return person;
    }

    public void Apply(PersonData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        FirstName = Checker.Clean(data.FirstName);
        LastName = Checker.Clean(data.LastName) ?? string.Empty;
        BirthDate = data.BirthDate;
        Sozialversicherungsnummer = Checker.Compact(data.Sozialversicherungsnummer);
        Steuernummer = Checker.Clean(data.Steuernummer);
        Street = Checker.Clean(data.Street);
        PostalCode = Checker.Clean(data.PostalCode);
        City = Checker.Clean(data.City);
        Email = Checker.Clean(data.Email);
        Note = Checker.Clean(data.Note);
    }

    public PersonData ToData() =>
        new(FirstName, LastName, BirthDate, Sozialversicherungsnummer, Steuernummer, Street, PostalCode, City, Email, Note);
}

/// <summary>Maximum lengths shared by the master data.</summary>
public static class Limits
{
    public const int Name = 100;
    public const int Text = 200;
    public const int Number = 40;
    public const int Note = 2000;
}
