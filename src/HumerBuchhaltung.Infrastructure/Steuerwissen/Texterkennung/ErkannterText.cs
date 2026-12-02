using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>A paragraph or heading of a recognised page, cleaned, before it is cut into sections.</summary>
internal sealed record ErkannterAbsatz(bool Ueberschrift, string Text);

/// <summary>
/// The rules for text read from a scan: which PDF is read that way, how the Markdown of the service is split into its pages
/// and cleaned into paragraphs and headings, so that the same cutting as for every Unterlage makes its sections.
/// </summary>
/// <remarks>
/// <para>
/// The Markdown of Azure AI Content Understanding (GitHub Flavored Markdown) carries the page as HTML comments
/// (<c>&lt;!-- PageNumber="1" --&gt;</c>, <c>PageHeader</c>, <c>PageFooter</c>, <c>&lt;!-- PageBreak --&gt;</c>): they go,
/// header and footer included, because they repeat on every page and say nothing about the content. Tables come as HTML;
/// each row becomes a line of its cells, parted by „ | “, the caption a line of its own. Figures keep their text, barcodes
/// go. Escaped characters (<c>\*</c>, <c>\_</c>) are taken back. A line <c># …</c> to <c>###### …</c> is a heading.
/// </para>
/// <para>Nothing is rewritten beyond that: every word the service read stands once in a text or a heading, in its order.</para>
/// </remarks>
internal static partial class ErkannterText
{
    /// <summary>Fewer visible characters than this in the text layer of a page: the page counts as without text.</summary>
    public const int MindestZeichenJeSeite = 20;

    /// <summary>Fewer visible characters than this in the whole text layer: the PDF is a scan.</summary>
    public const int MindestZeichen = 40;

    /// <summary>
    /// Whether a PDF is read by text recognition rather than by its text layer: when the text layer as a whole has less
    /// than <see cref="MindestZeichen"/> visible characters, or when at least a quarter of its pages has less than
    /// <see cref="MindestZeichenJeSeite"/>. A single empty page in a long document with text (a cover, a blank back page)
    /// does not make it a scan; its text layer is used, and what such a page holds is not searched.
    /// </summary>
    public static bool IstScan(IReadOnlyList<int> zeichenJeSeite)
    {
        ArgumentNullException.ThrowIfNull(zeichenJeSeite);
        if (zeichenJeSeite.Count == 0 || zeichenJeSeite.Sum() < MindestZeichen)
        {
            return true;
        }

        var ohneText = zeichenJeSeite.Count(zeichen => zeichen < MindestZeichenJeSeite);
        return ohneText * 4 >= zeichenJeSeite.Count;
    }

    /// <summary>
    /// The pages of a result of the analysis (<c>result.contents[]</c>): each content's Markdown, split by its
    /// <c>pages[].spans</c> (offsets in UTF-16, as requested) or, without them, at <c>&lt;!-- PageBreak --&gt;</c> counted
    /// from <c>startPageNumber</c>. Pages beyond <paramref name="maxSeiten"/> are left out.
    /// </summary>
    public static IReadOnlyList<ErkannteSeite> Seiten(JsonElement result, int maxSeiten)
    {
        var seiten = new List<ErkannteSeite>();
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("contents", out var contents) || contents.ValueKind != JsonValueKind.Array)
        {
            return seiten;
        }

        foreach (var content in contents.EnumerateArray())
        {
            if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty("markdown", out var md) || md.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var markdown = md.GetString() ?? string.Empty;
            var erste = content.TryGetProperty("startPageNumber", out var start) && start.ValueKind == JsonValueKind.Number && start.TryGetInt32(out var nummer) && nummer > 0 ? nummer : 1;
            var nachSpans = NachSpans(content, markdown);
            seiten.AddRange(nachSpans ?? NachSeitenumbruch(markdown, erste));
        }

