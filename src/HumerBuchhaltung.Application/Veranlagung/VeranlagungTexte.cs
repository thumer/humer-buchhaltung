using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Application.Veranlagung;

/// <summary>
/// The German sentences of the Arbeitnehmerveranlagung, in one place for the page and the PDF: one per hint of the Fachkern
/// (<see cref="VeranlagungHinweisCode"/>) and per case of a Pflichtveranlagung (<see cref="PflichtveranlagungGrund"/>). Each
/// says what it means and what to do; amounts and days as the screens show them.
/// </summary>
public static class VeranlagungTexte
{
    /// <param name="zeile">The name of the line the hint concerns, as the form calls it, if any.</param>
    /// <param name="bezeichnung">The label of the Buchung or work equipment it concerns, if any.</param>
    /// <param name="begriffe">The words of the year for working at home („Homeoffice“ up to 2024); Telearbeit when not given.</param>
    public static string Hinweis(VeranlagungHinweis hinweis, string? zeile, string? bezeichnung, TelearbeitBegriffe? begriffe = null)
    {
        ArgumentNullException.ThrowIfNull(hinweis);
        var wort = begriffe ?? TelearbeitBegriffe.Telearbeit;
        var betrag = hinweis.Betrag is { } wert ? PruefText.Euro(wert) : null;
        var linie = zeile is null ? "Die Zeile" : $"„{zeile}“";
        var was = bezeichnung is null ? "Ein Eintrag" : $"„{bezeichnung}“";
        return hinweis.Code switch
        {
            VeranlagungHinweisCode.RegelwerkVorlaeufig =>
                "Die Regeln dieses Jahres sind teilweise vorläufig. Bitte die Kennzahlen vor dem Ausfüllen mit dem Formular in FinanzOnline vergleichen.",
            VeranlagungHinweisCode.KeinLohnzettel =>
                "Für dieses Jahr ist kein Lohnzettel erfasst. Bitte die Lohnzettel eintragen; sie stehen in FinanzOnline im Steuerakt des Jahres.",
            VeranlagungHinweisCode.LohnzettelUeberschneiden =>
                "Zwei Lohnzettel derselben Stelle überschneiden sich zeitlich. Bitte prüfen, ob ein Lohnzettel doppelt erfasst ist.",
            VeranlagungHinweisCode.OhneBeleg =>
                $"{was} hat keinen Beleg. Bitte den Beleg zur Buchung legen oder einen anderen Nachweis aufbewahren; das Finanzamt kann ihn verlangen.",
            VeranlagungHinweisCode.AutomatischUebermittelt =>
                $"{linie}{Klammer(betrag)} übermittelt der Empfänger selbst an das Finanzamt. Bitte nichts eintragen; die Kennzahl ist nur für einen abweichenden Betrag.",
            VeranlagungHinweisCode.NurWennNichtImLohnzettel =>
                $"{linie} nur eintragen, soweit der Arbeitgeber die Beträge nicht schon bei der Lohnverrechnung abgezogen hat. Bitte am Lohnzettel nachsehen.",
            VeranlagungHinweisCode.HoechstbetragUeberschritten =>
                $"{linie} übersteigt den Höchstbetrag des Jahres; {betrag ?? "der Rest"} sind nicht absetzbar. Eingetragen wird höchstens der Höchstbetrag.",
            VeranlagungHinweisCode.SpendenHoechstbetragNichtGeprueft =>
                "Spenden zählen höchstens bis 10 % des Gesamtbetrags der Einkünfte; das prüft die Anwendung nicht. Bei hohen Spenden bitte nachrechnen.",
            VeranlagungHinweisCode.Selbstbehalt =>
                $"Bei {linie} zieht das Finanzamt einen Selbstbehalt ab, der vom Einkommen abhängt; es wirkt sich daher weniger aus. Eintragen bitte trotzdem den vollen Betrag.",
            VeranlagungHinweisCode.DigitaleArbeitsmittelGekuerzt =>
                $"Digitale Arbeitsmittel werden um {wort.DiePauschale} gekürzt{Klammer(betrag)}. Bitte den ungekürzten Betrag eintragen; das Finanzamt kürzt selbst.",
            VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch =>
                $"Die Differenz {wort.ZurPauschale}{Klammer(betrag)} berücksichtigt das Finanzamt automatisch aus dem Lohnzettel. Bitte nicht eintragen.",
            VeranlagungHinweisCode.TelearbeitspauschaleEntfallen =>
                $"Seit 2027 gibt es keine Telearbeitspauschale mehr, ein Lohnzettel zeigt aber {betrag ?? "einen Betrag"} steuerfrei. Bitte den Lohnzettel mit dem Arbeitgeber klären.",
            VeranlagungHinweisCode.ArbeitszimmerUndTelearbeit =>
                $"Neben einem Arbeitszimmer wird die Differenz {wort.ZurPauschale} nicht abgezogen. Bitte prüfen, ob das Arbeitszimmer die Voraussetzungen erfüllt.",
            VeranlagungHinweisCode.MobiliarZuWenigTelearbeitstage =>
                $"Für Mobiliar fehlen in diesem Jahr die nötigen {wort.Tage} laut Lohnzettel. Abgezogen wird nichts; {betrag ?? "der Aufwand"} wird in die Folgejahre vorgetragen.",
            VeranlagungHinweisCode.MobiliarOhneVereinbarung =>
                $"Mobiliar setzt eine Vereinbarung über Telearbeit mit dem Arbeitgeber voraus. Abgezogen wird nichts; {betrag ?? "der Aufwand"} wird vorgetragen. Gibt es eine Vereinbarung, bitte in den Einstellungen des Jahres ankreuzen.",
            VeranlagungHinweisCode.MobiliarVortragNichtEintragen =>
                $"{betrag ?? "Mobiliar"} aus Vorjahren zieht das Finanzamt selbst vom Vortrag ab. Bitte nicht eintragen; eingetragen wird nur das Mobiliar dieses Jahres.",
            VeranlagungHinweisCode.MobiliarVortragBleibt =>
                $"Vom Mobiliar bleibt{(betrag is null ? " ein Teil" : $" ein Vortrag von {betrag}")} für die Folgejahre. Das Finanzamt trägt den Betrag selbst vor; das nächste Jahr rechnet hier damit weiter.",
            VeranlagungHinweisCode.WerbungskostenUnterPauschale =>
                $"Die Werbungskosten{Klammer(betrag)} übersteigen die Werbungskostenpauschale nicht. Eintragen ändert nichts, die Pauschale steht ohnehin zu.",
            VeranlagungHinweisCode.PositionUeberGwgGrenze =>
                $"{was}{Klammer(betrag)} liegt über der Grenze für geringwertige Wirtschaftsgüter und ist über die Nutzungsdauer abzuschreiben. Bitte im Anlagenverzeichnis als Arbeitsmittel erfassen und mit der Buchung verknüpfen.",
            VeranlagungHinweisCode.RestbuchwertBeiAbgang =>
                $"{was} ist mit einem Restbuchwert ausgeschieden{Klammer(betrag, "beruflicher Anteil ")}. Abgezogen wird er hier nicht; bitte mit der Steuerberatung klären.",
            VeranlagungHinweisCode.UebernahmeBuchwertWeichtAb =>
                $"Der übernommene Buchwert von {was} weicht{(betrag is null ? string.Empty : $" um {betrag}")} vom Abschreibungsplan ab. Bitte den Buchwert prüfen; die Abschreibung läuft vom angegebenen Wert weiter.",
            VeranlagungHinweisCode.ZeileNegativ =>
                $"Bei {linie} übersteigen die Erstattungen die Ausgaben; die Zeile zählt mit 0 €. Bitte prüfen, ob eine Erstattung zu einer anderen Zeile gehört.",
            VeranlagungHinweisCode.NebeneinkuenfteSteuerfrei =>
                $"Die Nebeneinkünfte{Klammer(betrag)} bleiben durch den Veranlagungsfreibetrag steuerfrei. In die L 1 gehören sie nicht.",
            VeranlagungHinweisCode.NebeneinkuenfteMitE1 =>
                $"Die Nebeneinkünfte übersteigen den Veranlagungsfreibetrag; {betrag ?? "ein Teil"} ist steuerpflichtig. Das ist eine Pflichtveranlagung mit der Einkommensteuererklärung E 1 statt der L 1 allein; bitte mit der Steuerberatung klären.",
            VeranlagungHinweisCode.HochrechnungMoeglich =>
                "Arbeitslosengeld und andere Leistungen des AMS sind steuerfrei, können aber die Steuer auf das übrige Einkommen des Jahres erhöhen. Das Finanzamt rechnet das selbst.",
            VeranlagungHinweisCode.VeranlagungVonAmtsWegen =>
                "Wegen Krankengeld oder ähnlicher Bezüge veranlagt das Finanzamt von Amts wegen. Eine eigene Erklärung ist trotzdem möglich, etwa um Werbungskosten geltend zu machen.",
            VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze =>
                $"Es liegt ein Fall der Pflichtveranlagung vor. Übersteigt das Einkommen {betrag ?? "die Grenze"}, ist die Erklärung bis zur Frist abzugeben.",
            _ => "Bitte diesen Punkt ansehen.",
        };
    }

