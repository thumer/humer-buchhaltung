using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: what the stand-in for the language model answers to the pre-check of an attachment, deterministic and from
/// the text of the attachment alone (not the subject, which a mail with an invoice and its terms shares for both): terms and
/// conditions are no Beleg, an invoice is one, everything else is unsure – and so taken over.
/// </summary>
internal sealed class PostfachVorpruefungDemoAntwort : IDemoStrukturierteAntwort
{
    public string SchemaName => PostfachVorpruefungRegeln.SchemaName;

    public string Antworten(StrukturierteAnfrage anfrage)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        using var eingabe = JsonDocument.Parse(anfrage.Eingabe);
        var text = eingabe.RootElement.TryGetProperty("text", out var wert) && wert.ValueKind == JsonValueKind.String ? wert.GetString() ?? string.Empty : string.Empty;
        var (beleg, art) =
            text.Contains("Allgemeine Geschäftsbedingungen", StringComparison.OrdinalIgnoreCase) ? ("nein", "Agb")
            : text.Contains("Rechnung", StringComparison.OrdinalIgnoreCase) ? ("ja", "Rechnung")
            : ("unsicher", "Sonstiges");
        return JsonSerializer.Serialize(new { beleg, art });
    }
}
