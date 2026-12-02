using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Steuerwissen;

/// <summary>
/// One section of a Unterlage as it is searched and cited: its number, the page (in a PDF) and heading it stands under,
/// its text word for word, and – once prepared – its vector for the search by meaning (32-bit floats, as bytes).
/// </summary>
/// <remarks>
/// Sections are made once from the file of a version and never changed but for the vector; they are derived from the stored
/// file and not recorded in the change log, the Unterlage is.
/// </remarks>
public abstract class UnterlagenAbschnitt
{
    public const int UeberschriftMaxLength = 300;

    /// <summary>The longest section; a longer passage is split.</summary>
    public const int MaxZeichen = 1600;

    public Guid Id { get; protected set; }

    public Guid UnterlageId { get; protected set; }

    /// <summary>From 1, in the order of the document.</summary>
    public int Nr { get; protected set; }

    /// <summary>The page of a PDF; null for a text.</summary>
    public int? Seite { get; protected set; }

    public string? Ueberschrift { get; protected set; }

    public string Text { get; protected set; } = string.Empty;

    /// <summary>The vector for the search by meaning; null until prepared.</summary>
    public byte[]? Einbettung { get; protected set; }

    protected void Anlegen(Guid id, Guid unterlageId, int nr, int? seite, string? ueberschrift, string text)
    {
        if (id == Guid.Empty || unterlageId == Guid.Empty || nr < 1)
        {
            throw new ArgumentException("A section needs its ID, its Unterlage and a number from 1.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        // Never cut silently: what is cited must be the text as it stands. The cutter keeps sections within these lengths.
        if (text.Length > MaxZeichen || ueberschrift is { Length: > UeberschriftMaxLength })
        {
            throw new ArgumentException($"A section has at most {MaxZeichen} characters and a heading at most {UeberschriftMaxLength}.");
        }

        Id = id;
        UnterlageId = unterlageId;
        Nr = nr;
        Seite = seite;
        Ueberschrift = ueberschrift;
        Text = text;
    }

    public void Einbetten(byte[] vektor)
    {
        ArgumentNullException.ThrowIfNull(vektor);
        if (vektor.Length == 0 || vektor.Length % sizeof(float) != 0)
        {
            throw new ArgumentException("A vector is a whole number of 32-bit floats.", nameof(vektor));
        }

        Einbettung = vektor;
    }
}

/// <summary>A section of a general Unterlage.</summary>
public sealed class UnterlageAbschnitt : UnterlagenAbschnitt
{
    private UnterlageAbschnitt()
    {
    }

    public static UnterlageAbschnitt Create(Guid id, Guid unterlageId, int nr, int? seite, string? ueberschrift, string text)
    {
        var abschnitt = new UnterlageAbschnitt();
        abschnitt.Anlegen(id, unterlageId, nr, seite, ueberschrift, text);
        return abschnitt;
    }
}

/// <summary>A section of a Unterlage of a Mandant.</summary>
public sealed class MandantUnterlageAbschnitt : UnterlagenAbschnitt, IMandantOwned
{
    private MandantUnterlageAbschnitt()
    {
    }

    public Guid MandantId { get; private set; }

    public static MandantUnterlageAbschnitt Create(Guid id, Guid mandantId, Guid unterlageId, int nr, int? seite, string? ueberschrift, string text)
    {
        if (mandantId == Guid.Empty)
        {
            throw new ArgumentException("A section of a Mandant names its Mandant.", nameof(mandantId));
        }

        var abschnitt = new MandantUnterlageAbschnitt { MandantId = mandantId };
        abschnitt.Anlegen(id, unterlageId, nr, seite, ueberschrift, text);
        return abschnitt;
    }
}

/// <summary>The tokens of one call of the language model for something that belongs to no Mandant (preparing a general Unterlage).</summary>
public sealed class AllgemeinerVerbrauch
{
    public const int ZweckMaxLength = 64;

    private AllgemeinerVerbrauch()
    {
    }

    public Guid Id { get; private set; }

    public DateTimeOffset Am { get; private set; }

    public string Zweck { get; private set; } = string.Empty;

    public int EingabeTokens { get; private set; }

    public int AusgabeTokens { get; private set; }

    /// <summary>Pages read by the text recognition of scanned general Unterlagen (Zweck „Texterkennung“).</summary>
    public int Seiten { get; private set; }

    public static AllgemeinerVerbrauch Erfassen(Guid id, DateTimeOffset am, string zweck, int eingabeTokens, int ausgabeTokens, int seiten = 0)
    {
        if (id == Guid.Empty || eingabeTokens < 0 || ausgabeTokens < 0 || seiten < 0)
        {
            throw new ArgumentException("A use of the model needs its ID and token counts that are not negative.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(zweck);
        return new AllgemeinerVerbrauch
        {
            Id = id,
            Am = am,
            Zweck = zweck.Length > ZweckMaxLength ? zweck[..ZweckMaxLength] : zweck,
            EingabeTokens = eingabeTokens,
            AusgabeTokens = ausgabeTokens,
            Seiten = seiten,
        };
    }
}
