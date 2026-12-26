using System.Text.Json;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Application.Fahrten;
using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Application.Uva;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>The Einnahmen-Ausgaben-Rechnung of a year: lines and sums as the Fachkern calculates them.</summary>
internal sealed class EinnahmenAusgabenWerkzeug(IEinnahmenAusgabenService rechnung) : IAssistentWerkzeug
{
    public string Name => "einnahmen_ausgaben";

    public string Beschreibung => "Liest die Einnahmen-Ausgaben-Rechnung eines Jahres: Zeilen mit Summen, Ergebnis, Abschreibung, Ergebnis je Anlage, was nicht zugeordnet oder nicht bezahlt ist. Alle Beträge vom Fachkern.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "liest die Einnahmen-Ausgaben-Rechnung";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr || await rechnung.GetAsync(jahr, cancellationToken) is not { } view)
        {
            return WerkzeugErgebnis.Fehler("Für dieses Jahr gibt es keine Einnahmen-Ausgaben-Rechnung (kein Regelwerk).");
        }

        return new WerkzeugErgebnis(new
        {
            verweis = kontext.Verweis(VerweisArt.EinnahmenAusgaben, jahr.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Einnahmen-Ausgaben-Rechnung {jahr}", jahr),
            jahr,
            vollstaendig = view.Vollstaendig,
            summeEinnahmen = view.SummeEinnahmen,
            summeAusgaben = view.SummeAusgaben,
            summeAbschreibung = view.SummeAbschreibung,
            ergebnis = view.Ergebnis,
            grundfreibetrag = view.Grundfreibetrag.Betrag,
            ergebnisNachGrundfreibetrag = view.ErgebnisNachGrundfreibetrag,
            vorsteuerabzug = view.Vorsteuerabzug.ToString(),
            zeilen = view.Zeilen.Select(zeile => new { zeile.Code, art = zeile.Art.ToString(), zeile.Bezeichnung, zeile.Summe, posten = zeile.Posten.Count }).ToList(),
            nachAnlage = view.NachAnlage.Select(anlage => new { anlage = anlage.Anlage ?? "ohne Anlage", anlage.Einnahmen, anlage.Ausgaben, anlage.Abschreibung, anlage.Ergebnis }).ToList(),
            nichtZugeordnet = view.NichtZugeordnet.Count,
            nichtBezahlt = view.NichtBezahlt.Count,
            vorschlaegeImEingang = view.Vorschlaege.Count,
            gewinnanteile = view.Verteilung.Anteile.Select(anteil => new { anteil.Name, anteil.Betrag, anteil.NachGrundfreibetrag }).ToList(),
        });
    }
}

/// <summary>The UVA: the periods of a year, or the Kennzahlen of one period with its state and due date.</summary>
internal sealed class UvaWerkzeug(IUvaService uva) : IAssistentWerkzeug
{
    public string Name => "uva_lesen";

