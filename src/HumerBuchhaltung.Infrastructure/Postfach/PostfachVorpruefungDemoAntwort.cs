using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: what the stand-in for the language model answers to the judgement of an attachment, deterministic and
/// from the input alone.
/// </summary>
/// <remarks>
/// With text, only the text counts (not the subject, which a mail with an invoice and its terms shares for both): a
/// doctor's letter or findings are private („nein“, no firm), terms and conditions are no Beleg, an invoice is one,
/// everything else is unsure. The firm is the one listed whose name stands in the text, if exactly one does, else
/// „unklar“. Without text: a file name or subject with „Rechnung“, „Beleg“ or „Kassenbon“ is unsure, anything else no
/// Beleg; the firm is „unklar“.
/// </remarks>
internal sealed class PostfachVorpruefungDemoAntwort : IDemoStrukturierteAntwort
{
    private static readonly string[] Privat = ["Arztbrief", "Befund"];

    private static readonly string[] BelegImNamen = ["Rechnung", "Beleg", "Kassenbon"];

    public string SchemaName => PostfachVorpruefungRegeln.SchemaName;

    public string Antworten(StrukturierteAnfrage anfrage)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        using var eingabe = JsonDocument.Parse(anfrage.Eingabe);
        var root = eingabe.RootElement;
        var text = Text(root, "text");
        var namen = root.TryGetProperty("firmen", out var firmen) && firmen.ValueKind == JsonValueKind.Array
            ? firmen.EnumerateArray().Select(firma => Text(firma, "name")).ToList()
            : [];

        string beleg, art;
        var firma = PostfachVorpruefungRegeln.UnklareFirma;
        if (text.Length == 0)
        {
            var hinweis = $"{Text(root, "dateiname")} {Text(root, "betreff")}";
            (beleg, art) = BelegImNamen.Any(wort => hinweis.Contains(wort, StringComparison.OrdinalIgnoreCase)) ? ("unsicher", "Sonstiges") : ("nein", "Sonstiges");
        }
        else if (Privat.Any(wort => text.Contains(wort, StringComparison.OrdinalIgnoreCase)))
        {
            (beleg, art, firma) = ("nein", "Sonstiges", PostfachVorpruefungRegeln.KeineFirma);
        }
        else
        {
            (beleg, art) =
                text.Contains("Allgemeine Geschäftsbedingungen", StringComparison.OrdinalIgnoreCase) ? ("nein", "Agb")
                : text.Contains("Rechnung", StringComparison.OrdinalIgnoreCase) ? ("ja", "Rechnung")
                : ("unsicher", "Sonstiges");
            var treffer = namen
                .Select((name, index) => (name, index))
                .Where(eintrag => eintrag.name.Length > 0 && text.Contains(eintrag.name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (treffer.Count == 1)
            {
                firma = (treffer[0].index + 1).ToString(CultureInfo.InvariantCulture);
            }
        }

        return namen.Count == 0
            ? JsonSerializer.Serialize(new { beleg, art })
            : JsonSerializer.Serialize(new { beleg, art, firma });
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var wert) && wert.ValueKind == JsonValueKind.String ? wert.GetString() ?? string.Empty : string.Empty;
}
