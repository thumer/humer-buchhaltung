using System.Text;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Bank;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <summary>One section as cut from a document, before it is stored.</summary>
internal sealed record TextAbschnitt(int? Seite, string? Ueberschrift, string Text);

/// <summary>
/// What the text layer of a PDF gives: its sections (none when it has practically no text), its pages, and whether it is a
/// scan to be read by text recognition.
/// </summary>
internal sealed record PdfLesung(IReadOnlyList<TextAbschnitt> Abschnitte, int Seiten, bool Scan);

/// <summary>
/// Cuts a document into the sections the Assistent searches and cites: a PDF by its paragraphs (its words from the text layer,
/// the same reading <see cref="PdfTextschicht"/> does for bank statements), a text by its Markdown headings, both into sections
/// of at most <see cref="UnterlagenAbschnitt.MaxZeichen"/> characters. Nothing is rewritten and nothing is left out: every
/// word of the document stands once in a text or a heading, in its order.
/// </summary>
/// <remarks>
/// In a PDF a paragraph ends where the gap between two lines is clearly larger than usual on the page; the lines of a
/// paragraph are joined with a space, a word hyphenated at the end of a line is joined again. A paragraph goes on across a
/// page when the page before ends in the middle of a sentence. A heading is a single short line set apart by a gap before
/// and after, that does not end like a sentence and has text after it – everything else, also such a line at the very end,
/// is text. Headings one after the other are kept together („Kapitel · Abschnitt“).
/// </remarks>
internal static class UnterlagenText
{
    /// <summary>The most sections of one version; a book of several hundred pages fits, more is refused.</summary>
    public const int MaxAbschnitte = 3000;

    /// <summary>Less text than this in a whole PDF means a scan without text layer.</summary>
    private const int MindestZeichen = 40;

    private const int UeberschriftMax = 90;

    /// <summary>A gap this many times the usual line spacing of a page parts two paragraphs.</summary>
    private const double AbsatzAbstand = 1.6;

    private const string UeberschriftenTrenner = " · ";

    /// <summary>Words that follow a hyphen at the end of a line without belonging to the word before („Umsatz- und Vorsteuer“).</summary>
    private static readonly HashSet<string> Bindewoerter = new(StringComparer.Ordinal) { "und", "oder", "bzw", "sowie", "bis", "als", "wie", "noch" };

    private sealed record Zeile(int Seite, string Text, bool AbstandDavor);

    private sealed record Absatz(int? Seite, string Text, bool Ueberschrift);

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

