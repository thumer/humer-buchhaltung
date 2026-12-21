using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>A provider and whether it can be connected (its client is set up).</summary>
public sealed record PostfachAnbieterView(PostfachAnbieter Anbieter, string Name, bool Eingerichtet);

/// <summary>
/// A connected mailbox as the administration shows it. <see cref="StandText"/> and <see cref="Hinweis"/> are sentences for
/// the page (what is wrong and what to do); <see cref="Ordner"/> counts the folders assigned from it.
/// </summary>
public sealed record PostfachVerbindungView(
    Guid Id,
    PostfachAnbieter Anbieter,
    string AnbieterName,
    string Konto,
    PostfachStand Stand,
    string StandText,
    string? Hinweis,
    DateTimeOffset VerbundenAm,
    DateTimeOffset? GetrenntAm,
    DateTimeOffset? LetzterErfolgAm,
    int Ordner);

/// <summary>A folder assigned to a Mandant. <see cref="Hinweis"/>: a sentence when it could not be read last time.</summary>
public sealed record PostfachOrdnerView(
    Guid Id,
    Guid VerbindungId,
    string Konto,
    string Pfad,
    DateOnly AbholenAb,
    DateTimeOffset? LetzterAbrufAm,
    string? Hinweis);

/// <summary>A Mandant with the folders its mails are fetched from; every Mandant is listed, also one without a folder.</summary>
public sealed record PostfachMandantView(Guid MandantId, string Name, IReadOnlyList<PostfachOrdnerView> Ordner);

/// <summary>A Mandant a shared folder serves.</summary>
public sealed record PostfachSammelordnerMandantView(Guid MandantId, string Name);

/// <summary>
/// A folder several Mandanten share. <see cref="Mandanten"/> in the administrator's order: the first carries the use of the
/// language model for the folder. <see cref="Wartend"/>: how many attachments wait for a person to choose their Mandant –
/// a number only, nothing of the mails. <see cref="Hinweis"/>: a sentence when the folder could not be read last time or
/// nobody can decide what waits. <see cref="OrdnerKennung"/>: the mailbox's identifier of the folder, to send a change of
/// Mandanten or day back with.
/// </summary>
public sealed record PostfachSammelordnerView(
    Guid Id,
    Guid VerbindungId,
    string OrdnerKennung,
    string Konto,
    string Pfad,
    DateOnly AbholenAb,
    DateTimeOffset? LetzterAbrufAm,
    string? Hinweis,
    IReadOnlyList<PostfachSammelordnerMandantView> Mandanten,
    int Wartend);

/// <summary>
/// Everything the page „Postfach“ of the administration shows. <see cref="Verfuegbar"/>: the Postfachimport is set up at
/// all (otherwise <see cref="Hinweis"/> says what is missing); <see cref="Gestoert"/>: a connection with folders has to be
/// connected again. <see cref="Sammelordner"/>: the shared folders in use; <see cref="SammelordnerMoeglich"/>: one can be
/// set up (the language model is there), otherwise <see cref="SammelordnerHinweis"/> says why not.
/// </summary>
public sealed record PostfachVerwaltungView(
    bool Verfuegbar,
    string? Hinweis,
    int AbholenAlleMinuten,
    bool Gestoert,
    IReadOnlyList<PostfachAnbieterView> Anbieter,
    IReadOnlyList<PostfachVerbindungView> Verbindungen,
    IReadOnlyList<PostfachMandantView> Mandanten,
    IReadOnlyList<PostfachSammelordnerView> Sammelordner,
    bool SammelordnerMoeglich,
    string? SammelordnerHinweis);

/// <summary>
/// A folder of a mailbox to choose from, and the Mandant that has it already. <see cref="Gemeinsam"/>: it is a shared
/// folder in use (then no single Mandant is named).
/// </summary>
public sealed record PostfachOrdnerWahl(string Kennung, string Pfad, Guid? MandantId, string? MandantName, bool Gemeinsam);

/// <summary>Which folder a Mandant gets, and from which day on its mails are fetched (default: today).</summary>
public sealed record PostfachOrdnerZuordnen(Guid VerbindungId, string? OrdnerKennung, DateOnly? AbholenAb);

/// <summary>
/// Which folder several Mandanten share, from which day on its mails are looked at (default: today), and which Mandanten
/// those are, in order: the first carries the use of the language model for the folder.
/// </summary>
public sealed record PostfachSammelordnerEinrichten(Guid VerbindungId, string? OrdnerKennung, DateOnly? AbholenAb, IReadOnlyList<Guid>? MandantIds);

