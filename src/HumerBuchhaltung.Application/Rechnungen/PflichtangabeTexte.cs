using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Application.Rechnungen;

/// <summary>A finding of the check before issuing, with the German sentence that says where to fix it.</summary>
public sealed record PflichtangabeView(PflichtangabeCode Code, string Field, bool Blockiert, string Text);

/// <summary>
/// The sentences for what is missing before an invoice can be issued, in one place for the draft (shown beside the form)
/// and for the refusal of issuing. Each says what is missing and where it is entered.
/// </summary>
public static class PflichtangabeTexte
{
    public static PflichtangabeView View(Pflichtangabe befund)
    {
        ArgumentNullException.ThrowIfNull(befund);
        return new PflichtangabeView(befund.Code, befund.Field, befund.Blockiert, Text(befund));
    }

    public static string Text(Pflichtangabe befund)
    {
        ArgumentNullException.ThrowIfNull(befund);
        return befund.Code switch
        {
            PflichtangabeCode.KeinRegelwerk =>
                $"Für das Jahr des Rechnungsdatums gibt es noch kein Regelwerk. Rechnungen lassen sich mit einem Datum in {string.Join(" oder ", Regelwerke.Jahre)} ausstellen; das Regelwerk des nächsten Jahres kommt mit einer neuen Version der Anwendung.",
            PflichtangabeCode.KleinunternehmerOhneRegel =>
                "Die Kleinunternehmerregelung bis 2024 (35.000 € netto, einmal in fünf Jahren um bis zu 15 % überschreitbar) bildet die Anwendung nicht ab. Eine Rechnung ohne Umsatzsteuer lässt sich daher erst mit einem Rechnungsdatum ab 2025 ausstellen.",
            PflichtangabeCode.KeinSteuerprofil =>
                "Am Rechnungsdatum gilt kein Steuerprofil. Bitte unter Stammdaten → Steuerprofil eintragen, ob der Mandant Kleinunternehmer ist oder Umsatzsteuer verrechnet.",
            PflichtangabeCode.KeinUnternehmer =>
                "Laut Steuerprofil ist der Mandant am Rechnungsdatum kein Unternehmer und stellt keine Rechnungen aus.",
            PflichtangabeCode.AusstellerName =>
                "Der Name des Mandanten für die Rechnung fehlt. Bitte unter Stammdaten → Mandant „Name laut Finanzamt“ eintragen.",
            PflichtangabeCode.AusstellerAnschrift =>
                "Die Anschrift des Mandanten ist unvollständig. Bitte unter Stammdaten → Mandant Straße, Postleitzahl und Ort eintragen.",
            PflichtangabeCode.AusstellerUid =>
                "Wer Umsatzsteuer verrechnet, nennt auf der Rechnung seine UID-Nummer. Bitte unter Stammdaten → Mandant die UID-Nummer eintragen.",
            PflichtangabeCode.Bankkonto =>
                "Für den Zahlungshinweis fehlt das Konto. Bitte unter Stammdaten → Rechnungen das Bankkonto wählen, auf das bezahlt wird.",
            PflichtangabeCode.Empfaenger =>
                "Bitte den Kunden wählen, an den die Rechnung geht.",
            PflichtangabeCode.EmpfaengerAnschrift when befund.Blockiert =>
                "Die Anschrift des Kunden ist unvollständig. Bitte beim Geschäftspartner Straße, Postleitzahl und Ort eintragen.",
            PflichtangabeCode.EmpfaengerAnschrift =>
                "Die Anschrift des Kunden ist unvollständig. Vorgeschrieben ist sie hier nicht, auf einer Rechnung aber üblich: bitte beim Geschäftspartner ergänzen.",
            PflichtangabeCode.EmpfaengerUid =>
                "Über 10.000 € brutto nennt die Rechnung an ein Unternehmen dessen UID-Nummer. Bitte beim Geschäftspartner eintragen; bei einer Privatperson entfällt sie.",
            PflichtangabeCode.Leistungszeitraum =>
                "Bitte den Tag oder den Zeitraum der Leistung angeben.",
            PflichtangabeCode.KeinePosition =>
                "Bitte mindestens eine Position eintragen.",
            PflichtangabeCode.PositionBezeichnung =>
                "Bitte angeben, welche Leistung erbracht wurde.",
            PflichtangabeCode.PositionKategorie =>
                "Bitte die Kategorie wählen, unter der die Einnahme gebucht wird, oder unter Stammdaten → Rechnungen eine Vorgabe setzen.",
            PflichtangabeCode.PositionSteuerschluessel =>
                "Dieser Steuerschlüssel passt nicht: Ein Kleinunternehmer verrechnet keine Umsatzsteuer („KU“), sonst gelten 20 % oder 10 %.",
            PflichtangabeCode.BetragNichtPositiv =>
                "Der Gesamtbetrag muss über 0 € liegen. Wer etwas zurücknimmt, stellt eine Stornorechnung aus.",
            PflichtangabeCode.FallNichtAbrechenbar =>
                "Dieser Vermittlungsfall lässt sich nicht abrechnen: Es fehlt der Auftrag oder die Provision, oder er ist schon mit einer Rechnung oder Gutschrift abgerechnet.",
            PflichtangabeCode.FallAndererAuftraggeber =>
                "Dieser Vermittlungsfall gehört zu einem anderen Auftraggeber als dem Kunden dieser Rechnung.",
            PflichtangabeCode.KleinunternehmerNaehertSich =>
                "Mit dieser Rechnung nähern sich die Umsätze des Jahres der Umsatzgrenze für Kleinunternehmer (80 % erreicht). Bitte die Entwicklung im Blick behalten und rechtzeitig mit der Steuerberatung sprechen.",
            PflichtangabeCode.KleinunternehmerGrenzeUeberschritten =>
                "Mit dieser Rechnung übersteigen die Umsätze des Jahres die Umsatzgrenze für Kleinunternehmer, aber nicht die Toleranz von 10 %. Für dieses Jahr bleibt es bei der Befreiung; im nächsten Jahr gilt sie nicht mehr – bitte mit der Steuerberatung das Steuerprofil ab 1. Jänner planen.",
            PflichtangabeCode.KleinunternehmerToleranzUeberschritten =>
                "Mit dieser Rechnung übersteigen die Umsätze des Jahres die Umsatzgrenze samt 10 % Toleranz. Die Befreiung endet dann mit genau diesem Umsatz: Diese Leistung und alles, was danach geleistet wird, ist umsatzsteuerpflichtig (frühere Umsätze des Jahres bleiben befreit). Bitte zuerst mit der Steuerberatung sprechen und das Steuerprofil ab dem Tag dieser Leistung auf Regelbesteuerung ändern; dann wird die Rechnung mit Umsatzsteuer ausgestellt. Ohne Umsatzsteuer nur, wenn der Zähler zu hoch ist (etwa weil ein Hilfsgeschäft mitgezählt ist) – dann bitte ausdrücklich bestätigen.",
            PflichtangabeCode.KleinunternehmerVorjahr =>
                "Im Vorjahr lagen die Umsätze über der Umsatzgrenze für Kleinunternehmer; in diesem Jahr gilt die Befreiung dann nicht. Bitte mit der Steuerberatung das Steuerprofil prüfen. Ohne Umsatzsteuer nur, wenn der Zähler des Vorjahres zu hoch ist – dann bitte ausdrücklich bestätigen.",
            _ => "Diese Angabe fehlt noch.",
        };
    }
}
