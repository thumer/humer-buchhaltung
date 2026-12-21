using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Assistent;

/// <summary>
/// The tokens of one call of the language model for a Mandant: when, for what (the chat, or the name of a structured
/// answer such as a review of the books) and how many. The monthly limit and the estimate in euro read these rows and
/// nothing else, so every call counts, whichever part of the application made it. A row is itself a line of a log; it is
/// never changed and not recorded in the change log.
/// </summary>
public sealed class AssistentVerbrauch : IMandantOwned
{
    public const int ZweckMaxLength = 64;

    private AssistentVerbrauch()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public DateTimeOffset Am { get; private set; }

    /// <summary>„Assistent“ for the chat, else the name of the structured answer.</summary>
    public string Zweck { get; private set; } = string.Empty;

    public int EingabeTokens { get; private set; }

    /// <summary>The part of <see cref="EingabeTokens"/> the service read from its cache.</summary>
    public int GecachteTokens { get; private set; }

    public int AusgabeTokens { get; private set; }

    /// <summary>Pages read by the text recognition of scanned Unterlagen (Zweck „Texterkennung“); no tokens then.</summary>
    public int Seiten { get; private set; }

    /// <summary>
    /// The tier the call was asked in: decides the monthly limit the tokens count against, and their price in the estimate
    /// (the cheap tier at the prices of its own deployment, or at the standard prices while no such deployment is set and the
    /// standard one answers).
    /// </summary>
    public ModellStufe Stufe { get; private set; }

    public static AssistentVerbrauch Erfassen(Guid id, Guid mandantId, DateTimeOffset am, string zweck, int eingabeTokens, int gecachteTokens, int ausgabeTokens, int seiten = 0, ModellStufe stufe = ModellStufe.Standard)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A use of the model needs its ID and Mandant.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(zweck);
        if (eingabeTokens < 0 || gecachteTokens < 0 || ausgabeTokens < 0 || seiten < 0 || gecachteTokens > eingabeTokens)
        {
            throw new ArgumentOutOfRangeException(nameof(eingabeTokens), "Token counts are not negative, and the cached ones are part of the input.");
        }

        return new AssistentVerbrauch
        {
            Id = id,
            MandantId = mandantId,
            Am = am,
            Zweck = zweck.Length > ZweckMaxLength ? zweck[..ZweckMaxLength] : zweck,
            EingabeTokens = eingabeTokens,
            GecachteTokens = gecachteTokens,
            AusgabeTokens = ausgabeTokens,
            Seiten = seiten,
            Stufe = stufe,
        };
    }
}