public enum PostfachVerwaltungFailure
{
    NotFound,

    /// <summary>The Postfachimport, this provider or the secret store is not set up.</summary>
    NichtEingerichtet,

    /// <summary>The sign-in is unknown, too old, or was started by someone else; start again.</summary>
    AnmeldungAbgelaufen,

    /// <summary>The provider did not accept the sign-in.</summary>
    AnmeldungAbgelehnt,

    /// <summary>The connection is disturbed or disconnected; connect again first.</summary>
    NichtVerbunden,

    /// <summary>The mailbox or the secret store did not answer; try again later.</summary>
    NichtErreichbar,

    /// <summary>The folder is not in the mailbox (any more).</summary>
    OrdnerNichtGefunden,

    /// <summary>The folder belongs to a Mandant or is a shared folder already.</summary>
    OrdnerVergeben,

    /// <summary>The request is incomplete or the day lies in the future.</summary>
    Ungueltig,

    /// <summary>A shared folder needs the language model, and none is set up.</summary>
    SprachmodellFehlt,
}

public sealed record PostfachVerwaltungResult<T>(T? Value, PostfachVerwaltungFailure? Failure = null)
{
    public bool Succeeded => Failure is null;

    public static PostfachVerwaltungResult<T> Ok(T value) => new(value);

    public static PostfachVerwaltungResult<T> Failed(PostfachVerwaltungFailure failure) => new(default, failure);
}

/// <summary>
/// The administrator's part of the Postfachimport: connecting mailboxes and saying which folder belongs to which Mandant.
/// Shows no mail and no Beleg – the administrator right gives no access to data of a Mandant.
/// </summary>
/// <remarks>
/// The sentence for a <see cref="PostfachVerwaltungFailure"/> comes from <see cref="PostfachVerwaltungTexte"/>.
/// </remarks>
public interface IPostfachVerwaltungService
{
    Task<PostfachVerwaltungView> UebersichtAsync(CancellationToken cancellationToken);

    /// <summary>Starts connecting a mailbox: the address at the provider the browser goes to.</summary>
    Task<PostfachVerwaltungResult<PostfachAnmeldungBeginn>> VerbindenBeginnenAsync(PostfachAnbieter anbieter, CancellationToken cancellationToken);

    /// <summary>
    /// Completes it with what the provider sent back. An account connected before continues its connection (also a
    /// disturbed or disconnected one), with its folders; a new account gets a new one.
    /// </summary>
    Task<PostfachVerwaltungResult<PostfachVerbindungView>> VerbindenAbschliessenAsync(string? state, string? code, CancellationToken cancellationToken);

    /// <summary>
    /// Disconnects: the access is withdrawn at the provider where possible and removed from the secret store for good;
    /// nothing is fetched any more. What was fetched stays, and so do the assignments of its folders.
    /// </summary>
    Task<PostfachVerwaltungResult<PostfachVerbindungView>> TrennenAsync(Guid verbindungId, CancellationToken cancellationToken);

    /// <summary>The folders of the mailbox, each with the Mandant that has it already.</summary>
    Task<PostfachVerwaltungResult<IReadOnlyList<PostfachOrdnerWahl>>> OrdnerListeAsync(Guid verbindungId, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns a folder to a Mandant, or changes from which day on it is read. Refused when another Mandant has it or it is
    /// a shared folder. The path is read from the mailbox, never taken from the request.
    /// </summary>
    Task<PostfachVerwaltungResult<PostfachOrdnerView>> OrdnerZuordnenAsync(Guid mandantId, PostfachOrdnerZuordnen eingabe, CancellationToken cancellationToken);

    /// <summary>Releases a folder: nothing is fetched from it any more; what was fetched stays.</summary>
    Task<PostfachVerwaltungResult<PostfachOrdnerView>> OrdnerLoesenAsync(Guid mandantId, Guid ordnerId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets a folder up as shared by several Mandanten, or changes its Mandanten or its day. Refused without the language
    /// model and when a Mandant has the folder. A released shared folder of the same folder is continued, so nothing is
    /// looked at twice; what waits stays waiting for the remaining Mandanten.
    /// </summary>
    Task<PostfachVerwaltungResult<PostfachSammelordnerView>> SammelordnerEinrichtenAsync(PostfachSammelordnerEinrichten eingabe, CancellationToken cancellationToken);

    /// <summary>Releases a shared folder: nothing is looked at any more; what waits for a person stays decidable.</summary>
    Task<PostfachVerwaltungResult<PostfachSammelordnerView>> SammelordnerLoesenAsync(Guid sammelordnerId, CancellationToken cancellationToken);
}
