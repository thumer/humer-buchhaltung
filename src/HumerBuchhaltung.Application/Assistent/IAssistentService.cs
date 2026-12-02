using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Assistent;

/// <summary>Whether the Assistent is set up, who answers, and the use of this month.</summary>
public sealed record AssistentStatus(bool Verfuegbar, string? Quelle, AssistentVerbrauchView Verbrauch);

/// <summary>A thread as the list shows it.</summary>
public sealed record AssistentThreadKopf(
    Guid Id,
    string Titel,
    DateTimeOffset AngelegtAm,
    string AngelegtVon,
    DateTimeOffset ZuletztAktivAm,
    bool Archiviert,
    int Nachrichten,
    bool Laeuft,
    int Version,
    AssistentPruefhinweisBezug? Pruefhinweis = null);

/// <summary>
/// The Prüfhinweis a thread was opened for („Im Assistenten klären“): the year and period of the Prüfung (<see cref="Zeitraum"/>
/// null for the year) and the key of the hint, so the thread can lead back to it.
/// </summary>
public sealed record AssistentPruefhinweisBezug(int Jahr, string? Zeitraum, string Schluessel);

/// <summary>An answer that is being written: since when, for whom, and what the Assistent does right now.</summary>
public sealed record AssistentLaufView(DateTimeOffset Seit, string? Fuer, string? Schritt);

/// <summary>A card with its state: who took it over or discarded it and when, and why it is no longer possible.</summary>
public sealed record AssistentKarteView(
    Guid Id,
    AssistentKartenArt Art,
    AssistentKartenStand Stand,
    KartenInhalt Inhalt,
    Guid? BuchungId,
    Guid? ErgebnisId,
    string? ErledigtVon,
    DateTimeOffset? ErledigtAm,
    string? Grund,
    int Version);

/// <summary>
/// One message: the question with its author, or an answer with the Vorgänge it cites (its text marks them as „[V1]“),
/// the steps it took, its cards and the tokens it used.
/// </summary>
public sealed record AssistentNachrichtView(
    Guid Id,
    AssistentRolle Rolle,
    AssistentNachrichtArt Art,
    string? Verfasser,
    DateTimeOffset ErstelltAm,
    string Text,
    IReadOnlyList<AssistentVerweis> Verweise,
    IReadOnlyList<string> Schritte,
    IReadOnlyList<AssistentKarteView> Karten,
    int Tokens);

/// <summary>A thread with its messages, oldest first, and the answer that is being written, if one is.</summary>
public sealed record AssistentThreadView(AssistentThreadKopf Kopf, IReadOnlyList<AssistentNachrichtView> Nachrichten, AssistentLaufView? Lauf);

/// <summary>
/// A new thread; without a title it is called „Neuer Thread“ until its first question names it. With
/// <see cref="Pruefhinweis"/> it is opened to clarify that hint; nothing is sent to the model until a person asks.
/// </summary>
public sealed record AssistentThreadEingabe(string? Titel, AssistentPruefhinweisBezug? Pruefhinweis = null);

/// <summary>Renaming or archiving a thread (or taking it back from the archive), based on the version read.</summary>
public sealed record AssistentThreadAenderung(string? Titel, bool? Archiviert, int? Version);

/// <summary>A question to the Assistent.</summary>
public sealed record AssistentFrage(string? Text);

/// <summary>Taking a card over or discarding it, based on the version read.</summary>
public sealed record AssistentKartenSchritt(int? Version);

public enum AssistentFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="AssistentResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>Changed meanwhile by someone else.</summary>
    Stale,

    /// <summary>The thread is archived; questions go to a thread that is not.</summary>
    Archiviert,

    /// <summary>The Assistent answers another question in this thread right now; <see cref="AssistentResult{T}.Fuer"/> names who asked.</summary>
    Laeuft,

    /// <summary>No model is set up.</summary>
    NichtEingerichtet,

    /// <summary>The card was taken over, discarded or closed already.</summary>
    KarteErledigt,

    /// <summary>The books refused the change of the card; see <see cref="AssistentResult{T}.Buchung"/>. The card is closed as no longer possible.</summary>
    Buchung,
}

public sealed record AssistentResult<T>(T? Value, AssistentFailure? Failure, IReadOnlyList<FieldError> Errors, BuchungResult? Buchung = null, string? Fuer = null)
    where T : class
{
    public static AssistentResult<T> Ok(T value) => new(value, null, []);

    public static AssistentResult<T> Failed(AssistentFailure failure) => new(null, failure, []);

    public static AssistentResult<T> Invalid(params FieldError[] errors) => new(null, AssistentFailure.Invalid, errors);

    public static AssistentResult<T> Refused(BuchungResult buchung) => new(null, AssistentFailure.Buchung, [], buchung);
}

/// <summary>
/// The Assistent of the Mandant that is open in the current request: shared threads with their messages, asking a question
/// (the model reads through tools and answers), and taking over or discarding the cards of its answers. Nothing here books
/// on its own: a card becomes a Vorschlag in the Eingang or a change of a Buchung only when a person takes it over.
/// </summary>
/// <remarks>
/// A question that was stored is answered to the end even when the person leaves the page; the answer is in the thread
/// when it is opened again. A failure of the service ends as a calm sentence in the thread, never as a lost question.
/// </remarks>
public interface IAssistentService
{
    Task<AssistentStatus> StatusAsync(CancellationToken cancellationToken);

    /// <summary>The threads of the Mandant, the most recently active first; with <paramref name="archiviert"/> the archived ones.</summary>
    Task<IReadOnlyList<AssistentThreadKopf>> ListAsync(bool archiviert, CancellationToken cancellationToken);

    Task<AssistentResult<AssistentThreadView>> CreateAsync(AssistentThreadEingabe eingabe, CancellationToken cancellationToken);

    Task<AssistentThreadView?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<AssistentResult<AssistentThreadKopf>> UpdateAsync(Guid id, AssistentThreadAenderung aenderung, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the question and lets the Assistent answer it, in rounds of tool calls bounded in number, size and time.
    /// Refused while it answers another question in the thread, for an archived thread, and when no model is set up.
    /// With the monthly limit reached, the answer is a sentence and nothing goes outside.
    /// </summary>
    Task<AssistentResult<AssistentThreadView>> SendenAsync(Guid threadId, AssistentFrage frage, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a card over as the signed-in person: a new Buchung goes into the Eingang as a Vorschlag (origin Assistent),
    /// a change of a Kategorie changes the Buchung through the books with its version check. Refused for a card that is
    /// not open; a refusal of the books closes the card as no longer possible.
    /// </summary>
    Task<AssistentResult<AssistentKarteView>> UebernehmenAsync(Guid karteId, AssistentKartenSchritt schritt, CancellationToken cancellationToken);

    Task<AssistentResult<AssistentKarteView>> VerwerfenAsync(Guid karteId, AssistentKartenSchritt schritt, CancellationToken cancellationToken);
}
