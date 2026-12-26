using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>
/// The open hints of the Prüfung of a year or a Voranmeldungszeitraum, errors first, as the page „Prüfung“ shows them. Looks
/// on only: it records no run (<see cref="IPruefungService.AnsehenAsync"/>) and starts no review by the language model.
/// </summary>
internal sealed class PruefhinweiseWerkzeug(IPruefungService pruefung) : IAssistentWerkzeug
{
    private const int Hoechstens = 40;
    private const int HoechstensVerweise = 6;

    /// <summary>Stops the list well before the run would cut the whole result in the middle (AssistentOptions.MaxErgebnisZeichen).</summary>
    private const int HoechstensZeichen = 14_500;

    public string Name => "pruefhinweise_lesen";

    public string Beschreibung =>
        "Liest, was die Prüfung der Anwendung in den Büchern auffällig findet: offene Hinweise eines Jahres oder UVA-Zeitraums nach Schwere (Fehler, bitte ansehen, Hinweis) mit Regel, " +
        "Erklärung und den betroffenen Vorgängen – etwa mögliche Doppelte, ungewöhnliche Beträge, fehlende regelmäßige Buchungen, Steuerschlüssel, die nicht passen – und wie viele schon entschieden sind. " +
        "Für Fragen nach Auffälligkeiten, Fehlern und Plausibilität zuerst verwenden.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" },
            "zeitraum": { "type": "string", "description": "nur diesen UVA-Zeitraum, wie 2026-Q3 oder 2026-07; ohne: das ganze Jahr" }
          }
        }
        """;

    public string Schritt => "sieht die Prüfhinweise an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kontext);
        var zeitraum = Argumente.Text(argumente, "zeitraum", 20);

        // A period names its year itself; a year beside it that does not fit is a slip of the model.
        var jahr = Voranmeldungszeitraum.TryParse(zeitraum, out var gewaehlt) ? gewaehlt.Jahr : Argumente.Jahr(argumente, kontext.Heute);
        if (jahr is null)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        if ((await pruefung.AnsehenAsync(jahr, zeitraum, cancellationToken)).Value is not { } view)
        {
            return WerkzeugErgebnis.Fehler($"Diesen Zeitraum gibt es {jahr} für den Mandanten nicht. Ohne zeitraum aufrufen, um das ganze Jahr zu prüfen.");
        }

        var kennung = view.Zeitraum ?? view.Jahr.ToString(CultureInfo.InvariantCulture);
        var verweis = kontext.Verweis(VerweisArt.Pruefung, kennung, $"Prüfung {view.Bezeichnung}", view.Jahr);
        var hinweise = new List<object>();
        var zeichen = 0;
        foreach (var hinweis in view.Offen.Take(Hoechstens))
        {
            var eintrag = Eintrag(hinweis, view.Jahr, kontext);
            zeichen += JsonSerializer.Serialize(eintrag, AssistentLauf.Json).Length;
            if (zeichen > HoechstensZeichen)
            {
                break;
            }

            hinweise.Add(eintrag);
        }

        return new WerkzeugErgebnis(new
        {
            verweis,
            jahr = view.Jahr,
            zeitraum = view.Zeitraum,
            anzahl = new
            {
                offen = view.Offen.Count,
                fehler = view.Zahlen.Fehler,
                bitteAnsehen = view.Zahlen.BitteAnsehen,
                hinweise = view.Zahlen.Hinweise,
                vermutungenDesSprachmodells = view.Zahlen.Vermutungen,
                entschieden = view.Zahlen.Entschieden,
            },
            ohneRegelwerk = view.Regelwerk ? (bool?)null : true,
            hinweise,
            weitereNichtGezeigt = view.Offen.Count > hinweise.Count ? view.Offen.Count - hinweise.Count : (int?)null,
        });
    }

    private static object Eintrag(PruefhinweisView hinweis, int jahr, AssistentLaufKontext kontext) => new
    {
        schwere = hinweis.Schwere.ToString(),
        regel = hinweis.Regel,
        hinweis.Titel,
        hinweis.Text,
        vermutungDesSprachmodells = hinweis.Quelle == PruefQuelle.Assistent ? true : (bool?)null,
        geaendertSeitEntscheidung = hinweis.Zustand == PruefhinweisZustand.GeaendertSeitEntscheidung ? true : (bool?)null,
        vorgaenge = hinweis.Verweise.Take(HoechstensVerweise).Select(entry => new { verweis = Verweis(entry, jahr, kontext), name = entry.Bezeichnung }).ToList(),
    };

    /// <summary>
    /// The mark of a record the answer can link; null for one without a page of its own among the citations (a Vorlage, a
    /// technische Anlage, the counters of the limits) – its name stands beside, and the Prüfung itself can be cited.
    /// </summary>
    private static string? Verweis(PruefVerweisView verweis, int jahr, AssistentLaufKontext kontext)
    {
        var oeffnenIn = verweis.Jahr ?? jahr;
        var jahrText = oeffnenIn.ToString(CultureInfo.InvariantCulture);
        return verweis.Art switch
        {
            PruefVerweisArt.Buchung => kontext.Verweis(VerweisArt.Buchung, verweis.Kennung, verweis.Bezeichnung, oeffnenIn),
            PruefVerweisArt.Beleg => kontext.Verweis(VerweisArt.Beleg, verweis.Kennung, verweis.Bezeichnung, oeffnenIn),
            PruefVerweisArt.Geschaeftspartner => kontext.Verweis(VerweisArt.Geschaeftspartner, verweis.Kennung, verweis.Bezeichnung),
            PruefVerweisArt.Kategorie when Guid.TryParse(verweis.Kennung, out _) => kontext.Verweis(VerweisArt.Kategorie, verweis.Kennung, verweis.Bezeichnung),
            PruefVerweisArt.UvaZeitraum => kontext.Verweis(VerweisArt.Uva, verweis.Kennung, $"UVA {verweis.Bezeichnung}", oeffnenIn),
            PruefVerweisArt.Wirtschaftsgut => kontext.Verweis(VerweisArt.Wirtschaftsgut, verweis.Kennung, verweis.Bezeichnung, oeffnenIn),
            // The Prüfung names the Standort; the page of the Eigenverbrauch opens by the year.
            PruefVerweisArt.Eigenverbrauch => kontext.Verweis(VerweisArt.Eigenverbrauch, jahrText, verweis.Bezeichnung, oeffnenIn),
            PruefVerweisArt.EinnahmenAusgaben => kontext.Verweis(VerweisArt.EinnahmenAusgaben, jahrText, verweis.Bezeichnung, oeffnenIn),
            _ => null,
        };
    }
}
