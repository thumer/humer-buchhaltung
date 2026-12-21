using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// The sign-in at the providers of mailboxes (OAuth 2.0 authorization code with PKCE): an administrator starts it, the owner
/// of the mailbox consents at the provider, and from then on the application gets short-lived access for reading.
/// </summary>
/// <remarks>
/// <para>
/// What gives lasting access (the refresh token) lies only in the secret store (<see cref="IGeheimnisspeicher"/>), under
/// <see cref="PostfachGeheimnisse.Token"/>; it never crosses this interface, never reaches the database, a log or the
/// browser. The code of the provider comes back in the fragment of the address and is handed in once.
/// </para>
/// <para>
/// A started sign-in is kept in the memory of the process for a few minutes and belongs to the administrator who started
/// it; nobody else can complete it.
/// </para>
/// </remarks>
public interface IPostfachAnmeldung
{
    /// <summary>The providers that are set up (a client is configured and the secret store is reachable in principle).</summary>
    IReadOnlyList<PostfachAnbieter> Eingerichtet { get; }

    /// <summary>Starts a sign-in: the address at the provider the administrator's browser is sent to.</summary>
    Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken);

    /// <summary>
    /// Completes it with what the provider sent back: exchanges the code and asks whose mailbox it is. The tokens stay in
    /// memory under <see cref="PostfachAnmeldungAbschluss.AnmeldungId"/> until <see cref="UebernehmenAsync"/> stores them
    /// for a connection, or a few minutes pass. An unknown, expired or foreign <paramref name="state"/> is
    /// <see cref="PostfachProblem.NichtGefunden"/>.
    /// </summary>
    Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken);

    /// <summary>Stores what a completed sign-in holds as the lasting access of the connection. Null when done.</summary>
    Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken);

    /// <summary>
    /// Short-lived access to the mailbox of a connection, from memory while it holds, else renewed with what the secret
    /// store keeps. <see cref="PostfachProblem.AnmeldungUngueltig"/> when the provider no longer accepts it.
    /// </summary>
    Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken);

    /// <summary>
    /// Forgets the access of a connection: withdraws it at the provider where the provider offers that, removes it from the
    /// secret store for good and from memory. Null when nothing is left; a problem when the secret store could not be reached.
    /// </summary>
    Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken);
}

/// <summary>Where the browser goes to sign in. In demo mode the address of the return page itself.</summary>
public sealed record PostfachAnmeldungBeginn(string Adresse);

public sealed record PostfachAnmeldungAbschluss(Guid AnmeldungId, PostfachAnbieter Anbieter, PostfachKonto Konto);
