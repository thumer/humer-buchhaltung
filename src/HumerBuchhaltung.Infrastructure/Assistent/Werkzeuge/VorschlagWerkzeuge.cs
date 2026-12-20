using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>
/// Drafts a card „Buchung anlegen“. Nothing is stored or booked: the card stands below the answer, and only a person who
/// takes it over lays a Vorschlag into the Eingang, where it is confirmed like any other. Partner, Kategorien, Beleg and
/// Steuerschlüssel must exist in the open Mandant; the amounts come from the Fachkern (from the gross amount and the key
/// by the rule set of the year), with the Umsatzsteuer printed on the Beleg where the model names it.
/// </summary>
internal sealed class BuchungVorschlagenWerkzeug(IStammdatenService stammdaten, IBelegService belege) : IAssistentWerkzeug
{
    private const int MaxPositionen = 10;

    public string Name => "buchung_vorschlagen";

    public string Beschreibung =>
        "Bereitet eine neue Buchung als Karte vor, die ein Mensch prüft und mit „In den Eingang legen“ übernimmt. Bucht nichts. " +
        "Kennungen von Partner, Kategorien und Beleg nur aus Ergebnissen von partner_und_kategorien bzw. belege_suchen. " +
        "Je Position den Bruttobetrag wie auf dem Beleg und den Steuerschlüssel (etwa VSt20, USt20, RC); Netto und Umsatzsteuer rechnet der Fachkern.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "art": { "type": "string", "enum": ["Einnahme", "Ausgabe"] },
            "geschaeftspartnerId": { "type": "string" },
            "belegnummer": { "type": "string" },
            "belegdatum": { "type": "string", "description": "JJJJ-MM-TT" },
            "leistungsdatum": { "type": "string", "description": "JJJJ-MM-TT" },
            "zahlungsdatum": { "type": "string", "description": "JJJJ-MM-TT, leer solange unbezahlt" },
            "zahlungsweg": { "type": "string", "enum": ["Bank", "Bar", "PrivatAusgelegt"] },
            "begruendung": { "type": "string" },
            "belegId": { "type": "string", "description": "ein offener Beleg, der mit in den Eingang geht" },
            "positionen": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "bezeichnung": { "type": "string" },
                  "kategorieId": { "type": "string" },
                  "steuerschluessel": { "type": "string" },
                  "brutto": { "type": "number" },
                  "umsatzsteuerLautBeleg": { "type": "number" }
                },
                "required": ["kategorieId", "steuerschluessel", "brutto"]
              }
            }
          },
          "required": ["art", "geschaeftspartnerId", "belegnummer", "belegdatum", "positionen"]
        }
        """;

    public string Schritt => "bereitet eine Buchung vor";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        var fehlt = new List<string>();
        var art = Argumente.Wahl<BuchungArt>(argumente, "art");
        var partnerId = Argumente.Kennung(argumente, "geschaeftspartnerId");
        var belegnummer = Argumente.Text(argumente, "belegnummer", 100);
        var belegdatum = Argumente.Datum(argumente, "belegdatum");
        var zahlungsweg = Argumente.Wahl<Zahlungsweg>(argumente, "zahlungsweg") ?? Zahlungsweg.Bank;
        if (art is null)
        {
            fehlt.Add("art (Einnahme oder Ausgabe)");
        }

        if (belegnummer is null)
        {
            fehlt.Add("belegnummer");
        }

        if (belegdatum is null)
        {
            fehlt.Add("belegdatum (JJJJ-MM-TT)");
        }

        if (zahlungsweg == Zahlungsweg.Entnahme)
        {
            fehlt.Add("zahlungsweg (Bank, Bar oder PrivatAusgelegt)");
        }

        var partner = (await stammdaten.ListAsync<Geschaeftspartner, GeschaeftspartnerData>(cancellationToken)).FirstOrDefault(entry => entry.Id == partnerId);
        if (partner is null)
        {
            fehlt.Add("geschaeftspartnerId (eine Kennung aus partner_und_kategorien)");
        }

        var kategorien = (await stammdaten.ListAsync<Kategorie, KategorieData>(cancellationToken)).ToDictionary(entry => entry.Id);
        var eingaben = Argumente.Liste(argumente, "positionen", MaxPositionen + 1).ToList();
        if (eingaben.Count is 0 or > MaxPositionen)
        {
            fehlt.Add($"positionen (eine bis {MaxPositionen})");
        }

        var positionen = new List<(string? Bezeichnung, Stored<KategorieData> Kategorie, string Schluessel, decimal Brutto, decimal? Ust)>();
        foreach (var (eingabe, index) in eingaben.Take(MaxPositionen).Select((eingabe, index) => (eingabe, index + 1)))
        {
            var kategorie = Argumente.Kennung(eingabe, "kategorieId") is { } id ? kategorien.GetValueOrDefault(id) : null;
            var schluessel = Argumente.Text(eingabe, "steuerschluessel", 20);
            var brutto = Argumente.Betrag(eingabe, "brutto");
            if (kategorie is null || (art is not null && kategorie.Data.Kind != (art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe)) || !kategorie.Data.IsActive)
            {
                fehlt.Add($"Position {index}: kategorieId (eine aktive {art}-Kategorie aus partner_und_kategorien)");
                continue;
            }

            if (schluessel is null || brutto is null || brutto == 0m)
            {
                fehlt.Add($"Position {index}: steuerschluessel und brutto");
                continue;
            }

            positionen.Add((Argumente.Text(eingabe, "bezeichnung", 200), kategorie, schluessel, brutto.Value, Argumente.Betrag(eingabe, "umsatzsteuerLautBeleg")));
        }

        var belegId = Argumente.Kennung(argumente, "belegId");
        string? belegName = null;
        if (belegId is { } gewaehlt)
        {
            if (await belege.GetAsync(gewaehlt, cancellationToken) is { Zustand: BelegZustand.Offen } beleg)
            {
                belegName = beleg.FileName ?? $"Beleg vom {beleg.EingegangenAm:dd.MM.yyyy}";
            }
            else
            {
                fehlt.Add("belegId (nur ein offener Beleg aus belege_suchen)");
            }
        }

        if (fehlt.Count > 0)
        {
            return WerkzeugErgebnis.Fehler($"Keine Karte. Fehlt oder passt nicht: {string.Join("; ", fehlt)}.");
        }

        // The Fachkern calculates Netto and Umsatzsteuer, by the rule set of the year of the Beleg.
        var betraege = Betragsvorschlag.Berechne(
            belegdatum!.Value.Year,
            [.. positionen.Select(position => new BetragsEingabe(position.Schluessel, Betragsart.Brutto, position.Brutto, position.Ust, null))]);
        if (betraege is null)
        {
            return WerkzeugErgebnis.Fehler($"Für {belegdatum.Value.Year} gibt es kein Regelwerk; eine Buchung lässt sich nicht vorbereiten.");
        }

        var unbekannt = positionen.Where((_, index) => betraege.Positionen[index] is null).Select(position => position.Schluessel).ToList();
        if (unbekannt.Count > 0)
        {
            return WerkzeugErgebnis.Fehler($"Keine Karte: Den Steuerschlüssel {string.Join(", ", unbekannt)} gibt es im Regelwerk {belegdatum.Value.Year} nicht.");
        }

        var inhalt = new KartenInhalt(
            art!.Value,
            partner!.Id,
            partner.Data.Name ?? "Geschäftspartner",
            belegnummer!,
            belegdatum.Value,
            Argumente.Datum(argumente, "leistungsdatum"),
            Argumente.Datum(argumente, "zahlungsdatum"),
            zahlungsweg,
            Argumente.Text(argumente, "begruendung", 500),
            [
                .. positionen.Select((position, index) => new KartenPosition(
                    index + 1,
                    position.Bezeichnung,
                    position.Kategorie.Id,
                    position.Kategorie.Data.Name ?? "Kategorie",
                    null,
                    null,
                    position.Schluessel,
                    betraege.Positionen[index]!.Netto,
                    betraege.Positionen[index]!.Umsatzsteuer,
                    betraege.Positionen[index]!.Brutto)),
            ],
            belegId,
            belegName);
        var titel = $"Buchung anlegen: {inhalt.PartnerName}, {inhalt.Belegnummer}, {betraege.Summe.Brutto.ToString("N2", CultureInfo.GetCultureInfo("de-DE"))} €";
        if (kontext.KarteVorschlagen(new KartenEntwurf(AssistentKartenArt.BuchungAnlegen, titel, inhalt, null, null)) is not { } karte)
        {
            return WerkzeugErgebnis.Fehler($"Eine Antwort trägt höchstens {AssistentLaufKontext.MaxKarten} Karten.");
        }

        return new WerkzeugErgebnis(new
        {
            karte,
            hinweis = "Die Karte steht unter deiner Antwort. Gebucht ist nichts: Ein Mensch prüft sie und legt sie mit „In den Eingang legen“ in den Eingang.",
            summe = betraege.Summe,
            positionen = inhalt.Positionen.Select(position => new { position.KategorieName, position.Steuerschluessel, position.Netto, position.Umsatzsteuer, position.Brutto }).ToList(),
        });
    }
}

/// <summary>
/// Drafts a card „Kategorie ändern“ for a confirmed Buchung that is neither reported nor from a yearly transfer or an
/// invoice. Taken over by a person, the Buchung is changed through the books with the version read here.
/// </summary>
internal sealed class KategorieAendernWerkzeug(IBuchungService buchungen, IStammdatenService stammdaten) : IAssistentWerkzeug
{
    public string Name => "kategorie_aendern_vorschlagen";

    public string Beschreibung =>
        "Bereitet als Karte vor, die Kategorie einer bestätigten Buchung zu ändern (alt → neu). Ändert nichts: Ein Mensch übernimmt die Karte. " +
        "Ohne positionNr gilt die neue Kategorie für alle Positionen. Auch eine gemeldete Buchung lässt sich ändern, solange ihr Jahr nicht abgeschlossen ist; " +
        "die UVA zeigt dann den Unterschied zur Meldung. Buchungen eines abgeschlossenen Jahres werden nicht geändert.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "buchungId": { "type": "string" },
            "kategorieId": { "type": "string", "description": "die neue Kategorie aus partner_und_kategorien" },
            "positionNr": { "type": "integer" }
          },
          "required": ["buchungId", "kategorieId"]
        }
        """;

    public string Schritt => "bereitet eine Änderung der Kategorie vor";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Kennung(argumente, "buchungId") is not { } buchungId || await buchungen.GetAsync(buchungId, cancellationToken) is not { } buchung)
        {
            return WerkzeugErgebnis.Fehler("Diese Buchung gibt es in diesem Mandanten nicht. Kennungen bitte nur aus Ergebnissen übernehmen.");
        }

        if (buchung.Status == BuchungStatus.Vorschlag)
        {
            return WerkzeugErgebnis.Fehler("Das ist ein Vorschlag im Eingang; er wird dort geändert und bestätigt.");
        }

        if (buchung.StornoVonId is not null || buchung.StorniertDurch is not null || buchung.Jahresuebernahme is not null || buchung.Rechnung is not null)
        {
            return WerkzeugErgebnis.Fehler("Diese Buchung ändert sich nur dort, wo sie entstanden ist (Storno, Jahresübernahme oder Rechnung).");
        }

        // A reported Buchung changes like any while its year is open; only the closed year keeps it.
        if (buchung.Gesperrt)
        {
            return WerkzeugErgebnis.Fehler(buchung.Sperrgrund ?? "Die Buchung lässt sich nicht mehr ändern.");
        }

        var neu = Argumente.Kennung(argumente, "kategorieId") is { } kategorieId
            ? (await stammdaten.ListAsync<Kategorie, KategorieData>(cancellationToken)).FirstOrDefault(entry => entry.Id == kategorieId)
            : null;
        var passendeArt = buchung.Art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        if (neu is null || neu.Data.Kind != passendeArt || !neu.Data.IsActive)
        {
            return WerkzeugErgebnis.Fehler($"Bitte eine aktive {buchung.Art}-Kategorie aus partner_und_kategorien wählen.");
        }

        var nr = Argumente.Ganzzahl(argumente, "positionNr");
        var betroffen = buchung.Positionen.Where(position => (nr is null || position.Nr == nr) && position.KategorieId != neu.Id).ToList();
        if (betroffen.Count == 0)
        {
            return WerkzeugErgebnis.Fehler(nr is not null && buchung.Positionen.All(position => position.Nr != nr)
                ? "Diese Position gibt es in der Buchung nicht."
                : "Die Buchung hat diese Kategorie schon.");
        }

        var inhalt = new KartenInhalt(
            buchung.Art,
            buchung.GeschaeftspartnerId,
            buchung.PartnerName,
            buchung.Belegnummer,
            buchung.Belegdatum,
            buchung.Leistungsdatum,
            buchung.Zahlungsdatum,
            buchung.Zahlungsweg,
            buchung.Begruendung,
            [
                .. betroffen.Select(position => new KartenPosition(
                    position.Nr,
                    position.Bezeichnung,
                    neu.Id,
                    neu.Data.Name ?? "Kategorie",
                    position.KategorieId,
                    position.KategorieName,
                    position.Steuerschluessel,
                    position.Netto,
                    position.Umsatzsteuer,
                    position.Brutto)),
            ]);
        var titel = $"Kategorie ändern: {buchung.Belegnummer}, {string.Join(", ", betroffen.Select(position => position.KategorieName).Distinct())} → {neu.Data.Name}";
        if (kontext.KarteVorschlagen(new KartenEntwurf(AssistentKartenArt.KategorieAendern, titel, inhalt, buchung.Id, buchung.Version)) is not { } karte)
        {
            return WerkzeugErgebnis.Fehler($"Eine Antwort trägt höchstens {AssistentLaufKontext.MaxKarten} Karten.");
        }

        return new WerkzeugErgebnis(new
        {
            karte,
            verweis = kontext.Verweis(VerweisArt.Buchung, buchung.Id.ToString(), $"{buchung.Belegnummer}, {buchung.PartnerName}", buchung.Stichtag.Year),
            hinweis = "Die Karte steht unter deiner Antwort. Geändert ist nichts: Ein Mensch übernimmt sie oder nicht.",
        });
    }
}