        return [.. seiten.Where(seite => seite.Nummer <= maxSeiten).OrderBy(seite => seite.Nummer)];
    }

    private static List<ErkannteSeite>? NachSpans(JsonElement content, string markdown)
    {
        if (!content.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array || pages.GetArrayLength() == 0)
        {
            return null;
        }

        var seiten = new List<ErkannteSeite>();
        foreach (var page in pages.EnumerateArray())
        {
            if (page.ValueKind != JsonValueKind.Object
                || !page.TryGetProperty("pageNumber", out var number) || number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out var nummer)
                || !page.TryGetProperty("spans", out var spans) || spans.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var text = new StringBuilder();
            foreach (var span in spans.EnumerateArray())
            {
                if (span.ValueKind != JsonValueKind.Object
                    || !span.TryGetProperty("offset", out var o) || !o.TryGetInt32(out var offset)
                    || !span.TryGetProperty("length", out var l) || !l.TryGetInt32(out var length)
                    || offset < 0 || length < 0 || offset > markdown.Length - length)
                {
                    // Spans that do not fit the text: the page breaks are the safer way.
                    return null;
                }

                text.Append(text.Length > 0 ? "\n" : string.Empty).Append(markdown, offset, length);
            }

            seiten.Add(new ErkannteSeite(nummer, text.ToString()));
        }

        return seiten;
    }

    private static IEnumerable<ErkannteSeite> NachSeitenumbruch(string markdown, int erste) =>
        markdown.Split("<!-- PageBreak -->", StringSplitOptions.None).Select((teil, index) => new ErkannteSeite(erste + index, teil));

    /// <summary>The paragraphs and headings of the Markdown of one page, cleaned as described for the class.</summary>
    public static IReadOnlyList<ErkannterAbsatz> Absaetze(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var text = Tabellen(OhneKommentare(markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')));
        var absaetze = new List<ErkannterAbsatz>();
        var absatz = new StringBuilder();

        void Fertig()
        {
            if (absatz.Length > 0)
            {
                absaetze.Add(new ErkannterAbsatz(false, absatz.ToString()));
                absatz.Clear();
            }
        }

        foreach (var roh in text.Split('\n'))
        {
            var zeile = roh.Trim();
            if (Ueberschrift().Match(zeile) is { Success: true } treffer)
            {
                Fertig();
                var titel = Zeile(treffer.Groups["text"].Value);
                if (titel.Length > 0)
                {
                    // A heading too long for its field is text, so that nothing of it is lost.
                    absaetze.Add(new ErkannterAbsatz(titel.Length <= UnterlagenAbschnitt.UeberschriftMaxLength, titel));
                }

                continue;
            }

            if (Aufzaehlung().IsMatch(zeile))
            {
                // Each item of a list stands on its own, not run together with the one before.
                Fertig();
            }

            var sauber = Zeile(zeile);
            if (sauber.Length == 0)
            {
                Fertig();
                continue;
            }

            absatz.Append(absatz.Length > 0 ? " " : string.Empty).Append(sauber);
        }

        Fertig();
        return absaetze;
    }

    /// <summary>Removes every HTML comment: page number, header, footer and break of the page.</summary>
    private static string OhneKommentare(string text)
    {
        var ergebnis = new StringBuilder(text.Length);
        var rest = 0;
        int anfang;
        while ((anfang = text.IndexOf("<!--", rest, StringComparison.Ordinal)) >= 0)
        {
            var ende = text.IndexOf("-->", anfang + 4, StringComparison.Ordinal);
            if (ende < 0)
            {
                break;
            }

            ergebnis.Append(text, rest, anfang - rest).Append('\n');
            rest = ende + 3;
        }

        return ergebnis.Append(text, rest, text.Length - rest).ToString();
    }

    /// <summary>Every HTML table as lines: the caption, then each row with its cells parted by „ | “, each a paragraph.</summary>
    private static string Tabellen(string text)
    {
        var ergebnis = new StringBuilder(text.Length);
        var rest = 0;
        int anfang;
        while ((anfang = text.IndexOf("<table", rest, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var ende = text.IndexOf("</table>", anfang, StringComparison.OrdinalIgnoreCase);
            if (ende < 0)
            {
                break;
            }

            ergebnis.Append(text, rest, anfang - rest).Append("\n\n");
            var tabelle = text[anfang..ende];
            if (Beschriftung().Match(tabelle) is { Success: true } beschriftung && Zelle(beschriftung.Groups["text"].Value) is { Length: > 0 } titel)
            {
                ergebnis.Append(titel).Append("\n\n");
            }

            foreach (Match reihe in Reihe().Matches(tabelle))
            {
                var zellen = Zellen().Matches(reihe.Groups["inhalt"].Value).Select(zelle => Zelle(zelle.Groups["text"].Value)).ToList();
                while (zellen.Count > 0 && zellen[^1].Length == 0)
                {
                    zellen.RemoveAt(zellen.Count - 1);
                }

                if (zellen.Any(zelle => zelle.Length > 0))
                {
                    ergebnis.Append(string.Join(" | ", zellen)).Append("\n\n");
                }
            }

            rest = ende + "</table>".Length;
        }

        return ergebnis.Append(text, rest, text.Length - rest).ToString();
    }

    /// <summary>The text of a cell: tags out, entities decoded, in one line.</summary>
    private static string Zelle(string html) => Zeile(Tag().Replace(html.Replace("<br", " <br", StringComparison.OrdinalIgnoreCase), " "));

    /// <summary>One line cleaned: figures as their text, barcodes out, known tags out, entities and escapes taken back.</summary>
    private static string Zeile(string zeile)
    {
        var text = Bild().Replace(zeile, treffer => treffer.Groups["ziel"].Value.StartsWith("barcodes/", StringComparison.OrdinalIgnoreCase) ? " " : $" {treffer.Groups["text"].Value} ");
        text = BekanntesTag().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        text = Maskiert().Replace(text, "${zeichen}");
        return Leerraum().Replace(text, " ").Trim();
    }

    [GeneratedRegex(@"^#{1,6}[ \t]+(?<text>.*?)[ \t#]*$")]
    private static partial Regex Ueberschrift();

    [GeneratedRegex(@"^(?:[-*+]|\d{1,3}[.)])[ \t]+", RegexOptions.NonBacktracking)]
    private static partial Regex Aufzaehlung();

    [GeneratedRegex(@"<caption[^>]*>(?<text>.*?)</caption>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Beschriftung();

    [GeneratedRegex(@"<tr[^>]*>(?<inhalt>.*?)(?=<tr[\s>]|</tr>|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Reihe();

    [GeneratedRegex(@"<t[hd][^>]*>(?<text>.*?)(?=<t[hd][\s>]|</t[hd]>|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Zellen();

    [GeneratedRegex(@"<[^<>]*>", RegexOptions.NonBacktracking)]
    private static partial Regex Tag();

    [GeneratedRegex(@"</?(?:figure|figcaption|br|p|span|div|sup|sub|b|i|u|strong|em)\b[^<>]*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex BekanntesTag();

    [GeneratedRegex(@"!\[(?<text>[^\]]*)\]\((?<ziel>[^)\s]*)(?:\s+""[^""]*"")?\)", RegexOptions.NonBacktracking)]
    private static partial Regex Bild();

    [GeneratedRegex(@"\\(?<zeichen>[!-/:-@\[-`{-~])", RegexOptions.NonBacktracking)]
    private static partial Regex Maskiert();

    [GeneratedRegex(@"\s+", RegexOptions.NonBacktracking)]
    private static partial Regex Leerraum();
}
