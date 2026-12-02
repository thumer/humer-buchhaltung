using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Assistent;

/// <summary>Who speaks in a thread: a person of the Mandant, or the Assistent.</summary>
public enum AssistentRolle
{
    Person,
    Assistent,
}

/// <summary>What a message of the Assistent is: an answer, or a calm sentence why there is none.</summary>
public enum AssistentNachrichtArt
{
    /// <summary>A question of a person.</summary>
    Frage,

    /// <summary>An answer of the Assistent, from what its tools read.</summary>
    Antwort,

    /// <summary>The service outside failed or took too long; the sentence says what to do.</summary>
    Fehler,

    /// <summary>The monthly limit of the Mandant is reached; nothing was sent outside.</summary>
    Limit,
}

/// <summary>
/// One message of a thread, never changed once written: the question of a person with its author, or an answer of the
/// Assistent with the Vorgänge it cites, the steps it took and the tokens it used.
/// </summary>
/// <remarks>
/// <see cref="Verweise"/> and <see cref="Schritte"/> are JSON written and read only by the application. The text and both
/// are left out of the change log: the message itself stays as written, and the log shows who wrote when.
/// </remarks>
public sealed class AssistentNachricht : IBuchhaltungsdaten
{
    public const int QuelleMaxLength = 100;

    private AssistentNachricht()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid ThreadId { get; private set; }

    public AssistentRolle Rolle { get; private set; }

    public AssistentNachrichtArt Art { get; private set; }

    /// <summary>The person who asked; null for the Assistent.</summary>
    public Guid? VerfasserId { get; private set; }

    public DateTimeOffset ErstelltAm { get; private set; }

    public string Text { get; private set; } = string.Empty;

    /// <summary>The cited Vorgänge as JSON (kind, ID, label); only what a tool of this answer returned.</summary>
    public string Verweise { get; private set; } = "[]";

    /// <summary>The steps of the answer in plain words, as JSON.</summary>
    public string Schritte { get; private set; } = "[]";

    /// <summary>Which service and model answered, for the record; null for a question.</summary>
    public string? Quelle { get; private set; }

    public int EingabeTokens { get; private set; }

    /// <summary>The part of <see cref="EingabeTokens"/> the service read from its cache (charged less).</summary>
    public int GecachteTokens { get; private set; }

    public int AusgabeTokens { get; private set; }

    /// <summary>How many calls to the service the answer took.</summary>
    public int Aufrufe { get; private set; }

    public string DisplayLabel => Rolle == AssistentRolle.Person ? "Frage an den Assistenten" : "Antwort des Assistenten";

    public static AssistentNachricht Frage(Guid id, Guid mandantId, Guid threadId, Guid verfasserId, DateTimeOffset am, string text)
    {
        if (verfasserId == Guid.Empty)
        {
            throw new ArgumentException("A question has an author.", nameof(verfasserId));
        }

        return Create(id, mandantId, threadId, AssistentRolle.Person, AssistentNachrichtArt.Frage, verfasserId, am, text);
    }

    public static AssistentNachricht Antwort(
        Guid id,
        Guid mandantId,
        Guid threadId,
        AssistentNachrichtArt art,
        DateTimeOffset am,
        string text,
        string verweise,
        string schritte,
        string? quelle,
        int eingabeTokens,
        int gecachteTokens,
        int ausgabeTokens,
        int aufrufe)
    {
        if (art == AssistentNachrichtArt.Frage)
        {
            throw new ArgumentException("The Assistent asks no questions.", nameof(art));
        }

        if (eingabeTokens < 0 || gecachteTokens < 0 || ausgabeTokens < 0 || aufrufe < 0 || gecachteTokens > eingabeTokens)
        {
            throw new ArgumentOutOfRangeException(nameof(eingabeTokens), "Token counts are not negative, and the cached ones are part of the input.");
        }

        var nachricht = Create(id, mandantId, threadId, AssistentRolle.Assistent, art, null, am, text);
        nachricht.Verweise = string.IsNullOrWhiteSpace(verweise) ? "[]" : verweise;
        nachricht.Schritte = string.IsNullOrWhiteSpace(schritte) ? "[]" : schritte;
        nachricht.Quelle = quelle is { Length: > QuelleMaxLength } ? quelle[..QuelleMaxLength] : quelle;
        nachricht.EingabeTokens = eingabeTokens;
        nachricht.GecachteTokens = gecachteTokens;
        nachricht.AusgabeTokens = ausgabeTokens;
        nachricht.Aufrufe = aufrufe;
        return nachricht;
    }

    private static AssistentNachricht Create(Guid id, Guid mandantId, Guid threadId, AssistentRolle rolle, AssistentNachrichtArt art, Guid? verfasserId, DateTimeOffset am, string text)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || threadId == Guid.Empty)
        {
            throw new ArgumentException("A message needs its ID, Mandant and thread.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new AssistentNachricht
        {
            Id = id,
            MandantId = mandantId,
            ThreadId = threadId,
            Rolle = rolle,
            Art = art,
            VerfasserId = verfasserId,
            ErstelltAm = am,
            Text = text,
        };
    }
}
