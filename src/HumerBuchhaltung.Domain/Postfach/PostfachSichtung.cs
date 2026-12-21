namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// That a mail of a shared folder was looked at, and what that ended in – so that it is never looked at twice. It keeps
/// the identifier of the provider and nothing of the mail: no sender, no subject, no file name. Private mail in a shared
/// mailbox leaves no more than this line.
/// </summary>
public sealed class PostfachSichtung
{
    private PostfachSichtung()
    {
    }

    public Guid Id { get; private set; }

    public Guid SammelordnerId { get; private set; }

    /// <summary>The mail as the provider identifies it.</summary>
    public string NachrichtKennung { get; private set; } = string.Empty;

    public DateTimeOffset GesichtetAm { get; private set; }

    public PostfachSichtungErgebnis Ergebnis { get; private set; }

    public static PostfachSichtung Create(Guid id, Guid sammelordnerId, string nachrichtKennung, DateTimeOffset gesichtetAm, PostfachSichtungErgebnis ergebnis)
    {
        if (id == Guid.Empty || sammelordnerId == Guid.Empty)
        {
            throw new ArgumentException("A look at a mail needs its ID and its folder.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        if (nachrichtKennung.Length > PostfachNachricht.NachrichtKennungMaxLength || !Enum.IsDefined(ergebnis))
        {
            throw new ArgumentException("The mail is not valid.", nameof(nachrichtKennung));
        }

        return new PostfachSichtung { Id = id, SammelordnerId = sammelordnerId, NachrichtKennung = nachrichtKennung, GesichtetAm = gesichtetAm, Ergebnis = ergebnis };
    }
}
