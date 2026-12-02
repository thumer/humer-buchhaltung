using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <summary>
/// The arithmetic of the search, apart from database and service: vectors as bytes and back (32-bit floats, little endian –
/// the bytes restore unchanged from a backup), the cosine of two unit vectors, and the words of a question for the search by
/// words that stands in where there are no vectors.
/// </summary>
internal static partial class SuchRegeln
{
    /// <summary>Below this a section is no hit by meaning: it shares no more with the question than any text of the field.</summary>
    public const double MindestAehnlichkeit = 0.30;

    /// <summary>Below this share of the words of the question a section is no hit by words.</summary>
    public const double MindestWortanteil = 0.34;

    private static readonly HashSet<string> Fuellwoerter = new(StringComparer.Ordinal)
    {
        "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "und", "oder", "aber", "wie", "was", "wer",
        "wann", "wo", "wieviel", "viel", "hoch", "ist", "sind", "wird", "werden", "wurde", "kann", "darf", "muss", "soll", "gilt",
        "beträgt", "betragt", "welche", "welcher", "welches", "für", "fur", "mit", "von", "vom", "zu", "zum", "zur", "im", "in", "an",
        "am", "auf", "aus", "bei", "nach", "über", "uber", "unter", "nicht", "auch", "als", "es", "sich", "man", "ich", "wir", "uns",
        "unser", "unsere", "mein", "meine", "jahr", "jahres", "bitte", "dazu", "dafür", "dafur", "noch", "schon", "nur",
    };

    public static byte[] AlsBytes(float[] vektor) => MemoryMarshal.AsBytes(vektor.AsSpan()).ToArray();

    public static float[] AusBytes(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes.AsSpan()).ToArray();

    /// <summary>The cosine of two unit vectors (their dot product); null when they do not fit together.</summary>
    public static double? Aehnlichkeit(float[] frage, byte[]? abschnitt)
    {
        if (abschnitt is null || abschnitt.Length != frage.Length * sizeof(float))
        {
            return null;
        }

        var vektor = MemoryMarshal.Cast<byte, float>(abschnitt.AsSpan());
        double summe = 0;
        for (var i = 0; i < frage.Length; i++)
        {
            summe += frage[i] * vektor[i];
        }

        return summe;
    }

    /// <summary>The words of a question that carry meaning: lower case, without umlauts and filler words, a crude stem.</summary>
    public static IReadOnlyList<string> Suchwoerter(string text) =>
        [.. Woerter(text).Where(wort => wort.Length >= 3 && !Fuellwoerter.Contains(wort) && !Jahreszahl().IsMatch(wort)).Select(Stamm).Distinct()];

    /// <summary>The share of the words of the question found in the text (0 to 1).</summary>
    public static double Wortanteil(IReadOnlyList<string> suchwoerter, string text)
    {
        if (suchwoerter.Count == 0)
        {
            return 0;
        }

        var vorhanden = Woerter(text).Select(Stamm).ToHashSet(StringComparer.Ordinal);
        return suchwoerter.Count(wort => vorhanden.Contains(wort) || vorhanden.Any(anderes => anderes.Length > wort.Length + 2 && anderes.Contains(wort, StringComparison.Ordinal))) / (double)suchwoerter.Count;
    }

    private static IEnumerable<string> Woerter(string text) =>
        WortMuster().Matches(Ohne(text.ToLowerInvariant())).Select(treffer => treffer.Value);

    /// <summary>
    /// „ä“ and „ae“ to „a“ and so on, on both sides alike, so that a question typed without umlauts – either way – finds the
    /// text with them. Lossy („Steuer“ becomes „steur“), but the same for question and text.
    /// </summary>
    private static string Ohne(string text)
    {
        var zerlegt = text.Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormD);
        var ohne = new StringBuilder(zerlegt.Length);
        foreach (var zeichen in zerlegt.Where(zeichen => CharUnicodeInfo.GetUnicodeCategory(zeichen) != UnicodeCategory.NonSpacingMark))
        {
            ohne.Append(zeichen);
        }

        return ohne.Replace("ae", "a").Replace("oe", "o").Replace("ue", "u").ToString();
    }

    private static string Stamm(string wort)
    {
        foreach (var endung in new[] { "en", "er", "es", "em", "e", "n", "s" })
        {
            if (wort.Length > endung.Length + 3 && wort.EndsWith(endung, StringComparison.Ordinal))
            {
                return wort[..^endung.Length];
            }
        }

        return wort;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WortMuster();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex Jahreszahl();
}
