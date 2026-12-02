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

    /// <summary>
    /// A pattern for SQL <c>LIKE</c> that matches every text in which <see cref="Wortanteil"/> could find this search word – and
    /// some more, never less: each letter stands for every letter that becomes it without accents and in lower case („[uUüÜúù…]“),
    /// a run of „s“ also for „ß“, and after „a“, „o“, „u“ anything may follow, for the „e“ of „ae“, „oe“, „ue“. So the database
    /// hands over only sections that hold a word of the question, and the share of the words stays what it was.
    /// </summary>
    public static string LikeMuster(string suchwort)
    {
        ArgumentNullException.ThrowIfNull(suchwort);
        var muster = new StringBuilder("%");
        for (var index = 0; index < suchwort.Length; index++)
        {
            var zeichen = suchwort[index];
            if (zeichen == 's')
            {
                while (index + 1 < suchwort.Length && suchwort[index + 1] == 's')
                {
                    index++;
                }

                muster.Append('[').Append(Varianten['s']).Append("]%");
                continue;
            }

            muster.Append(Varianten.TryGetValue(zeichen, out var varianten) ? $"[{varianten}]" : zeichen.ToString());
            if (zeichen is 'a' or 'o' or 'u')
            {
                muster.Append('%');
            }
        }

        return muster.Append('%').ToString();
    }

    /// <summary>Per letter of a search word every Latin letter that becomes it („a“: a, A, ä, Ä, á, …); „s“ also has „ß“.</summary>
    private static readonly Dictionary<char, string> Varianten = BuchstabenVarianten();

    private static Dictionary<char, string> BuchstabenVarianten()
    {
        var gruppen = new SortedDictionary<char, SortedSet<char>>();
        foreach (var code in Enumerable.Range(0x41, 0x24F - 0x41 + 1).Concat(Enumerable.Range(0x1E00, 0x1EFF - 0x1E00 + 1)))
        {
            var zeichen = (char)code;
            if (!char.IsLetter(zeichen) || Ohne(char.ToLowerInvariant(zeichen).ToString()) is not { Length: 1 } basis)
            {
                continue;
            }

            if (!gruppen.TryGetValue(basis[0], out var gruppe))
            {
                gruppen[basis[0]] = gruppe = [];
            }

            gruppe.Add(zeichen);
        }

        gruppen['s'].UnionWith(['ß', 'ẞ']);
        return gruppen.Where(gruppe => gruppe.Value.Count > 1).ToDictionary(gruppe => gruppe.Key, gruppe => string.Concat(gruppe.Value));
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
