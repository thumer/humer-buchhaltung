using System.Text;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// Whether two names of a partner mean the same firm: compared without case, punctuation, umlauts and legal form
/// („Elektro-Probe GmbH“ and „Elektro Probe“ are the same), and with a small tolerance for a typo.
/// </summary>
public static class PartnerNamen
{
    /// <summary>Words of a legal form or a filler that say nothing about who it is.</summary>
    private static readonly HashSet<string> Rechtsformen = new(StringComparer.Ordinal)
    {
        "gmbh", "gesmbh", "ges", "mbh", "ag", "kg", "og", "eu", "gesbr", "gbr", "co", "und", "se", "eg", "gen", "ltd", "inc", "sarl", "bv", "srl", "sro",
        "firma", "fa",
    };

    /// <summary>A name compared without case, punctuation, umlauts and legal form; null when nothing is left.</summary>
    public static string? Normalisiert(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var lower = name.ToLowerInvariant()
            .Replace("ä", "ae", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal)
            .Replace("&", " ", StringComparison.Ordinal)
            .Replace("e.u.", " ", StringComparison.Ordinal)
            .Replace("e. u.", " ", StringComparison.Ordinal);
        var builder = new StringBuilder(lower.Length);
        foreach (var zeichen in lower)
        {
            builder.Append(char.IsLetterOrDigit(zeichen) ? zeichen : ' ');
        }

        var woerter = builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(wort => !Rechtsformen.Contains(wort)).ToList();
        return woerter.Count == 0 ? null : string.Join(' ', woerter);
    }

    /// <summary>
    /// Whether the names are the same, or so nearly the same that a typo or a second spelling is likely: equal once
    /// normalised, or apart by at most one letter in names of up to ten letters and two in longer ones (without blanks).
    /// Short names (fewer than five letters) must be equal: „Elba“ and „Alba“ are different firms.
    /// </summary>
    public static bool FastGleich(string? links, string? rechts)
    {
        var a = Normalisiert(links)?.Replace(" ", string.Empty, StringComparison.Ordinal);
        var b = Normalisiert(rechts)?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (a is null || b is null)
        {
            return false;
        }

        if (a == b)
        {
            return true;
        }

        var kuerzer = Math.Min(a.Length, b.Length);
        if (kuerzer < 5)
        {
            return false;
        }

        var erlaubt = kuerzer <= 10 ? 1 : 2;
        return Math.Abs(a.Length - b.Length) <= erlaubt && Abstand(a, b, erlaubt) <= erlaubt;
    }

    /// <summary>
    /// Whether one name, normalised, is contained in the other in whole words: a short name against the full name of the firm
    /// („Elektro Probe“ in „Elektro Probe Haustechnik GmbH“). Names of fewer than four letters say too little.
    /// </summary>
    public static bool EinerImAnderen(string? links, string? rechts)
    {
        var a = Normalisiert(links);
        var b = Normalisiert(rechts);
        if (a is null || b is null)
        {
            return false;
        }

        var (kurz, lang) = a.Length <= b.Length ? (a, b) : (b, a);
        return kurz.Replace(" ", string.Empty, StringComparison.Ordinal).Length >= 4 && $" {lang} ".Contains($" {kurz} ", StringComparison.Ordinal);
    }

    /// <summary>The Levenshtein distance, stopped once it exceeds <paramref name="grenze"/>.</summary>
    internal static int Abstand(string a, string b, int grenze)
    {
        var vorher = new int[b.Length + 1];
        var jetzt = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            vorher[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            jetzt[0] = i;
            var kleinstes = jetzt[0];
            for (var j = 1; j <= b.Length; j++)
            {
                var kosten = a[i - 1] == b[j - 1] ? 0 : 1;
                jetzt[j] = Math.Min(Math.Min(jetzt[j - 1] + 1, vorher[j] + 1), vorher[j - 1] + kosten);
                kleinstes = Math.Min(kleinstes, jetzt[j]);
            }

            if (kleinstes > grenze)
            {
                return kleinstes;
            }

            (vorher, jetzt) = (jetzt, vorher);
        }

        return vorher[b.Length];
    }
}