    public string Beschreibung =>
        "Liest die Umsatzsteuervoranmeldung. Ohne zeitraum: alle Zeiträume eines Jahres mit Status, Fälligkeit und Ergebnis (Zahllast/Guthaben). " +
        "Mit zeitraum (wie 2026-Q3 oder 2026-07): die Kennzahlen (Bemessungsgrundlage und Steuer, Vorsteuer in Kennzahl 060), Ergebnis, Status, " +
        "Fälligkeit und was vor dem Melden noch offen ist. Alle Beträge vom Fachkern.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": {
            "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" },
            "zeitraum": { "type": "string", "description": "Kennung des Zeitraums wie 2026-Q3 oder 2026-07" }
          }
        }
        """;

    public string Schritt => "liest die UVA";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Text(argumente, "zeitraum", 20) is { } kennung)
        {
            if (await uva.GetAsync(kennung, cancellationToken) is not { } auswertung)
            {
                return WerkzeugErgebnis.Fehler("Diesen Zeitraum gibt es für den Mandanten nicht. Ohne zeitraum aufrufen, um die Zeiträume zu sehen.");
            }

            var zeitraum = auswertung.Zeitraum;
            return new WerkzeugErgebnis(new
            {
                zeitraum = Kurz(zeitraum, kontext),
                versteuerungsart = auswertung.Versteuerungsart.ToString(),
                kennzahlen = auswertung.Kennzahlen.Select(kennzahl => new
                {
                    kennzahl.Nummer,
                    kennzahl.Label,
                    rolle = kennzahl.Rolle.ToString(),
                    kennzahl.Betrag,
                    kennzahl.Steuer,
                    posten = kennzahl.Posten.Count + kennzahl.SteuerPosten.Count,
                }).ToList(),
                ergebnis = auswertung.Ergebnis is { } ergebnis ? new { art = ergebnis.Art.ToString(), ergebnis.Betrag } : null,
                gemeldet = auswertung.Meldungen.Select(meldung => new { meldung.GemeldetAm, meldung.Berichtigung, ergebnis = new { art = meldung.Ergebnis.Art.ToString(), meldung.Ergebnis.Betrag } }).ToList(),
                abweichungen = auswertung.Abweichungen.Select(abweichung => new { abweichung.Nummer, abweichung.Label, abweichung.Gemeldet, abweichung.Heute, abweichung.Differenz }).ToList(),
                nochOffen = new
                {
                    vorschlaegeImEingang = auswertung.NochOffen.Vorschlaege,
                    belegeZuPruefen = auswertung.NochOffen.BelegeZuPruefen,
                    buchungenOhneBeleg = auswertung.NochOffen.OhneBeleg.Count,
                    unbezahlt = auswertung.NochOffen.Unbezahlt.Count,
                },
                hinweise = (auswertung.Hinweise ?? []).Concat(auswertung.Vorlaeufig ?? []).ToList(),
            });
        }

        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr || await uva.ListAsync(jahr, cancellationToken) is not { } liste)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        return new WerkzeugErgebnis(new
        {
            jahr,
            heute = liste.Heute,
            regelwerk = liste.Regelwerk,
            zeitraeume = liste.Zeitraeume.Select(zeitraum => Kurz(zeitraum, kontext)).ToList(),
        });
    }

    private static object Kurz(UvaZeitraumView zeitraum, AssistentLaufKontext kontext) => new
    {
        verweis = kontext.Verweis(VerweisArt.Uva, zeitraum.Kennung, $"UVA {zeitraum.Bezeichnung}", zeitraum.Von.Year),
        kennung = zeitraum.Kennung,
        bezeichnung = zeitraum.Bezeichnung,
        von = zeitraum.Von,
        bis = zeitraum.Bis,
        faelligAm = zeitraum.FaelligAm,
        lage = zeitraum.Lage.ToString(),
        status = zeitraum.Status.ToString(),
        ergebnis = zeitraum.Ergebnis is { } ergebnis ? new { art = ergebnis.Art.ToString(), ergebnis.Betrag } : null,
        abweichung = zeitraum.Abweichung,
        vorDerAnwendung = zeitraum.VorDerAnwendung,
    };
}

/// <summary>The asset register of a year: Wirtschaftsgüter with their depreciation, sums, and what ends soon.</summary>
internal sealed class AnlagenWerkzeug(IAnlagenverzeichnisService anlagen) : IAssistentWerkzeug
{
    private const int Hoechstens = 40;

    public string Name => "anlagen_lesen";

    public string Beschreibung => "Liest das Anlagenverzeichnis eines Jahres: Wirtschaftsgüter mit Anschaffung, Nutzungsdauer, Abschreibung und Buchwert, Summen und was bald endet. Beträge vom Fachkern.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "sieht das Anlagenverzeichnis an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        var result = await anlagen.GetVerzeichnisAsync(jahr, cancellationToken);
        if (result.Value is not { } verzeichnis)
        {
            return WerkzeugErgebnis.Fehler("Für dieses Jahr gibt es kein Anlagenverzeichnis (kein Regelwerk).");
        }

        return new WerkzeugErgebnis(new
        {
            jahr,
            abgeschlossen = verzeichnis.Abgeschlossen,
            anzahl = verzeichnis.Zeilen.Count,
            wirtschaftsgueter = verzeichnis.Zeilen.Take(Hoechstens).Select(eintrag => new
            {
                verweis = kontext.Verweis(VerweisArt.Wirtschaftsgut, eintrag.Id.ToString(), eintrag.Bezeichnung, jahr),
                id = eintrag.Id,
                eintrag.Bezeichnung,
                eintrag.Lieferant,
                eintrag.Inbetriebnahme,
                eintrag.NutzungsdauerJahre,
                eintrag.LetztesJahr,
                eintrag.AbgangDatum,
                zahlen = eintrag.Zeile,
            }).ToList(),
            summen = verzeichnis.Summen,
            endetBald = verzeichnis.EndetBald.Select(eintrag => new
            {
                verweis = kontext.Verweis(VerweisArt.Wirtschaftsgut, eintrag.Id.ToString(), eintrag.Bezeichnung, jahr),
                eintrag.Bezeichnung,
                eintrag.LetztesJahr,
            }).ToList(),
        });
    }
}

/// <summary>„Was ist zu tun?“: Eingang, Belege, Buchungen ohne Beleg, Fristen, offene Rechnungen and the next step.</summary>
internal sealed class OffenePunkteWerkzeug(IOffenePunkteService offenePunkte) : IAssistentWerkzeug
{
    public string Name => "offene_punkte";

    public string Beschreibung => "Liest, was beim Mandanten zu tun ist: wartende Vorschläge und Belege, Buchungen ohne Beleg, fehlende regelmäßige Buchungen, Fristen (UVA), offene Rechnungen und den nächsten Schritt.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "sieht nach, was zu tun ist";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr || await offenePunkte.GetAsync(jahr, cancellationToken) is not { } view)
        {
            return WerkzeugErgebnis.Fehler("Für dieses Jahr lässt sich nichts sagen (kein Regelwerk).");
        }

        return new WerkzeugErgebnis(new
        {
            view.Jahr,
            view.Heute,
            eingang = view.Eingang,
            belegeZuPruefen = view.Belege,
            ohneBeleg = view.OhneBeleg,
            fehlendeRegelmaessigeBuchungen = view.Fehlend.Count,
            fristen = view.Fristen.Select(frist => new { art = frist.Art.ToString(), frist.Titel, frist.FaelligAm, frist.TageBis, frist.Zeitraum }).ToList(),
            offeneRechnungen = view.Rechnungen,
            rechnungsentwuerfe = view.Entwuerfe.Anzahl,
            abzurechnendeVermittlungsfaelle = view.Abrechnen,
            naechsterSchritt = view.NaechsterSchritt.ToString(),
        });
    }
}

/// <summary>Fahrten and Eigenverbrauch of a year in sums.</summary>
internal sealed class FahrtenEigenverbrauchWerkzeug(IFahrtenService fahrten, IEigenverbrauchService eigenverbrauch) : IAssistentWerkzeug
{
    public string Name => "fahrten_und_eigenverbrauch";

    public string Beschreibung => "Liest die Fahrtenliste eines Jahres in Summen (Fahrten, Kilometer, Kilometergeld, Übernahme in die Buchhaltung) und den Eigenverbrauch des Standorts (Berechnung, Übernahme). Beträge vom Fachkern.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "sieht Fahrten und Eigenverbrauch an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        var jahresFahrten = (await fahrten.GetJahrAsync(jahr, cancellationToken))?.Value;
        var verbrauch = (await eigenverbrauch.GetAsync(jahr, null, cancellationToken))?.Value;
        var jahrText = jahr.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new WerkzeugErgebnis(new
        {
            jahr,
            fahrten = jahresFahrten is null ? null : new
            {
                verweis = kontext.Verweis(VerweisArt.Fahrten, jahrText, $"Fahrtenliste {jahr}", jahr),
                summen = jahresFahrten.Summen,
                saetze = jahresFahrten.Saetze,
                uebernommen = jahresFahrten.Uebernahme is { } uebernahme ? new { uebernahme.UebernommenAm, uebernahme.Belegnummer } : null,
            },
            eigenverbrauch = verbrauch is null || !verbrauch.Angelegt ? null : new
            {
                verweis = kontext.Verweis(VerweisArt.Eigenverbrauch, jahrText, $"Eigenverbrauch {jahr}, {verbrauch.StandortName}", jahr),
                standort = verbrauch.StandortName,
                berechnung = verbrauch.Berechnung,
                uebernommen = verbrauch.Uebernahme is not null,
            },
        });
    }
}
