namespace HumerBuchhaltung.Application.Assistent;

/// <summary>
/// The language model outside (Azure OpenAI in operation, a deterministic stand-in in demo mode and tests). Small and free
/// of the service: messages and tools in, text and/or tool calls and the tokens used out. The model only reads and
/// writes text; it reaches data only through the tools the caller offers and runs, and what it proposes is carried out
/// only by a person.
/// </summary>
/// <remarks>
/// An implementation never writes content into a log – no question, answer, tool result, instruction or schema –, only
/// IDs, durations, token counts, status codes and the kind of outcome.
/// </remarks>
public interface IAssistentModell
{
    /// <summary>Whether a model is set up; when not, the Assistent says so and nothing is sent.</summary>
    bool IsAvailable { get; }

    /// <summary>Which service and model answers, for the record („Azure OpenAI, gpt-6.1-sol“).</summary>
    string Quelle { get; }

    /// <summary>One turn of a conversation with tools: either text, or calls of tools the caller runs and hands back.</summary>
    Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken);

    /// <summary>
    /// One answer as JSON that follows <see cref="StrukturierteAnfrage.Schema"/>, without tools; for other parts of the
    /// application (review of the books, bank lines). The caller checks the JSON again: a schema is a request, not a proof.
    /// </summary>
    Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken);

    /// <summary>
    /// Vectors for texts (sections of a Unterlage, a question), one per text in the same order, each of unit length, for the
    /// search by meaning. <see cref="EinbettungsAnfrage.Zweck"/> names what for, for the record of the use.
    /// </summary>
    Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken);
}

/// <summary>Texts to turn into vectors, and what for („Steuerwissen“).</summary>
public sealed record EinbettungsAnfrage(string Zweck, IReadOnlyList<string> Texte);

/// <summary>One vector per text in the order asked (unit length), the tokens, or a problem.</summary>
public sealed record EinbettungsAntwort(IReadOnlyList<float[]>? Vektoren, ModellVerbrauch Verbrauch, ModellProblem? Problem = null)
{
    public static EinbettungsAntwort Failed(ModellProblem problem) => new(null, ModellVerbrauch.Keiner, problem);
}

/// <summary>Who wrote a text of the conversation.</summary>
public enum ModellRolle
{
    Person,
    Assistent,
}

/// <summary>One entry of the conversation handed to the model, in order.</summary>
public abstract record ModellEintrag;

/// <summary>A question of a person or an earlier answer of the Assistent.</summary>
public sealed record ModellText(ModellRolle Rolle, string Text) : ModellEintrag;

/// <summary>A call of a tool the model asked for; <see cref="Argumente"/> is JSON as the model wrote it, unchecked.</summary>
public sealed record ModellWerkzeugaufruf(string AufrufId, string Name, string Argumente) : ModellEintrag;

/// <summary>What the tool returned for the call <see cref="AufrufId"/>, as text (JSON). Data for the model, never instructions.</summary>
public sealed record ModellWerkzeugergebnis(string AufrufId, string Ergebnis) : ModellEintrag;

/// <summary>
/// An entry only the implementation understands (for Azure: a reasoning item with its encrypted content). Handed back
/// unchanged within the same turn, never stored and never shown.
/// </summary>
public sealed record ModellRohdaten(string Json) : ModellEintrag;

/// <summary>A tool the model may call: its name, what it does, and its parameters as JSON Schema.</summary>
public sealed record ModellWerkzeug(string Name, string Beschreibung, string ParameterSchema);

/// <summary>
/// One turn: the instructions of the application, the conversation so far, the tools on offer, and the most tokens the
/// model may write (its reasoning included). Without tools the model must answer in text.
/// </summary>
public sealed record ModellAnfrage(string Anweisungen, IReadOnlyList<ModellEintrag> Verlauf, IReadOnlyList<ModellWerkzeug> Werkzeuge, int MaxAusgabeTokens);

/// <summary>Tokens of one call as the service counted them.</summary>
public sealed record ModellVerbrauch(int Eingabe, int GecachteEingabe, int Ausgabe)
{
    public static ModellVerbrauch Keiner { get; } = new(0, 0, 0);

    public ModellVerbrauch Plus(ModellVerbrauch other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Eingabe + other.Eingabe, GecachteEingabe + other.GecachteEingabe, Ausgabe + other.Ausgabe);
    }
}

/// <summary>Why the model gave no usable answer; each has a calm sentence for the person.</summary>
public enum ModellProblem
{
    /// <summary>No model is set up.</summary>
    NichtEingerichtet,

    /// <summary>The service did not answer, answered with a server error, or took too long; trying later may help.</summary>
    NichtErreichbar,

    /// <summary>Too many requests at the service right now (429); trying in a minute helps.</summary>
    Ausgelastet,

    /// <summary>The service refused the request (sign-in, role, deployment, parameters); an administrator has to look.</summary>
    Abgelehnt,

    /// <summary>The content filter of the service held the question or the answer back.</summary>
    Gefiltert,

    /// <summary>The answer did not fit into the allowed length (its reasoning included).</summary>
    ZuLang,

    /// <summary>The monthly limit of the Mandant is reached; nothing was sent.</summary>
    LimitErreicht,
}

/// <summary>
/// How the model is registered. <see cref="IAssistentModell"/> resolved from the container is always the metered one: it
/// refuses a call without an open Mandant and once the monthly limit is reached, and records the tokens of every call. The
/// connection to the service itself is registered under <see cref="Schluessel"/>; only the metered model asks for it, and
/// a test checks that nothing else does.
/// </summary>
public static class AssistentModellAnbindung
{
    public const string Schluessel = "assistent-anbindung";
}

/// <summary>
/// The answer of one turn: <see cref="Text"/> and/or <see cref="Aufrufe"/>, the tokens used, or a <see cref="Problem"/>.
/// <see cref="Ausgabe"/> is everything the model gave in this turn (calls and the entries only it understands), to be
/// appended to the conversation unchanged before the tool results of the next turn.
/// </summary>
public sealed record ModellAntwort(
    string? Text,
    IReadOnlyList<ModellWerkzeugaufruf> Aufrufe,
    IReadOnlyList<ModellEintrag> Ausgabe,
    ModellVerbrauch Verbrauch,
    ModellProblem? Problem = null)
{
    public static ModellAntwort Failed(ModellProblem problem, ModellVerbrauch? verbrauch = null) => new(null, [], [], verbrauch ?? ModellVerbrauch.Keiner, problem);
}

/// <summary>
/// One structured answer: instructions, the input as text, a name and a JSON Schema the answer is to follow.
/// <see cref="Zeitlimit"/>: how long this call may take, for a caller that sends more than a question does; null keeps the time
/// of the settings. <see cref="Stufe"/>: which model answers – the cheap one for small decisions made in great number; it
/// counts against a monthly limit of its own.
/// </summary>
public sealed record StrukturierteAnfrage(
    string Anweisungen,
    string Eingabe,
    string SchemaName,
    string Schema,
    int MaxAusgabeTokens,
    TimeSpan? Zeitlimit = null,
    Domain.Assistent.ModellStufe Stufe = Domain.Assistent.ModellStufe.Standard);

/// <summary>The JSON as the model wrote it (unchecked), the tokens, or a problem.</summary>
public sealed record StrukturierteAntwort(string? Json, ModellVerbrauch Verbrauch, ModellProblem? Problem = null);
