using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>Searches the Buchungen of a year by period, partner, Kategorie, text, amount, state and missing Beleg.</summary>
internal sealed class BuchungenSuchenWerkzeug(IBuchungService buchungen) : IAssistentWerkzeug
{
    private const int Standard = 25;
    private const int Hoechstens = 50;

    public string Name => "buchungen_suchen";

    public string Beschreibung =>
        "Sucht bestätigte Buchungen eines Jahres (nach Stichtag) des geöffneten Mandanten. Liefert die Anzahl, die Bruttosummen der Treffer " +
        "getrennt nach Einnahmen und Ausgaben und die ersten Treffer mit Kennung und Verweis. Für Steuerbeträge (Umsatzsteuer, Vorsteuer, Zahllast) " +
        "uva_lesen verwenden, für den Gewinn einnahmen_ausgaben. Vorschläge im Eingang stehen hier nicht (dafür eingang_lesen).";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "jahr": { "type": "integer", "description": "Jahr, Vorgabe: dieses Jahr" },
            "zeitraum": { "type": "string", "description": "Meldezeitraum wie 2026-Q3 oder 2026-07" },
            "von": { "type": "string", "description": "Stichtag ab, JJJJ-MM-TT" },
            "bis": { "type": "string", "description": "Stichtag bis, JJJJ-MM-TT" },
            "art": { "type": "string", "enum": ["Einnahme", "Ausgabe"] },
            "partner": { "type": "string", "description": "Teil des Namens des Geschäftspartners" },
            "kategorie": { "type": "string", "description": "Teil des Namens einer Kategorie" },
            "text": { "type": "string", "description": "Teil von Belegnummer, Begründung oder Positionstext" },
            "betragVon": { "type": "number", "description": "Bruttobetrag ab (Betrag ohne Vorzeichen)" },
            "betragBis": { "type": "number", "description": "Bruttobetrag bis" },
            "status": { "type": "string", "enum": ["Geprueft", "Gemeldet", "Festgeschrieben"] },
            "ohneBeleg": { "type": "boolean", "description": "nur Buchungen ohne Beleg" },
            "max": { "type": "integer", "description": "höchstens so viele Treffer zeigen (bis 50)" }
          }
        }
        """;

    public string Schritt => "sieht Buchungen an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        var liste = await buchungen.ListAsync(jahr, cancellationToken);
        if (liste is null)
        {
            return WerkzeugErgebnis.Fehler("Für dieses Jahr gibt es keine Buchungen.");
        }

        var zeitraum = Argumente.Text(argumente, "zeitraum", 20);
        var von = Argumente.Datum(argumente, "von");
        var bis = Argumente.Datum(argumente, "bis");
        var art = Argumente.Wahl<BuchungArt>(argumente, "art");
        var partner = Argumente.Text(argumente, "partner");
        var kategorie = Argumente.Text(argumente, "kategorie");
        var text = Argumente.Text(argumente, "text");
        var betragVon = Argumente.Betrag(argumente, "betragVon");
        var betragBis = Argumente.Betrag(argumente, "betragBis");
        var status = Argumente.Wahl<BuchungStatus>(argumente, "status");
        var ohneBeleg = Argumente.JaNein(argumente, "ohneBeleg") == true;
        var max = Math.Clamp(Argumente.Ganzzahl(argumente, "max") ?? Standard, 1, Hoechstens);

        var treffer = liste.Buchungen
            .Where(buchung => zeitraum is null || string.Equals(buchung.Zeitraum, zeitraum, StringComparison.OrdinalIgnoreCase))
            .Where(buchung => von is null || buchung.Stichtag >= von)
            .Where(buchung => bis is null || buchung.Stichtag <= bis)
            .Where(buchung => art is null || buchung.Art == art)
            .Where(buchung => Argumente.Enthaelt(buchung.PartnerName, partner))
            .Where(buchung => kategorie is null || buchung.Positionen.Any(position => Argumente.Enthaelt(position.KategorieName, kategorie)))
            .Where(buchung => text is null
                || Argumente.Enthaelt(buchung.Belegnummer, text)
                || Argumente.Enthaelt(buchung.Begruendung, text)
                || buchung.Positionen.Any(position => Argumente.Enthaelt(position.Bezeichnung, text)))
            .Where(buchung => betragVon is null || Math.Abs(Brutto(buchung)) >= betragVon)
            .Where(buchung => betragBis is null || Math.Abs(Brutto(buchung)) <= betragBis)
            .Where(buchung => status is null || buchung.Status == status)
            .Where(buchung => !ohneBeleg || buchung.BelegIds.Count == 0)
            .ToList();

        // Einnahmen and Ausgaben apart and gross only: a sum of Umsatzsteuer across keys would read like a figure of the UVA, and is none.
        object Seite(BuchungArt seite) => new
        {
            anzahl = treffer.Count(buchung => buchung.Art == seite),
            brutto = treffer.Where(buchung => buchung.Art == seite).Sum(Brutto),
        };

        return new WerkzeugErgebnis(new
        {
            jahr,
            anzahl = treffer.Count,
            summen = new { einnahmen = Seite(BuchungArt.Einnahme), ausgaben = Seite(BuchungArt.Ausgabe) },
            hinweisSummen = "Bruttosummen der Treffer, nach Einnahmen und Ausgaben getrennt. Keine Steuerbeträge: Umsatzsteuer, Vorsteuer und Zahllast nur aus uva_lesen, Gewinn nur aus einnahmen_ausgaben.",
            gezeigt = Math.Min(max, treffer.Count),
            hinweis = treffer.Count > max ? $"Nur die ersten {max} von {treffer.Count} Treffern; für den Rest enger suchen." : null,
            buchungen = treffer.Take(max).Select(buchung => Kurz(buchung, kontext)).ToList(),
        });
    }

    internal static decimal Brutto(BuchungView buchung) => buchung.Positionen.Sum(position => position.Brutto);

    internal static object Kurz(BuchungView buchung, AssistentLaufKontext kontext) => new
    {
        verweis = kontext.Verweis(buchung.Status == BuchungStatus.Vorschlag ? VerweisArt.Vorschlag : VerweisArt.Buchung, buchung.Id.ToString(), $"{buchung.Belegnummer}, {buchung.PartnerName}", buchung.Stichtag.Year),
        id = buchung.Id,
        art = buchung.Art.ToString(),
        status = buchung.Status.ToString(),
        belegnummer = buchung.Belegnummer,
        belegdatum = buchung.Belegdatum,
        zahlungsdatum = buchung.Zahlungsdatum,
        stichtag = buchung.Stichtag,
        zeitraum = buchung.Zeitraum,
        partner = buchung.PartnerName,
        brutto = Brutto(buchung),
        kategorien = buchung.Positionen.Select(position => position.KategorieName).Distinct().ToList(),
        belege = buchung.BelegIds.Count,
        storno = buchung.StornoVonId is not null,
        storniert = buchung.StorniertDurch is not null,
        gesperrt = buchung.Gesperrt,
    };
}

/// <summary>One Buchung (or Vorschlag) with its Positionen, Belege and where it stands.</summary>
internal sealed class BuchungLesenWerkzeug(IBuchungService buchungen) : IAssistentWerkzeug
{
    public string Name => "buchung_lesen";

    public string Beschreibung => "Liest eine Buchung oder einen Vorschlag im Detail: Positionen mit Kategorie, Steuerschlüssel und Beträgen, Belege, Storno, " +
        "in welchem UVA-Zeitraum sie zählt, ob er gemeldet ist und ob die Buchung von der Meldung abweicht, und ob sie gesperrt ist (abgeschlossenes Jahr) mit dem Grund.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": { "id": { "type": "string", "description": "Kennung der Buchung aus einem anderen Ergebnis" } },
          "required": ["id"]
        }
        """;

    public string Schritt => "liest eine Buchung";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Kennung(argumente, "id") is not { } id || await buchungen.GetAsync(id, cancellationToken) is not { } buchung)
        {
            return WerkzeugErgebnis.Fehler("Diese Buchung gibt es in diesem Mandanten nicht. Kennungen bitte nur aus Ergebnissen übernehmen.");
        }

        return new WerkzeugErgebnis(new
        {
            buchung = BuchungenSuchenWerkzeug.Kurz(buchung, kontext),
            leistungsdatum = buchung.Leistungsdatum,
            zahlungsweg = buchung.Zahlungsweg.ToString(),
            herkunft = buchung.Herkunft.ToString(),
            begruendung = buchung.Begruendung,
            gemeldetIn = buchung.GemeldetIn,
            sperrgrund = buchung.Sperrgrund,
            uva = buchung.Uva is { } uva ? new { zeitraum = uva.Bezeichnung, uva.Jahr, uva.Gemeldet, uva.GemeldetAm, enthaltenIn = uva.EnthaltenInBezeichnung, weichtVonMeldungAb = uva.WeichtAb, uva.OhneKennzahl } : null,
            version = buchung.Version,
            positionen = buchung.Positionen.Select(position => new
            {
                nr = position.Nr,
                bezeichnung = position.Bezeichnung,
                kategorieId = position.KategorieId,
                kategorie = position.KategorieName,
                steuerschluessel = position.Steuerschluessel,
                netto = position.Netto,
                umsatzsteuer = position.Umsatzsteuer,
                brutto = position.Brutto,
                privatanteilProzent = position.PrivatanteilProzent,
            }).ToList(),
            belege = buchung.BelegIds.Select(beleg => new { verweis = kontext.Verweis(VerweisArt.Beleg, beleg.ToString(), $"Beleg zu {buchung.Belegnummer}"), id = beleg }).ToList(),
            original = buchung.Original is { } original ? new { verweis = kontext.Verweis(VerweisArt.Buchung, original.Id.ToString(), original.Belegnummer, original.Datum.Year), original.Belegnummer } : null,
            storniertDurch = buchung.StorniertDurch is { } storno ? new { verweis = kontext.Verweis(VerweisArt.Buchung, storno.Id.ToString(), storno.Belegnummer, storno.Datum.Year), storno.Belegnummer } : null,
            ausJahresuebernahme = buchung.Jahresuebernahme is not null,
            ausRechnung = buchung.Rechnung is not null,
        });
    }
}

