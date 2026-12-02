using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>
/// Demo mode only: what the stand-in for the language model answers to a review, deterministic and from the input alone. It
/// suspects what a person reviewing the books would ask about – a tool that is often used privately as well, the sale of an old
/// device that may still be listed as a Wirtschaftsgut –, at most two. None of them is a finding of the fixed rules.
/// </summary>
internal sealed class PruefDurchsichtDemoAntwort : IDemoStrukturierteAntwort
{
    private static readonly string[] OftPrivat = ["bohrschrauber", "werkzeug", "fernseher", "kaffeemaschine", "fahrrad", "geschenk", "spielkonsole"];

    private static readonly string[] Altgeraet = ["altgerät", "gebraucht", "alt-"];

    public string SchemaName => PruefDurchsichtFormat.SchemaName;

    public string Antworten(StrukturierteAnfrage anfrage)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        using var eingabe = JsonDocument.Parse(anfrage.Eingabe);

        var funde = new List<object>();
        foreach (var buchung in eingabe.RootElement.GetProperty("buchungen").EnumerateArray())
        {
            var marke = buchung.GetProperty("marke").GetString()!;
            if (funde.Count >= 2)
            {
                continue;
            }

            var ausgabe = buchung.GetProperty("art").GetString() == "Ausgabe";
            foreach (var position in buchung.GetProperty("positionen").EnumerateArray())
            {
                var text = position.TryGetProperty("text", out var wert) ? wert.GetString()?.ToLowerInvariant() ?? string.Empty : string.Empty;
                var privatanteil = position.TryGetProperty("privatanteilProzent", out _);
                if (ausgabe && !privatanteil && OftPrivat.Any(text.Contains))
                {
                    funde.Add(new
                    {
                        marken = new[] { marke },
                        art = "vermutlich_privat",
                        gewicht = "hinweis",
                        begruendung = "Ein solches Gerät wird oft auch privat genutzt. Bitte prüfen, ob ein Privatanteil anzusetzen ist.",
                    });
                    break;
                }

                if (!ausgabe && text.Contains("verkauf", StringComparison.Ordinal) && Altgeraet.Any(text.Contains))
                {
                    funde.Add(new
                    {
                        marken = new[] { marke },
                        art = "sonstiges",
                        gewicht = "hinweis",
                        begruendung = "Ein verkauftes Altgerät kann noch im Anlagenverzeichnis stehen. Bitte prüfen, ob es dort als ausgeschieden vermerkt ist.",
                    });
                    break;
                }
            }
        }

        return JsonSerializer.Serialize(new { auffaelligkeiten = funde });
    }
}
