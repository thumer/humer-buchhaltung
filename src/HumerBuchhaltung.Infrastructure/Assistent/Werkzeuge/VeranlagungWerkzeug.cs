using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>
/// The Ausfüllhilfe of the Arbeitnehmerveranlagung of a year as the Fachkern calculates it: lines with their Kennzahlen,
/// Werbungskosten against the Pauschale, Telearbeit, furniture, Pflicht and deadlines, hints, what does not count, and the
/// comparison with the year before. The Herleitung of each line stays on the page.
/// </summary>
internal sealed class VeranlagungWerkzeug(IVeranlagungService veranlagung, IStammdatenService stammdaten) : IAssistentWerkzeug
{
    private const int HoechstensHinweise = 30;

    public string Name => "veranlagung_lesen";

    public string Beschreibung =>
        "Liest die Arbeitnehmerveranlagung (Formular L 1) eines Jahres: Zeilen mit Kennzahl und Beträgen, was noch leer ist, Werbungskosten gegen die Pauschale, Telearbeit, Mobiliar, Nebeneinkünfte, " +
        "Lohnzettel-Summen, Pflicht und Fristen, Hinweise, was nicht zählt (ohne Zeile, nicht bezahlt), Vergleich mit dem Vorjahr und ob schon eingereicht ist. Alle Beträge vom Fachkern. Für eine Privatperson.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Veranlagungsjahr, Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "liest die Arbeitnehmerveranlagung";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kontext);
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr || await veranlagung.GetAsync(jahr, cancellationToken) is not { } view)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        // The Ausfüllhilfe is open to every Mandant; for a business without anything in it, a table of zeros would mislead.
        if (Leer(view) && await stammdaten.GetMandantTypeAsync(cancellationToken) != MandantType.Privatperson)
        {
            return WerkzeugErgebnis.Fehler($"Dieser Mandant ist keine Privatperson und hat {jahr} nichts für eine Arbeitnehmerveranlagung. Für den Betrieb einnahmen_ausgaben und uva_lesen verwenden.");
        }

        if (!view.RegelnVorhanden)
        {
            return WerkzeugErgebnis.Fehler($"Für {jahr} hat die Anwendung keine Regeln der Arbeitnehmerveranlagung; es gibt sie für {string.Join(", ", view.JahreMitRegeln)}.");
        }

        return new WerkzeugErgebnis(new
        {
            verweis = kontext.Verweis(VerweisArt.Veranlagung, jahr.ToString(CultureInfo.InvariantCulture), $"Arbeitnehmerveranlagung {jahr}", jahr),
            jahr,
            zeilen = view.Zeilen.Where(MitBetrag).Select(zeile => new
            {
                zeile.Kennzahl,
                zeile.Name,
                gruppe = zeile.Gruppe.ToString(),
                erfassung = zeile.Erfassung.ToString(),
                zeile.Summe,
                zeile.Anzusetzen,
                zeile.Einzutragen,
            }).ToList(),
            zeilenOhneBetrag = view.Zeilen.Where(zeile => !MitBetrag(zeile)).Select(zeile => zeile.Name).ToList(),
            gruppen = view.Gruppen.Select(gruppe => new { gruppe = gruppe.Gruppe.ToString(), gruppe.Betrag, gruppe.Einzutragen }).ToList(),
            lohnzettel = view.Lohnzettel,
            werbungskosten = view.Werbungskosten,
            telearbeit = view.Telearbeit,
            telearbeitVereinbart = view.Einstellungen.TelearbeitVereinbart,
            mobiliar = view.Mobiliar,
            nebeneinkuenfte = view.Nebeneinkuenfte,
            pflichtveranlagung = view.Pflichtveranlagung is { } pflicht ? new
            {
                pflicht.Pflicht,
                gruende = pflicht.Gruende.Select(grund => new { grund.Fundstelle, grund.Text }).ToList(),
                pflicht.Erklaerungsgrenze,
                pflicht.AbgabePapier,
                pflicht.AbgabeElektronisch,
                pflicht.AntragBis,
                pflicht.Text,
            } : null,
            hinweise = view.Hinweise.Take(HoechstensHinweise).Select(hinweis => new
            {
                verweis = hinweis.Verweis is { } bezug
                    ? kontext.Verweis(bezug.Art == VeranlagungQuelle.Buchung ? VerweisArt.Buchung : VerweisArt.Wirtschaftsgut, bezug.Id.ToString(), bezug.Bezeichnung, jahr)
                    : null,
                schwere = hinweis.Schwere.ToString(),
                hinweis.Text,
                hinweis.Betrag,
            }).ToList(),
            weitereHinweise = view.Hinweise.Count > HoechstensHinweise ? view.Hinweise.Count - HoechstensHinweise : (int?)null,
            buchungenOhneZeile = view.OhneZeile,
            nichtBezahlt = view.NichtBezahlt,
            eingereicht = view.Eingereicht is { } eingereicht ? new
            {
                am = eingereicht.Einreichung.EingereichtAm,
                seitherGeaendert = eingereicht.Abweichungen.Select(abweichung => new { abweichung.Kennzahl, abweichung.Bezeichnung, abweichung.Eingereicht, abweichung.Jetzt }).ToList(),
            } : null,
            vorjahr = view.Vorjahr is { } vorjahr ? new
            {
                vorjahr.Jahr,
                einzutragen = vorjahr.Zeilen.Where(zeile => zeile.Vorjahr != 0m || zeile.Jahr != 0m).Select(zeile => new { zeile.Kennzahl, zeile.Name, zeile.Vorjahr, diesesJahr = zeile.Jahr }).ToList(),
            } : null,
            vorlaeufig = view.Vorlaeufig.Count > 0 ? view.Vorlaeufig : null,
        });
    }

    private static bool MitBetrag(VeranlagungZeileView zeile) => zeile.Summe != 0m || zeile.Anzusetzen != 0m || zeile.Einzutragen != 0m;

    private static bool Leer(VeranlagungView view) =>
        (view.Lohnzettel?.Anzahl ?? 0) == 0 && !view.Zeilen.Any(MitBetrag) && view.Einreichungen.Count == 0 && view.NichtBezahlt.Anzahl == 0;
}
