using System.Globalization;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Application.Assistent;

/// <summary>
/// Prices of the model per million tokens, with the day and the source they were read from; vectors have their own, and the
/// text recognition of scans its price per thousand pages.
/// </summary>
public sealed record AssistentPreise(decimal EingabeJeMillion, decimal GecachteEingabeJeMillion, decimal AusgabeJeMillion, string Stand, decimal EinbettungJeMillion = 0m, decimal TexterkennungJeTausendSeiten = 0m);

/// <summary>
/// The tokens of the cheap tier in a month with the prices they are estimated at; <see cref="Preise"/> null: they have none
/// and are left out of the estimate.
/// </summary>
public sealed record GuenstigeTokens(long Eingabe, long Gecacht, long Ausgabe, AssistentPreise? Preise);

/// <summary>
/// The rules of the Assistent that need neither database nor service: how long a question may be, which citations of an
/// answer stand, what a month of tokens roughly costs, and the title a new thread takes from its first question.
/// </summary>
public static partial class AssistentRegeln
{
    /// <summary>The longest question, in characters.</summary>
    public const int MaxFrageZeichen = 4000;

    /// <summary>The longest answer kept, in characters; a longer one is cut with a note.</summary>
    public const int MaxAntwortZeichen = 12_000;

    /// <summary>The title of a thread before its first question.</summary>
    public const string NeuerThread = "Neuer Thread";

    /// <summary>
    /// The answer as it is kept: every mark „[V3]“ that names a Vorgang a tool of this answer returned stays, every other
    /// mark goes (the model cannot invent a link). Returns the cited Vorgänge in the order of their first mark.
    /// </summary>
    public static (string Text, IReadOnlyList<AssistentVerweis> Verweise) Zitate(string text, IReadOnlyList<AssistentVerweis> gelesen)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(gelesen);
        var bekannt = gelesen.ToDictionary(verweis => verweis.Ref, StringComparer.Ordinal);
        var zitiert = new List<AssistentVerweis>();
        var bereinigt = Zitat().Replace(text, match =>
        {
            var marken = new List<string>();
            foreach (var mark in match.Groups["refs"].Value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!bekannt.TryGetValue(mark, out var verweis))
                {
                    continue;
                }

                if (!zitiert.Contains(verweis))
                {
                    zitiert.Add(verweis);
                }

                marken.Add($"[{mark}]");
            }

            return string.Concat(marken);
        });

        // The cards stand below the answer; a mark for them in the text is no link.
        bereinigt = Kartenmarke().Replace(bereinigt, string.Empty);
        bereinigt = MehrfacheLeerzeichen().Replace(bereinigt, " ").Trim();
        if (bereinigt.Length > MaxAntwortZeichen)
        {
            bereinigt = bereinigt[..MaxAntwortZeichen] + " … (gekürzt)";
        }

        return (bereinigt, zitiert);
    }

    /// <summary>The sentence the server adds to an answer on tax questions that cites no Unterlage.</summary>
    public const string AusAllgemeinemWissen =
        "Hinweis: Diese Antwort stützt sich auf keine Stelle der hinterlegten Unterlagen, sondern auf das allgemeine Wissen des Sprachmodells. Beträge, Grenzen und Fristen können sich geändert haben; bitte vor einer Entscheidung prüfen, im Zweifel mit der Steuerberatung.";

    /// <summary>
    /// The answer as kept when the Unterlagen were searched for it (<paramref name="belegpflicht"/>): unless it cites a
    /// section of a Unterlage, the server adds <see cref="AusAllgemeinemWissen"/>. The model may answer from its own
    /// knowledge, but such an answer never stands as if it were supported, whatever the model wrote.
    /// </summary>
    public static string MitBelegpflicht(string text, IReadOnlyList<AssistentVerweis> zitiert, bool belegpflicht)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(zitiert);
        return belegpflicht && !zitiert.Any(verweis => verweis.Art is VerweisArt.Unterlage or VerweisArt.EigeneUnterlage)
            ? $"{text}\n\n{AusAllgemeinemWissen}"
            : text;
    }

    /// <summary>An earlier answer as the model reads it again: its marks replaced by the names of the Vorgänge.</summary>
    public static string OhneMarken(string text, IReadOnlyList<AssistentVerweis> verweise)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(verweise);
        var namen = verweise.ToDictionary(verweis => verweis.Ref, verweis => verweis.Bezeichnung, StringComparer.Ordinal);
        return Zitat().Replace(text, match => string.Join(
            ' ',
            match.Groups["refs"].Value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(mark => namen.TryGetValue(mark, out var name) ? $"({name})" : string.Empty)
                .Where(name => name.Length > 0)));
    }

    /// <summary>The title a thread takes from its first question: its first line, shortened at a word.</summary>
    public static string TitelAus(string frage)
    {
        ArgumentNullException.ThrowIfNull(frage);
        var zeile = frage.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? NeuerThread;
        const int Laenge = 60;
        if (zeile.Length <= Laenge)
        {
            return zeile;
        }

        var schnitt = zeile.LastIndexOf(' ', Laenge);
        return (schnitt > 20 ? zeile[..schnitt] : zeile[..Laenge]).TrimEnd() + " …";
    }

    /// <summary>
    /// What the tokens of a month roughly cost: input without the cached part, the cached part, the output and the tokens of
    /// vectors (<paramref name="einbettung"/>), each at its price, and the pages of text recognition (<paramref name="seiten"/>)
    /// at the price per thousand pages; with <paramref name="guenstig"/> the tokens of the cheap tier at their own prices.
    /// Rounded to cents once, from the sum. Each part counts only where it has prices; null when no part has any.
    /// </summary>
    public static decimal? Euro(long eingabe, long gecacht, long ausgabe, AssistentPreise? preise, long einbettung = 0, long seiten = 0, GuenstigeTokens? guenstig = null)
    {
        decimal? standard = preise is null
            ? null
            : Tokens(eingabe, gecacht, ausgabe, preise) + einbettung * preise.EinbettungJeMillion / 1_000_000m + seiten * preise.TexterkennungJeTausendSeiten / 1_000m;
        decimal? billig = guenstig is { Preise: { } guenstigePreise } ? Tokens(guenstig.Eingabe, guenstig.Gecacht, guenstig.Ausgabe, guenstigePreise) : null;
        return standard is null && billig is null
            ? null
            : Math.Round((standard ?? 0m) + (billig ?? 0m), 2, MidpointRounding.AwayFromZero);
    }

    private static decimal Tokens(long eingabe, long gecacht, long ausgabe, AssistentPreise preise) =>
        ((eingabe - gecacht) * preise.EingabeJeMillion + gecacht * preise.GecachteEingabeJeMillion + ausgabe * preise.AusgabeJeMillion) / 1_000_000m;

    /// <summary>The month as „2026-12“.</summary>
    public static string Monat(DateOnly tag) => tag.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // Linear time whatever the model writes: the separators would otherwise let the engine try many ways back.
    [GeneratedRegex(@"\[(?<refs>V\d{1,4}(?:\s*[,;]?\s*V\d{1,4})*)\]", RegexOptions.NonBacktracking)]
    private static partial Regex Zitat();

    [GeneratedRegex(@"\[K\d{1,2}\]")]
    private static partial Regex Kartenmarke();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.NonBacktracking)]
    private static partial Regex MehrfacheLeerzeichen();
}
