using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// A mailbox outside, as one provider hands it out (Microsoft Graph, the Gmail API; an invented one in demo mode). The
/// application only reads: every call is a <c>GET</c>, nothing is deleted, moved, marked or sent.
/// </summary>
/// <remarks>
/// An implementation sends the access only to the fixed hosts of its provider, follows no redirects, and never writes
/// content into a log – no subject, sender, file name, folder name, account or token –, only its own counts, durations,
/// status codes and the short error code of the provider. Messages of the provider are not read.
/// </remarks>
public interface IPostfach
{
    PostfachAnbieter Anbieter { get; }

    /// <summary>Whose mailbox the access opens.</summary>
    Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken);

    /// <summary>The folders of the mailbox with their paths („Posteingang/Belege“), for an administrator to choose from.</summary>
    Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken);

    /// <summary>
    /// The mails lying in the folder that were received at or after <paramref name="ab"/>, by their identifiers, the oldest
    /// first as far as the provider orders them; at most <paramref name="hoechstens"/>.
    /// </summary>
    Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken);

    /// <summary>One mail: when received, from whom, its subject and its attachments. Never its text.</summary>
    Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken);

    /// <summary>
    /// The content of one attachment, positioned at its start; the caller disposes it. Refused with
    /// <see cref="PostfachProblem.Abgelehnt"/> once it turns out longer than <paramref name="hoechstensBytes"/>.
    /// </summary>
    Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken);
}

/// <summary>
/// The short-lived access to one mailbox, as the sign-in hands it out. Kept in memory only and passed to
/// <see cref="IPostfach"/>; never stored, never logged.
/// </summary>
public sealed record PostfachZugriff(string Token)
{
    /// <summary>Never the token, also not by accident in a log or an exception.</summary>
    public override string ToString() => nameof(PostfachZugriff);
}

/// <summary>The account behind a mailbox: how the provider identifies it, and its address.</summary>
public sealed record PostfachKonto(string Kennung, string Adresse);

public sealed record PostfachOrdnerEintrag(string Kennung, string Pfad);

public sealed record PostfachNachrichtInhalt(string Kennung, DateTimeOffset EmpfangenAm, string? Absender, string? Betreff, IReadOnlyList<PostfachAnhangEintrag> Anhaenge);

/// <summary>
/// One attachment as the mail lists it. <see cref="Eingebettet"/>: shown inside the text of the mail (a logo, a signature
/// picture). <see cref="IstDatei"/>: an attached file – not an attached mail or a link to a file elsewhere. What the mail
/// claims about the kind of file (<see cref="Medientyp"/>) decides nothing; the content is checked.
/// </summary>
public sealed record PostfachAnhangEintrag(string Kennung, string? Dateiname, string? Medientyp, long Groesse, bool Eingebettet, bool IstDatei);

/// <summary>Why a mailbox gave no answer.</summary>
public enum PostfachProblem
{
    /// <summary>The provider or the secret store is not set up.</summary>
    NichtEingerichtet,

    /// <summary>The consent no longer holds (token expired or revoked, password changed); someone has to connect again.</summary>
    AnmeldungUngueltig,

    /// <summary>Busy, not reachable, a server error or too slow; the next run tries again.</summary>
    Voruebergehend,

    /// <summary>The folder, mail or attachment is no longer there.</summary>
    NichtGefunden,

    /// <summary>The provider refused the request for another reason; an administrator has to look.</summary>
    Abgelehnt,
}

/// <summary>
/// The answer of a mailbox: the value, or the problem with the short code of the provider (<c>ErrorItemNotFound</c>,
/// <c>invalid_grant</c>, a status code) – a code, never a message.
/// </summary>
public sealed record PostfachAntwort<T>(T? Wert, PostfachProblem? Problem = null, string? Fehlercode = null)
{
    public bool Ok => Problem is null;

    public static PostfachAntwort<T> Failed(PostfachProblem problem, string? fehlercode = null) => new(default, problem, PostfachFehlercode.Kurz(fehlercode));

    public PostfachAntwort<TOther> As<TOther>() =>
        Problem is { } problem ? new PostfachAntwort<TOther>(default, problem, Fehlercode) : throw new InvalidOperationException("Only a failed answer is passed on as another kind.");
}

/// <summary>What of an error of a provider may be kept and logged: a short code out of letters, digits and <c>_ . -</c>.</summary>
public static class PostfachFehlercode
{
    public const int MaxLength = 100;

    public static string? Kurz(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var kept = string.Concat(code.Trim().Where(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-'));
        return kept.Length == 0 ? null : kept.Length <= MaxLength ? kept : kept[..MaxLength];
    }
}