/// <summary>The Vorschläge waiting in the Eingang.</summary>
internal sealed class EingangLesenWerkzeug(IVorschlagService vorschlaege) : IAssistentWerkzeug
{
    private const int Hoechstens = 30;

    public string Name => "eingang_lesen";

    public string Beschreibung => "Listet die Vorschläge, die im Eingang auf eine Bestätigung warten (aus Übernahme, Belegerkennung oder Assistent), mit Herkunft und Regelverstößen.";

    public string ParameterSchema => """{ "type": "object", "properties": {} }""";

    public string Schritt => "sieht in den Eingang";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        var offen = await vorschlaege.ListAsync(cancellationToken);
        return new WerkzeugErgebnis(new
        {
            anzahl = offen.Count,
            gezeigt = Math.Min(Hoechstens, offen.Count),
            vorschlaege = offen.Take(Hoechstens).Select(vorschlag => new
            {
                vorschlag = BuchungenSuchenWerkzeug.Kurz(vorschlag.Buchung, kontext),
                herkunft = vorschlag.Buchung.Herkunft.ToString(),
                eingegangenAm = vorschlag.EingegangenAm,
                zeitraum = vorschlag.Zeitraum,
                regelverstoesse = vorschlag.Regelverstoesse.Count,
                dubletten = vorschlag.Dubletten.Count,
            }).ToList(),
        });
    }
}
