using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>Lists stored Belege by their state; never the content of a file.</summary>
internal sealed class BelegeSuchenWerkzeug(IBelegService belege) : IAssistentWerkzeug
{
    private const int Standard = 25;
    private const int Hoechstens = 50;

    public string Name => "belege_suchen";

    public string Beschreibung =>
        "Listet abgelegte Belege des Mandanten: offen (warten auf die Belegprüfung), zugeordnet (zu einer Buchung), verworfen oder alle. " +
        "Liefert Dateiname, Eingang, Zustand und die Buchung; nie den Inhalt der Datei.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "zustand": { "type": "string", "enum": ["Offen", "Zugeordnet", "Verworfen", "Alle"], "description": "Vorgabe: Offen" },
            "buchungId": { "type": "string", "description": "nur die Belege dieser Buchung" },
            "max": { "type": "integer", "description": "höchstens so viele (bis 50)" }
          }
        }
        """;

    public string Schritt => "sieht Belege an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        var zustand = Argumente.Wahl<BelegFilter>(argumente, "zustand") ?? BelegFilter.Offen;
        var max = Math.Clamp(Argumente.Ganzzahl(argumente, "max") ?? Standard, 1, Hoechstens);
        var liste = await belege.ListAsync(zustand, Argumente.Kennung(argumente, "buchungId"), max + 1, cancellationToken);
        return new WerkzeugErgebnis(new
        {
            zustand = zustand.ToString(),
            gezeigt = Math.Min(max, liste.Count),
            weitere = liste.Count > max,
            belege = liste.Take(max).Select(beleg => Kurz(beleg, kontext)).ToList(),
        });
    }

    internal static object Kurz(BelegInfo beleg, AssistentLaufKontext kontext) => new
    {
        verweis = kontext.Verweis(VerweisArt.Beleg, beleg.Id.ToString(), beleg.FileName ?? $"Beleg vom {beleg.EingegangenAm:dd.MM.yyyy}"),
        id = beleg.Id,
        dateiname = beleg.FileName,
        eingegangenAm = beleg.EingegangenAm,
        zustand = beleg.Zustand.ToString(),
        herkunft = beleg.Herkunft.ToString(),
        buchungId = beleg.BuchungId,
        verworfenAm = beleg.VerworfenAm,
    };
}

/// <summary>One Beleg with the kept result of its recognition (what was read, hints, what is missing for a Vorschlag).</summary>
internal sealed class BelegLesenWerkzeug(IBelegService belege, IBelegerkennungService erkennung) : IAssistentWerkzeug
{
    public string Name => "beleg_lesen";

    public string Beschreibung =>
        "Liest einen Beleg: Angaben zur Datei, Zustand, Buchung und – falls er erkannt wurde – das Ergebnis der Belegerkennung " +
        "(gelesene Felder mit Sicherheit, vorbereitete Buchung, Hinweise). Der Inhalt der Datei selbst wird nicht gelesen.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": { "id": { "type": "string", "description": "Kennung des Belegs aus einem anderen Ergebnis" } },
          "required": ["id"]
        }
        """;

    public string Schritt => "liest einen Beleg";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Kennung(argumente, "id") is not { } id || await belege.GetAsync(id, cancellationToken) is not { } beleg)
        {
            return WerkzeugErgebnis.Fehler("Diesen Beleg gibt es in diesem Mandanten nicht. Kennungen bitte nur aus Ergebnissen übernehmen.");
        }

        var erkannt = await erkennung.GetAsync(id, cancellationToken);
        return new WerkzeugErgebnis(new
        {
            beleg = BelegeSuchenWerkzeug.Kurz(beleg, kontext),
            buchung = beleg.BuchungId is { } buchungId ? new { verweis = kontext.Verweis(VerweisArt.Buchung, buchungId.ToString(), "Buchung zum Beleg"), id = buchungId } : null,
            erkennung = erkannt is null ? null : new
            {
                erkanntAm = erkannt.ErkanntAm,
                vorschlagOffen = erkannt.VorschlagOffen,
                vorbereiteteBuchung = erkannt.Buchung,
                felder = erkannt.Felder.Select(feld => new { feld.Label, feld.Text, sicherheit = feld.Sicherheit.ToString() }).ToList(),
                nichtGefunden = erkannt.NichtGefunden.Select(feld => feld.Label).ToList(),
                erkannt.Hinweise,
                erkannt.FehltFuerVorschlag,
            },
        });
    }
}