        var abschnitte = Schneiden(Absaetze(Zeilen(seiten)));
        return abschnitte.Sum(abschnitt => abschnitt.Text.Length + (abschnitt.Ueberschrift?.Length ?? 0)) < MindestZeichen ? null : abschnitte;
    }

    /// <summary>
    /// What the text layer of a PDF gives: its sections, its number of pages, and whether it is a scan to be read by text
    /// recognition (<see cref="Texterkennung.ErkannterText.IstScan"/>). Null when it cannot be read or – with
    /// <paramref name="zuGross"/> – has more pages or words than the reader of the text layer takes.
    /// </summary>
    public static PdfLesung? PdfLesen(byte[] inhalt, CancellationToken cancellationToken, out bool zuGross)
    {
        if (PdfTextschicht.Lesen(inhalt, cancellationToken, out zuGross) is not { } seiten)
        {
            return null;
        }

        var zeichen = seiten.Select(seite => seite.Woerter.Sum(wort => wort.Text.Count(zeichen => !char.IsWhiteSpace(zeichen)))).ToList();
        var abschnitte = Schneiden(Absaetze(Zeilen(seiten)));
        var genug = abschnitte.Sum(abschnitt => abschnitt.Text.Length + (abschnitt.Ueberschrift?.Length ?? 0)) >= MindestZeichen;
        return new PdfLesung(genug ? abschnitte : [], seiten.Count, Texterkennung.ErkannterText.IstScan(zeichen));
    }

    /// <summary>
    /// The sections of the pages a text recognition read: each page cleaned (<see cref="Texterkennung.ErkannterText.Absaetze"/>)
    /// and cut like every text, a new section at each page, so that every section keeps the page it stands on.
    /// </summary>
    public static IReadOnlyList<TextAbschnitt> AusSeiten(IReadOnlyList<Application.Steuerwissen.ErkannteSeite> seiten)
    {
        ArgumentNullException.ThrowIfNull(seiten);
        var absaetze = seiten
            .SelectMany(seite => Texterkennung.ErkannterText.Absaetze(seite.Markdown).Select(absatz => new Absatz(seite.Nummer, absatz.Text, absatz.Ueberschrift)))
            .ToList();
        return Schneiden(absaetze);
    }

    /// <summary>The sections of a text (Markdown or plain): headings start with „#“, paragraphs are parted by blank lines.</summary>
    public static IReadOnlyList<TextAbschnitt> AusText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var absaetze = new List<Absatz>();
        var absatz = new StringBuilder();

        void Fertig()
        {
            if (absatz.Length > 0)
            {
                absaetze.Add(new Absatz(null, absatz.ToString().Trim(), false));
                absatz.Clear();
            }
        }

        foreach (var roh in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var zeile = roh.Trim();
            if (zeile.StartsWith('#'))
            {
                Fertig();
                var titel = zeile.TrimStart('#').Trim();
                if (titel.Length > 0)
                {
                    // A heading too long for its field is text, so that nothing of it is lost.
                    absaetze.Add(new Absatz(null, titel, titel.Length <= UnterlagenAbschnitt.UeberschriftMaxLength));
                }

                continue;
            }

            if (zeile.Length == 0)
            {
                Fertig();
                continue;
            }

            absatz.Append(absatz.Length > 0 ? " " : string.Empty).Append(zeile);
        }

        Fertig();
        return Schneiden(absaetze);
    }

    /// <summary>
    /// The lines of all pages in order, each with its words left to right, and whether a gap sets it apart from the line
    /// before. The first line of a page continues the paragraph of the page before when that one ends in a sentence.
    /// </summary>
    private static List<Zeile> Zeilen(IReadOnlyList<PdfSeite> seiten)
    {
        var alle = new List<Zeile>();
        foreach (var seite in seiten)
        {
            var zeilen = seite.Woerter
                .GroupBy(wort => Math.Round(wort.Grundlinie / 2.0))
                .OrderByDescending(gruppe => gruppe.Key)
                .Select(gruppe => (Grundlinie: gruppe.Key * 2.0, Text: string.Join(' ', gruppe.OrderBy(wort => wort.Links).Select(wort => wort.Text)).Trim()))
                .Where(zeile => zeile.Text.Length > 0)
                .ToList();
            var abstaende = zeilen.Zip(zeilen.Skip(1), (oben, unten) => oben.Grundlinie - unten.Grundlinie).Where(abstand => abstand > 0).Order().ToList();
            // The usual spacing: the lower quarter of the gaps, so that a page of few lines and several paragraphs still has it.
            var ueblich = abstaende.Count > 0 ? abstaende[(abstaende.Count - 1) / 4] : 12.0;
            for (var index = 0; index < zeilen.Count; index++)
            {
                var abgesetzt = index > 0
                    ? zeilen[index - 1].Grundlinie - zeilen[index].Grundlinie > ueblich * AbsatzAbstand
                    : alle.Count == 0 || !Fortsetzung(alle[^1].Text, zeilen[index].Text);
                alle.Add(new Zeile(seite.Nummer, zeilen[index].Text, abgesetzt));
            }
        }

        return alle;
    }

    /// <summary>Whether the first line of a page goes on with the last line of the page before: that one ends mid-sentence.</summary>
    private static bool Fortsetzung(string vorher, string erste) =>
        !(vorher.EndsWith('.') || vorher.EndsWith('!') || vorher.EndsWith('?') || vorher.EndsWith(':')) || char.IsLower(erste[0]);

    /// <summary>The paragraphs: lines joined until a gap; a paragraph of one short line that does not end like a sentence may be a heading.</summary>
    private static List<Absatz> Absaetze(List<Zeile> zeilen)
    {
        var absaetze = new List<Absatz>();
        var absatz = new StringBuilder();
        var seite = 0;
        var anzahl = 0;

        void Fertig()
        {
            if (absatz.Length > 0)
            {
                var text = absatz.ToString();
                absaetze.Add(new Absatz(seite, text, anzahl == 1 && KannUeberschriftSein(text)));
                absatz.Clear();
                anzahl = 0;
            }
        }

        foreach (var zeile in zeilen)
        {
            if (zeile.AbstandDavor)
            {
                Fertig();
            }

            if (absatz.Length == 0)
            {
                seite = zeile.Seite;
            }

            Anfuegen(absatz, zeile.Text);
            anzahl++;
        }

        Fertig();
        return absaetze;
    }

    private static bool KannUeberschriftSein(string text) =>
        text.Length <= UeberschriftMax
        && text.Any(char.IsLetter)
        && !char.IsLower(text[0])
        && !(text.EndsWith('.') || text.EndsWith(',') || text.EndsWith(';') || text.EndsWith('-'));

    /// <summary>Appends a line with a space; a word hyphenated at the end of the line before is joined again („Pauschal-“ + „betrag“).</summary>
    private static void Anfuegen(StringBuilder absatz, string zeile)
    {
        if (absatz.Length == 0)
        {
            absatz.Append(zeile);
            return;
        }

        var getrennt = absatz.Length >= 2 && absatz[^1] is '-' or '­' && char.IsLetter(absatz[^2]);
        var weiter = new string([.. zeile.TakeWhile(char.IsLetter)]);
        if (getrennt && weiter.Length > 0 && char.IsLower(weiter[0]) && !Bindewoerter.Contains(weiter))
        {
            absatz.Length--;
            absatz.Append(zeile);
            return;
        }

        absatz.Append(' ').Append(zeile);
    }

    /// <summary>
    /// Puts the paragraphs into sections: a new section at a heading, a new page (a PDF) and where the section would grow
    /// too long. A heading is kept for the sections after it; one without text after it is text.
    /// </summary>
    private static List<TextAbschnitt> Schneiden(List<Absatz> absaetze)
    {
        var abschnitte = new List<TextAbschnitt>();
        var textFolgt = new bool[absaetze.Count];
        for (int index = absaetze.Count - 1, folgt = 0; index >= 0; index--)
        {
            textFolgt[index] = folgt > 0;
            folgt += absaetze[index].Ueberschrift ? 0 : 1;
        }

        string? ueberschrift = null;
        int? ueberschriftSeite = null;
        var nachUeberschrift = false;
        var teil = new StringBuilder();
        int? seite = null;

        void Fertig()
        {
            if (teil.Length > 0)
            {
                abschnitte.Add(new TextAbschnitt(seite, ueberschrift, teil.ToString()));
                teil.Clear();
            }
        }

        for (var index = 0; index < absaetze.Count; index++)
        {
            var absatz = absaetze[index];
            if (absatz.Ueberschrift && textFolgt[index])
            {
                Fertig();
                if (nachUeberschrift && ueberschrift!.Length + UeberschriftenTrenner.Length + absatz.Text.Length <= UnterlagenAbschnitt.UeberschriftMaxLength)
                {
                    ueberschrift += UeberschriftenTrenner + absatz.Text;
                }
                else
                {
                    if (nachUeberschrift)
                    {
                        // Too many headings in a row for one field: the earlier ones stand as text, so that none is lost.
                        abschnitte.Add(new TextAbschnitt(ueberschriftSeite, null, ueberschrift!));
                    }

                    ueberschrift = absatz.Text;
                    ueberschriftSeite = absatz.Seite;
                }

                nachUeberschrift = true;
                continue;
            }

            if (absatz.Ueberschrift)
            {
                // A heading with nothing after it (the last line of the document): text of its own, under no heading.
                Fertig();
                ueberschrift = null;
            }

            nachUeberschrift = false;
            if (teil.Length > 0 && absatz.Seite != seite)
            {
                Fertig();
            }

            foreach (var stueck in Stuecke(absatz.Text))
            {
                if (teil.Length > 0 && teil.Length + stueck.Length + 2 > UnterlagenAbschnitt.MaxZeichen)
                {
                    Fertig();
                }

                if (teil.Length == 0)
                {
                    seite = absatz.Seite;
                }

                teil.Append(teil.Length > 0 ? "\n\n" : string.Empty).Append(stueck);
            }
        }

        Fertig();
        return abschnitte;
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
}
