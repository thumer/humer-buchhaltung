using System.Text;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Bank;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <summary>One section as cut from a document, before it is stored.</summary>
internal sealed record TextAbschnitt(int? Seite, string? Ueberschrift, string Text);

/// <summary>
/// Cuts a document into the sections the Assistent searches and cites: a PDF by pages (its words from the text layer, the
/// same reading <see cref="PdfTextschicht"/> does for bank statements), a text by its Markdown headings, both into paragraphs
/// of at most <see cref="UnterlagenAbschnitt.MaxZeichen"/> characters. A short line on its own that does not end like a
/// sentence counts as a heading. Nothing is rewritten: a section is the text as it stands.
/// </summary>
internal static class UnterlagenText
{
    /// <summary>The most sections of one version; a book of several hundred pages fits.</summary>
    public const int MaxAbschnitte = 3000;

    /// <summary>Less text than this in a whole PDF means a scan without text layer.</summary>
    private const int MindestZeichen = 40;

    private const int UeberschriftMax = 90;

    /// <summary>
    /// The sections of a PDF, or null when it has no usable text layer (a scan), cannot be read, or – with
    /// <paramref name="zuGross"/> – has more pages or words than the reader of the text layer takes.
    /// </summary>
    public static IReadOnlyList<TextAbschnitt>? AusPdf(byte[] inhalt, CancellationToken cancellationToken, out bool zuGross)
    {
        if (PdfTextschicht.Lesen(inhalt, cancellationToken, out zuGross) is not { } seiten)
        {
            return null;
        }

        var abschnitte = new List<TextAbschnitt>();
        string? ueberschrift = null;
        foreach (var seite in seiten)
        {
            var absaetze = Absaetze(Zeilen(seite));
            ueberschrift = Schneiden(absaetze, seite.Nummer, ueberschrift, abschnitte);
        }

        return abschnitte.Sum(abschnitt => abschnitt.Text.Length) < MindestZeichen ? null : Begrenzt(abschnitte);
    }

    /// <summary>The sections of a text (Markdown or plain): headings start with „#“, paragraphs are parted by blank lines.</summary>
    public static IReadOnlyList<TextAbschnitt> AusText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var abschnitte = new List<TextAbschnitt>();
        string? ueberschrift = null;
        var absatz = new StringBuilder();
        var absaetze = new List<string>();

        void Absatz()
        {
            if (absatz.Length > 0)
            {
                absaetze.Add(absatz.ToString().Trim());
                absatz.Clear();
            }
        }

        foreach (var roh in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var zeile = roh.TrimEnd();
            if (zeile.TrimStart().StartsWith('#'))
            {
                Absatz();
                ueberschrift = Schneiden(absaetze, null, ueberschrift, abschnitte);
                absaetze.Clear();
                ueberschrift = zeile.TrimStart().TrimStart('#').Trim() is { Length: > 0 } titel ? titel : ueberschrift;
                continue;
            }

            if (zeile.Length == 0)
            {
                Absatz();
                continue;
            }

            absatz.Append(absatz.Length > 0 ? " " : string.Empty).Append(zeile.Trim());
        }

        Absatz();
        Schneiden(absaetze, null, ueberschrift, abschnitte);
        return Begrenzt(abschnitte);
    }

    /// <summary>The lines of a page, top to bottom, each with its words left to right; a gap in the baselines marks a new paragraph.</summary>
    private static List<(string Text, bool NeuerAbsatz)> Zeilen(PdfSeite seite)
    {
        var zeilen = seite.Woerter
            .GroupBy(wort => Math.Round(wort.Grundlinie / 2.0))
            .OrderByDescending(gruppe => gruppe.Key)
            .Select(gruppe => (Grundlinie: gruppe.Key * 2.0, Text: string.Join(' ', gruppe.OrderBy(wort => wort.Links).Select(wort => wort.Text))))
            .Where(zeile => zeile.Text.Trim().Length > 0)
            .ToList();
        var abstaende = zeilen.Zip(zeilen.Skip(1), (oben, unten) => oben.Grundlinie - unten.Grundlinie).Where(abstand => abstand > 0).OrderBy(abstand => abstand).ToList();
        var ueblich = abstaende.Count > 0 ? abstaende[abstaende.Count / 2] : 12.0;
        return [.. zeilen.Select((zeile, index) => (zeile.Text.Trim(), index > 0 && zeilen[index - 1].Grundlinie - zeile.Grundlinie > ueblich * 1.6))];
    }

    private static List<string> Absaetze(List<(string Text, bool NeuerAbsatz)> zeilen)
    {
        var absaetze = new List<string>();
        var absatz = new StringBuilder();
        foreach (var (text, neu) in zeilen)
        {
            // A short line that does not end like a sentence stands on its own: it may be a heading.
            var allein = text.Length <= UeberschriftMax && !text.EndsWith('.') && !text.EndsWith(',') && !text.EndsWith(';');
            if ((neu || allein) && absatz.Length > 0)
            {
                absaetze.Add(absatz.ToString());
                absatz.Clear();
            }

            absatz.Append(absatz.Length > 0 ? " " : string.Empty).Append(text);
            if (allein)
            {
                absaetze.Add(absatz.ToString());
                absatz.Clear();
            }
        }

        if (absatz.Length > 0)
        {
            absaetze.Add(absatz.ToString());
        }

        return absaetze;
    }

    /// <summary>Puts the paragraphs of one page or heading into sections; returns the heading that holds at the end.</summary>
    private static string? Schneiden(List<string> absaetze, int? seite, string? ueberschrift, List<TextAbschnitt> abschnitte)
    {
        var teil = new StringBuilder();

        void Fertig()
        {
            if (teil.Length > 0)
            {
                abschnitte.Add(new TextAbschnitt(seite, ueberschrift, teil.ToString().Trim()));
                teil.Clear();
            }
        }

        foreach (var absatz in absaetze)
        {
            if (seite is not null && absatz.Length <= UeberschriftMax && !absatz.EndsWith('.') && absatz.Any(char.IsLetter) && teil.Length == 0)
            {
                // A short line before any text of a section: the heading of what follows.
                ueberschrift = absatz;
                continue;
            }

            foreach (var stueck in Stuecke(absatz))
            {
                if (teil.Length + stueck.Length + 2 > UnterlagenAbschnitt.MaxZeichen)
                {
                    Fertig();
                }

                teil.Append(teil.Length > 0 ? "\n\n" : string.Empty).Append(stueck);
            }
        }

        Fertig();
        return ueberschrift;
    }

    /// <summary>A paragraph longer than a section, cut at sentence ends (else at spaces).</summary>
    private static IEnumerable<string> Stuecke(string absatz)
    {
        var rest = absatz;
        while (rest.Length > UnterlagenAbschnitt.MaxZeichen)
        {
            var schnitt = rest.LastIndexOf(". ", UnterlagenAbschnitt.MaxZeichen - 2, StringComparison.Ordinal);
            schnitt = schnitt > UnterlagenAbschnitt.MaxZeichen / 3 ? schnitt + 1 : rest.LastIndexOf(' ', UnterlagenAbschnitt.MaxZeichen - 1);
            schnitt = schnitt > 0 ? schnitt : UnterlagenAbschnitt.MaxZeichen;
            yield return rest[..schnitt].Trim();
            rest = rest[schnitt..].Trim();
        }

        if (rest.Length > 0)
        {
            yield return rest;
        }
    }

    private static List<TextAbschnitt> Begrenzt(List<TextAbschnitt> abschnitte) =>
        abschnitte.Count > MaxAbschnitte ? abschnitte[..MaxAbschnitte] : abschnitte;
}