    /// <summary>The case of a Pflichtveranlagung in plain words.</summary>
    /// <param name="begriffe">The words of the year for working at home („Homeoffice“ up to 2024); Telearbeit when not given.</param>
    public static string Pflichtgrund(PflichtveranlagungGrund grund, TelearbeitBegriffe? begriffe = null) => grund switch
    {
        PflichtveranlagungGrund.Nebeneinkuenfte =>
            "Nebeneinkünfte ohne Lohnsteuerabzug über dem Veranlagungsfreibetrag.",
        PflichtveranlagungGrund.MehrereBezuegeGleichzeitig =>
            "Zeitweise Bezüge von mehreren Stellen gleichzeitig, die gemeinsam versteuert werden.",
        PflichtveranlagungGrund.BezuegeNach69 =>
            "Bezüge wie Krankengeld, für die die auszahlende Stelle einen eigenen Lohnzettel ausstellt.",
        PflichtveranlagungGrund.TelearbeitspauschaleZuHoch =>
            $"Der Arbeitgeber hat mehr {(begriffe ?? TelearbeitBegriffe.Telearbeit).Pauschale} steuerfrei ausgezahlt, als zusteht.",
        _ => "Ein Fall der Pflichtveranlagung.",
    };

    /// <summary>What to do by when: a declaration due, a Veranlagung ex officio, or an application that is possible.</summary>
    public static string Pflichtveranlagung(PflichtveranlagungErgebnis ergebnis)
    {
        ArgumentNullException.ThrowIfNull(ergebnis);
        if (ergebnis.Gruende.Any(grund => grund.ErklaerungspflichtUeberGrenze))
        {
            return $"Pflichtveranlagung: Bitte die Erklärung bis {PruefText.Datum(ergebnis.AbgabeElektronisch)} über FinanzOnline abgeben (auf Papier bis {PruefText.Datum(ergebnis.AbgabePapier)}).";
        }

        return ergebnis.Pflicht
            ? $"Das Finanzamt veranlagt von Amts wegen. Eine eigene Erklärung ist bis {PruefText.Datum(ergebnis.AntragBis)} möglich."
            : $"Keine Pflichtveranlagung. Die Arbeitnehmerveranlagung lässt sich bis {PruefText.Datum(ergebnis.AntragBis)} beantragen.";
    }

    /// <summary>The title of the point on the start page.</summary>
    public static string Offen(VeranlagungOffenArt art, int jahr) => art switch
    {
        VeranlagungOffenArt.LohnzettelFehlt => $"Lohnzettel {jahr} fehlt",
        _ => $"Veranlagung {jahr} offen",
    };

    private static string Klammer(string? betrag, string vorher = "") => betrag is null ? string.Empty : $" ({vorher}{betrag})";
}
