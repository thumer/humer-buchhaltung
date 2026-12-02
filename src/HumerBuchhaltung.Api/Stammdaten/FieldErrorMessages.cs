using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>The German sentences shown for a field error of the master data.</summary>
internal static class FieldErrorMessages
{
    /// <summary>Says in German what is wrong and, where possible, what a correct value looks like.</summary>
    public static string For(FieldError error) => error.Code switch
    {
        FieldErrorCode.Required => "Bitte ausfüllen.",
        FieldErrorCode.TooLong => $"Zu lang: höchstens {error.Limit} Zeichen.",
        FieldErrorCode.TooMany => $"Zu viele Einträge: höchstens {error.Limit}.",
        FieldErrorCode.InvalidIban => "Das ist keine gültige IBAN. Bitte Ziffern und Länge prüfen.",
        FieldErrorCode.InvalidUid => "Das ist keine gültige UID-Nummer. Eine österreichische lautet ATU und acht Ziffern.",
        FieldErrorCode.InvalidEmail => "Das ist keine gültige E-Mail-Adresse.",
        FieldErrorCode.InvalidPostalCode => "Die Postleitzahl ist zu lang.",
        FieldErrorCode.InvalidCountry => "Bitte das Land mit zwei Buchstaben angeben, zum Beispiel AT oder DE.",
        FieldErrorCode.InvalidSozialversicherungsnummer => "Die Sozialversicherungsnummer hat zehn Ziffern.",
        FieldErrorCode.InvalidZaehlpunkt => "Eine Zählpunktnummer beginnt mit AT und hat 33 Zeichen.",
        FieldErrorCode.InvalidGln => "Eine GLN hat 13 Ziffern.",
        FieldErrorCode.InvalidYear => "Bitte ein Jahr zwischen 2000 und 2100 angeben.",
        FieldErrorCode.OutOfRange => "Der Wert liegt außerhalb des möglichen Bereichs.",
        FieldErrorCode.UnknownReference => "Der gewählte Eintrag existiert in diesem Mandanten nicht.",
        FieldErrorCode.Duplicate => "Dazu gibt es schon einen Eintrag.",
        FieldErrorCode.SharesNotComplete => "Die Anteile müssen zusammen 100 % ergeben.",
        FieldErrorCode.Inconsistent => "Das passt nicht zu den anderen Angaben.",
        FieldErrorCode.NotWholeCents => "Bitte den Betrag auf den Cent genau angeben, mit höchstens zwei Nachkommastellen.",
        FieldErrorCode.AmountsDoNotAddUp => "Netto und Umsatzsteuer ergeben nicht den Bruttobetrag. Bitte die Beträge laut Beleg prüfen.",
        FieldErrorCode.NoRegelwerk => $"Für dieses Jahr gibt es noch kein Regelwerk. Möglich sind {JahreMitRegelwerk()}.",
        FieldErrorCode.NotInRegelwerk => "Das gibt es im Regelwerk nicht oder es passt nicht zur Art (Einnahme oder Ausgabe). Bitte einen Eintrag aus der Liste wählen.",
        FieldErrorCode.JahrAbgeschlossen =>
            $"Das Jahr {error.Limit} ist abgeschlossen; was dort gerechnet wurde, bleibt. Geändert wird nur, was offene Jahre betrifft: zum Beispiel mit einem neuen Eintrag ab 1. Jänner {error.Limit + 1} oder, bei einer Kategorie, mit einer neuen Kategorie.",
        _ => "Dieser Wert ist nicht möglich.",
    };

    /// <summary>„2025, 2026 und 2027“: the years that have a rule set, as every message names them.</summary>
    internal static string JahreMitRegelwerk()
    {
        var jahre = Regelwerke.Jahre.Select(jahr => jahr.ToString(CultureInfo.InvariantCulture)).ToList();
        return jahre.Count < 2 ? string.Concat(jahre) : $"{string.Join(", ", jahre[..^1])} und {jahre[^1]}";
    }
}
