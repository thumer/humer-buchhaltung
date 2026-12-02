using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>The invoices of a year, or the open ones, with amounts, due dates and payment.</summary>
internal sealed class RechnungenWerkzeug(IRechnungService rechnungen) : IAssistentWerkzeug
{
    private const int Hoechstens = 40;

    public string Name => "rechnungen_lesen";

    public string Beschreibung => "Liest die Ausgangsrechnungen des Mandanten: die eines Jahres oder nur die offenen (ausgestellt, nicht bezahlt) mit Summe und Überfälligkeit. Für Mandanten ohne Rechnungen ist die Liste leer.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" },
            "nurOffene": { "type": "boolean", "description": "nur offene Rechnungen, gleich welches Jahr" }
          }
        }
        """;

    public string Schritt => "sieht Rechnungen an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.JaNein(argumente, "nurOffene") == true)
        {
            var offen = await rechnungen.OffeneAsync(cancellationToken);
            return new WerkzeugErgebnis(new
            {
                anzahl = offen.Rechnungen.Count,
                summe = offen.Summe,
                summeUeberfaellig = offen.SummeUeberfaellig,
                anzahlUeberfaellig = offen.AnzahlUeberfaellig,
                rechnungen = offen.Rechnungen.Take(Hoechstens).Select(rechnung => Kurz(rechnung, kontext)).ToList(),
            });
        }

        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr || await rechnungen.ListAsync(jahr, cancellationToken) is not { } liste)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        return new WerkzeugErgebnis(new
        {
            jahr,
            anzahl = liste.Count,
            gezeigt = Math.Min(Hoechstens, liste.Count),
            rechnungen = liste.Take(Hoechstens).Select(rechnung => Kurz(rechnung, kontext)).ToList(),
        });
    }

    private static object Kurz(RechnungView rechnung, AssistentLaufKontext kontext) => new
    {
        verweis = kontext.Verweis(VerweisArt.Rechnung, rechnung.Id.ToString(), rechnung.Nummer is { } nummer ? $"Rechnung {nummer}" : "Rechnungsentwurf", rechnung.Rechnungsdatum?.Year),
        id = rechnung.Id,
        art = rechnung.Art.ToString(),
        status = rechnung.Status.ToString(),
        nummer = rechnung.Nummer,
        rechnungsdatum = rechnung.Rechnungsdatum,
        empfaenger = rechnung.Empfaenger.Name,
        betreff = rechnung.Betreff,
        summeNetto = rechnung.SummeNetto,
        summeUmsatzsteuer = rechnung.SummeUmsatzsteuer,
        summeBrutto = rechnung.SummeBrutto,
        faelligAm = rechnung.FaelligAm,
        ueberfaelligTage = rechnung.UeberfaelligTage,
        bezahltAm = rechnung.BezahltAm,
    };
}

/// <summary>The Vermittlungsfälle of the Mandant with their state and Provision, and the sums per state.</summary>
internal sealed class VermittlungsfaelleWerkzeug(IVermittlungsfallService faelle) : IAssistentWerkzeug
{
    private const int Hoechstens = 40;

    public string Name => "vermittlungsfaelle_lesen";

    public string Beschreibung => "Liest die Vermittlungsfälle mit Stand und Provision und die Summen je Status. Für Mandanten ohne Vermittlungsfälle ist die Liste leer.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": { "status": { "type": "string", "description": "nur Fälle mit diesem Status" } }
        }
        """;

    public string Schritt => "sieht Vermittlungsfälle an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        var liste = await faelle.ListAsync(Argumente.Wahl<VermittlungsfallStatus>(argumente, "status"), null, false, cancellationToken);
        var summen = await faelle.SummenAsync(cancellationToken);
        return new WerkzeugErgebnis(new
        {
            anzahl = liste.Count,
            summen,
            faelle = liste.Take(Hoechstens).Select(fall => new
            {
                verweis = kontext.Verweis(VerweisArt.Vermittlungsfall, fall.Id.ToString(), fall.Bezeichnung),
                id = fall.Id,
                fall.Bezeichnung,
                auftraggeber = fall.AuftraggeberName,
                fall.Auftragsdatum,
                fall.Auftragssumme,
                fall.Provision,
                status = fall.Status.ToString(),
                stand = fall.Stand.ToString(),
                rechnung = fall.Rechnung?.Nummer,
            }).ToList(),
        });
    }
}
