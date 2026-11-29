namespace HumerBuchhaltung.Domain.Mandanten;

public enum MandantType
{
    /// <summary>Several people run something together and share the result, for example a GesbR.</summary>
    Personengemeinschaft,

    Einzelunternehmen,

    /// <summary>A private person, for example for the Arbeitnehmerveranlagung.</summary>
    Privatperson,
}

/// <summary>
/// The unit everything else belongs to: one set of books that is kept and reported separately.
/// A Mandant is never deleted.
/// </summary>
public sealed class Mandant
{
    public const int NameMaxLength = 100;

    private Mandant()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public MandantType Type { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <param name="name">A name already checked with <see cref="NormalizeName"/>.</param>
    public static Mandant Create(Guid id, string name, MandantType type, DateTimeOffset now) =>
        new()
        {
            Id = id,
            Name = Checked(name),
            Type = type,
            CreatedAt = now,
        };

    public void Change(string name, MandantType type)
    {
        Name = Checked(name);
        Type = type;
    }

    /// <summary>Returns the trimmed name, or null when it is empty or too long.</summary>
    public static string? NormalizeName(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrEmpty(name) || name.Length > NameMaxLength ? null : name;
    }

    private static string Checked(string name) =>
        NormalizeName(name) == name
            ? name
            : throw new ArgumentException("The name of a Mandant must be trimmed, not empty and not too long.", nameof(name));
}

/// <summary>
/// Permission of one user to work in one Mandant. Everyone with access has the same full
/// rights there; being an administrator alone grants none.
/// </summary>
public sealed class MandantAccess
{
    private MandantAccess()
    {
    }

    public Guid MandantId { get; private set; }

    public Guid UserId { get; private set; }

    public DateTimeOffset GrantedAt { get; private set; }

    public static MandantAccess Grant(Guid mandantId, Guid userId, DateTimeOffset now) =>
        new()
        {
            MandantId = mandantId,
            UserId = userId,
            GrantedAt = now,
        };
}

/// <summary>
/// Marks data that belongs to exactly one Mandant. Every query on such data is limited to the
/// Mandant of the current request; data of other Mandanten cannot be reached.
/// </summary>
public interface IMandantOwned
{
    Guid MandantId { get; }
}
