using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// A mail the application has fetched from a folder of the Mandant: which one, when it was received, from whom and with
/// which subject. The text of the mail is never stored. The row is what makes fetching repeatable: a mail that has a row
/// is not fetched again.
/// </summary>
/// <remarks>
/// <see cref="OrdnerId"/> is null for a mail that came with a Beleg moved in from another Mandant; it was fetched from a
/// folder of that Mandant.
/// </remarks>
public sealed class PostfachNachricht : IMandantOwned
{
    public const int NachrichtKennungMaxLength = 400;
    public const int AbsenderMaxLength = 320;
    public const int BetreffMaxLength = 400;

    private PostfachNachricht()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid? OrdnerId { get; private set; }

    /// <summary>The mail as the provider identifies it.</summary>
    public string NachrichtKennung { get; private set; } = string.Empty;

    public DateTimeOffset EmpfangenAm { get; private set; }

    /// <summary>The address the mail came from, as the mailbox states it; shown, never used to decide anything.</summary>
    public string? Absender { get; private set; }

    public string? Betreff { get; private set; }

    public DateTimeOffset AbgeholtAm { get; private set; }

    /// <summary>Set when a person ticked the mail off: what was not taken over needs no further look.</summary>
    public DateTimeOffset? ErledigtAm { get; private set; }

    public Guid? ErledigtVon { get; private set; }

    public static PostfachNachricht Create(Guid id, Guid mandantId, Guid? ordnerId, string nachrichtKennung, DateTimeOffset empfangenAm, string? absender, string? betreff, DateTimeOffset abgeholtAm)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || ordnerId == Guid.Empty)
        {
            throw new ArgumentException("A fetched mail needs its ID and its Mandant.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        if (nachrichtKennung.Length > NachrichtKennungMaxLength)
        {
            throw new ArgumentException("The mail is not valid.", nameof(nachrichtKennung));
        }

        return new PostfachNachricht
        {
            Id = id,
            MandantId = mandantId,
            OrdnerId = ordnerId,
            NachrichtKennung = nachrichtKennung,
            EmpfangenAm = empfangenAm,
            Absender = Clean(absender, AbsenderMaxLength),
            Betreff = Clean(betreff, BetreffMaxLength),
            AbgeholtAm = abgeholtAm,
        };
    }

    public void Erledigen(DateTimeOffset now, Guid von)
    {
        if (von == Guid.Empty)
        {
            throw new ArgumentException("Ticking a mail off needs the person who does it.", nameof(von));
        }

        if (ErledigtAm is null)
        {
            ErledigtAm = now;
            ErledigtVon = von;
        }
    }

    /// <summary>One line without control characters, cut to its length; null when nothing is left.</summary>
    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var line = string.Concat(value.Select(character => char.IsControl(character) ? ' ' : character)).Trim();
        return line.Length == 0 ? null : line.Length <= maxLength ? line : line[..maxLength];
    }
}
