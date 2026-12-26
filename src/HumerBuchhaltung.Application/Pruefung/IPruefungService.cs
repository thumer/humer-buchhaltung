using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Pruefung;

/// <summary>A record a hint points to, as the screen links it: kind, ID (or period, or year), name, the year to open it in.</summary>
public sealed record PruefVerweisView(PruefVerweisArt Art, string Kennung, string Bezeichnung, int? Jahr)
{
    public static PruefVerweisView From(PruefVerweis verweis)
    {
        ArgumentNullException.ThrowIfNull(verweis);
        return new PruefVerweisView(verweis.Art, verweis.Kennung, verweis.Bezeichnung, verweis.Jahr);
    }
}

/// <summary>A decision „bewusst so“: why, who and when; <see cref="Version"/> to take it back.</summary>
public sealed record PruefEntscheidungView(Guid Id, string Schluessel, string Regel, string Begruendung, string? Von, DateTimeOffset Am, int Version);

/// <summary>
/// One hint of a run as the screen shows it. <see cref="Titel"/> names the rule in a few words, <see cref="Text"/> says what is
/// noticeable and what to do. <see cref="Zustand"/>: open, decided, or decided on a stand that changed since – then
/// <see cref="Entscheidung"/> is the old decision, and the hint counts as open again.
/// </summary>
public sealed record PruefhinweisView(
    string Schluessel,
    string Regel,
    string Titel,
    PruefSchwere Schwere,
    PruefQuelle Quelle,
    string Text,
    IReadOnlyList<PruefVerweisView> Verweise,
    PruefhinweisZustand Zustand,
    PruefEntscheidungView? Entscheidung);

/// <summary>When the last run of a scope was made and by whom, with what it found then.</summary>
public sealed record PruefLaufView(DateTimeOffset Am, string? Von, PruefZahlen Zahlen);

/// <summary>A scope a person can choose: a Voranmeldungszeitraum of the year.</summary>
public sealed record PruefZeitraumWahl(string Kennung, string Bezeichnung);

/// <summary>
/// A Prüflauf of a year or of one Voranmeldungszeitraum (<see cref="Zeitraum"/>, its Kennung; null for the year): the open hints
/// by severity (<see cref="Offen"/>, errors first), those decided (<see cref="Entschieden"/>), the figures, the periods of the
/// year to choose from, and the run before this one (<see cref="VorherigerLauf"/>). <see cref="Regelwerk"/> is false for a year
/// without rule set, where the rules of amounts and keys can say little. <see cref="Ueberholt"/>: conjectures of the language
/// model whose Buchungen changed since its review; they wait for nobody and count nowhere.
/// </summary>
public sealed record PruefungView(
    int Jahr,
    string? Zeitraum,
    string Bezeichnung,
    DateOnly Von,
    DateOnly Bis,
    DateOnly Heute,
    bool Regelwerk,
    PruefZahlen Zahlen,
    IReadOnlyList<PruefhinweisView> Offen,
    IReadOnlyList<PruefhinweisView> Entschieden,
    IReadOnlyList<PruefZeitraumWahl> Zeitraeume,
    PruefLaufView? VorherigerLauf,
    PruefDurchsichtStand Durchsicht,
    IReadOnlyList<PruefhinweisView> Ueberholt);

/// <summary>
/// The last review of the scope by the language model: when and by whom, how many Buchungen it saw of how many, how many
/// conjectures it left, and whether the Buchungen of the scope changed since (<see cref="Geaendert"/>).
/// </summary>
public sealed record PruefDurchsichtLetzte(DateTimeOffset Am, string? Von, int Durchgesehen, int Gesamt, int Vermutungen, bool Geaendert);

/// <summary>
/// Whether a review by the language model can be asked for (<see cref="Verfuegbar"/>: a model is set up), whether one runs for
/// the Mandant right now, and the last one of the scope (null: none yet). Reading it sends nothing to the model.
/// </summary>
public sealed record PruefDurchsichtStand(bool Verfuegbar, bool Laeuft, PruefDurchsichtLetzte? Letzte);

/// <summary>
/// Where the Prüfung of a scope stands, for the UVA, the start page and the Jahresabschluss („Prüflauf sauber“): the open hints by
/// severity counted now, whether that is clean (no error, nothing to look at), and the last recorded run (null: never run).
/// </summary>
public sealed record PruefStandView(int Jahr, string? Zeitraum, string Bezeichnung, PruefZahlen Zahlen, bool Sauber, PruefLaufView? LetzterLauf);

/// <summary>
/// Deciding hints „bewusst so“: the scope they were found in (<see cref="Jahr"/>, <see cref="Zeitraum"/>), their keys and the
/// reason, which is required. Each key must be a hint of that scope now.
/// </summary>
public sealed record PruefEntscheidungEingabe(int? Jahr, string? Zeitraum, IReadOnlyList<string>? Schluessel, string? Begruendung)
{
    /// <summary>At most this many hints are decided at once (a group of a rule).</summary>
    public const int MaxSchluessel = 200;
}

public enum PruefungFailure
{
    /// <summary>The decision does not exist (any more) in the open Mandant.</summary>
    NotFound,

    /// <summary>See <see cref="PruefungResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>A hint to decide is not found by the rules any more (fixed meanwhile, or the data changed); nothing was decided.</summary>
    NichtMehrAktuell,

    /// <summary>The decision was changed meanwhile; taking it back was based on an older version.</summary>
    Stale,

    /// <summary>A review by the language model runs for the Mandant already; a second one is not started (nor charged).</summary>
    Laeuft,
}

public sealed record PruefungResult<T>(T? Value, PruefungFailure? Failure, IReadOnlyList<FieldError> Errors)
    where T : class
{
    public static PruefungResult<T> Ok(T value) => new(value, null, []);

    public static PruefungResult<T> Failed(PruefungFailure failure) => new(null, failure, []);

    public static PruefungResult<T> Invalid(params FieldError[] errors) => new(null, PruefungFailure.Invalid, errors);
}

/// <summary>
/// The Prüflauf of the Mandant of the current request (I-04, I-05): the fixed rules of the Fachkern (<see cref="Pruefregeln"/>)
/// over the books of a year or a Voranmeldungszeitraum, together with further sources of hints (<see cref="IPruefhinweisgeber"/>),
/// and the decisions „bewusst so“. Hints are calculated anew on every call and never stored; only decisions and the last run of
/// each scope are. Nothing here changes a Buchung.
/// </summary>
public interface IPruefungService
{
    /// <summary>Runs the Prüfung of the scope and records the run (when, who, what it found).</summary>
    Task<PruefungResult<PruefungView>> LaufAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken);

    /// <summary>
    /// The same hints as <see cref="LaufAsync"/> without a run: records nothing and asks no language model (the conjectures its
    /// last review stored are among the hints). For looking on, as the Assistent does.
    /// </summary>
    Task<PruefungResult<PruefungView>> AnsehenAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken);

    /// <summary>The figures of the scope, calculated now, and its last recorded run; records nothing.</summary>
    Task<PruefungResult<PruefStandView>> StandAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken);

    /// <summary>Decides the hints „bewusst so“ with the reason, on their current stand; a hint decided before gets the new reason.</summary>
    Task<PruefungResult<IReadOnlyList<PruefEntscheidungView>>> EntscheidenAsync(PruefEntscheidungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes a decision back; its hint is open again. Returns what was taken back.</summary>
    Task<PruefungResult<PruefEntscheidungView>> ZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken);
}
