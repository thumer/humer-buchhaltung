using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Rechnungen;

/// <summary>Turns the outcome of a step on an invoice into the answer, with German sentences per field that say what to do.</summary>
internal static class RechnungAnswers
{
    private const string NotTaken = "Die Eingabe wurde nicht übernommen.";

    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(RechnungResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            RechnungFailure.Invalid => InvalidInput.Fields(Fields(result.Errors.Select(error => (error.Field, For(error))))),
            RechnungFailure.Unvollstaendig => TypedResults.ValidationProblem(
                Fields(result.Pflichtangaben.Where(befund => befund.Blockiert).Select(befund => (befund.Field, PflichtangabeTexte.Text(befund)))),
                title: "Die Rechnung ist noch nicht vollständig.",
                detail: "Bevor die Rechnung eine Nummer bekommt, fehlen noch Angaben. Jede Meldung sagt, wo sie eingetragen werden.",
                extensions: new Dictionary<string, object?> { ["pflichtangaben"] = result.Pflichtangaben.Select(PflichtangabeTexte.View).ToList() }),
            RechnungFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Rechnung nicht gefunden",
                detail: "Diese Rechnung gibt es in diesem Mandanten nicht (mehr)."),
            RechnungFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Diese Rechnung oder einer ihrer Vermittlungsfälle wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und es noch einmal versuchen."),
            RechnungFailure.Ausgestellt => Conflict(
                "Rechnung ausgestellt",
                "Diese Rechnung ist ausgestellt und hat ihre Nummer; sie ändert sich nicht mehr und wird nicht gelöscht. Korrigiert wird mit einer Stornorechnung, auf Wunsch gleich mit einem neuen Entwurf."),
            RechnungFailure.FalscherStatus => Conflict(
                "Nicht möglich",
                "Das geht bei dieser Rechnung in ihrem Stand nicht: Bezahlt wird nur eine ausgestellte, offene Rechnung, zurückgenommen nur eine bestätigte Zahlung, storniert nur eine ausgestellte Rechnung, die noch nicht storniert ist. Eine Stornorechnung gilt als bezahlt, wenn das Geld einer bezahlten Rechnung zurückgezahlt wurde."),
            RechnungFailure.Buchung => Buchung(result),
            RechnungFailure.Beleg => Conflict(
                "PDF nicht abgelegt",
                "Das PDF der Rechnung ließ sich nicht als Beleg bei ihrer Buchung ablegen, oder der gewählte Beleg wartet nicht mehr in der Belegprüfung. Es wurde nichts gespeichert; bitte noch einmal versuchen."),
            RechnungFailure.NummerVergeben => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["nummer"] = ["Diese Rechnungsnummer gibt es in diesem Mandanten schon. Jede Nummer wird nur einmal vergeben."] },
                title: NotTaken),
            RechnungFailure.FallVergeben => TypedResults.ValidationProblem(
                Fields(result.Errors.Select(error => (error.Field, "Dieser Vermittlungsfall wurde inzwischen mit einer anderen Rechnung oder einer Gutschrift abgerechnet. Ein Fall wird nur einmal abgerechnet; bitte die Position entfernen."))),
                title: "Vermittlungsfall schon abgerechnet"),
            RechnungFailure.NichtsOffen => Conflict(
                "Nichts offen",
                "Dieser Kunde hat keine überfällige Rechnung. Eine Zahlungserinnerung gibt es für ausgestellte, noch nicht bezahlte Rechnungen; ohne Auswahl für die überfälligen."),
            RechnungFailure.NummerLuecke => TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["nummer"] = [$"Die nächste Nummer dieses Jahres wäre {result.ErwarteteNummer}. Mit dieser Nummer bliebe eine Lücke (oder sie füllt eine). Stimmt die Nummer so, wie sie auf der Rechnung steht, bitte bestätigen."],
                },
                title: "Nummer bitte bestätigen",
                extensions: new Dictionary<string, object?> { ["erwarteteNummer"] = result.ErwarteteNummer }),
            RechnungFailure.NichtZurueckzunehmen => Conflict(
                "Nicht mehr zurückzunehmen",
                "Diese übernommene Rechnung lässt sich nicht mehr zurücknehmen: Nach ihr wurde im selben Jahr schon eine Rechnung ausgestellt, oder ihre Buchung ist gemeldet oder festgeschrieben. Ist sie falsch, wird sie mit einer Stornorechnung korrigiert."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    public static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("rechnungsdatum", FieldErrorCode.OutOfRange) => "Eine Rechnung wird an ihrem Tag ausgestellt, nicht im Voraus. Bitte ein Datum bis heute angeben.",
        ("rechnungsdatum", FieldErrorCode.Inconsistent) => "Die Nummern folgen den Tagen: Das Rechnungsdatum darf nicht vor dem der zuletzt ausgestellten Rechnung des Jahres liegen.",
        ("datum", FieldErrorCode.OutOfRange) => "Die Stornorechnung wird an ihrem Tag ausgestellt, nicht im Voraus. Bitte ein Datum bis heute angeben.",
        ("datum", FieldErrorCode.Inconsistent) => "Die Stornorechnung kann nicht vor der Rechnung liegen, die sie aufhebt, und nicht vor der zuletzt ausgestellten Rechnung des Jahres.",
        ("faelligAm", FieldErrorCode.Inconsistent) => "Fällig wird eine Rechnung frühestens an ihrem Datum.",
        ("bezahltAm", FieldErrorCode.OutOfRange) => "Bitte den Tag angeben, an dem das Geld eingegangen ist; er liegt nicht in der Zukunft.",
        ("bezahltAm", FieldErrorCode.Inconsistent) => "Die gewählte Buchung nennt einen anderen Zahlungstag. Bei einer schon gebuchten Einnahme gilt deren Tag; bitte das Feld leer lassen oder dort korrigieren.",
        ("zahlungUebertragen", FieldErrorCode.InvalidValue) => "Hier gibt es keine Zahlung zu übertragen: Die stornierte Rechnung war nicht bezahlt, oder ihr Geld wurde schon zurückgezahlt.",
        ("zahlungUebertragen", FieldErrorCode.Inconsistent) => "Die Zahlung lässt sich nur übertragen, wenn die neue Rechnung denselben Gesamtbetrag hat. Sonst fließt der Unterschied wirklich: bitte die Rückzahlung bei der Stornorechnung und die Zahlung bei dieser Rechnung je mit ihrem Tag bestätigen.",
        ("buchungId", FieldErrorCode.UnknownReference) => "Diese Buchung gibt es in diesem Mandanten nicht.",
        ("buchungId", FieldErrorCode.InvalidValue) => "Diese Buchung lässt sich nicht übernehmen: Es muss eine bestätigte Einnahme dieses Kunden sein, weder storniert noch ein Storno, und noch zu keiner Rechnung oder Jahresübernahme gehörig.",
        ("buchungId", FieldErrorCode.Inconsistent) => "Der Betrag dieser Buchung stimmt nicht mit dem Gesamtbetrag der Rechnung überein.",
        ("bezahltAm", FieldErrorCode.Required) => "Bitte den Tag angeben, an dem das Geld eingegangen ist.",
        ("zahlungsweg", FieldErrorCode.InvalidValue) => "Bitte Bank oder bar wählen; eine Rechnung wird mit Geld bezahlt.",
        ("leistungBis", FieldErrorCode.Inconsistent) => "Das Ende des Leistungszeitraums liegt vor seinem Beginn.",
        ("positionen", FieldErrorCode.Duplicate) => "Ein Vermittlungsfall steht nur einmal auf einer Rechnung.",
        ("belegId", FieldErrorCode.UnknownReference) => "Diesen Beleg gibt es nicht, oder er gehört schon zu einer Buchung oder ist verworfen. Bitte das PDF der Rechnung neu hochladen.",
        ("rechnungIds", FieldErrorCode.UnknownReference) => "Eine der Rechnungen ist nicht offen oder gehört zu einem anderen Kunden.",
        ("geschaeftspartnerId", FieldErrorCode.Required) => "Bitte den Kunden wählen.",
        ("nummer", FieldErrorCode.Required) => "Bitte die Nummer angeben, die auf der Rechnung steht.",
        ("nummernmuster", _) or ("mindeststellen", _) => RechnungseinstellungenController.For(error),
        (_, FieldErrorCode.OutOfRange) when error.Field.EndsWith(".menge", StringComparison.Ordinal) => "Bitte eine Menge ungleich 0 mit höchstens drei Nachkommastellen angeben.",
        (_, FieldErrorCode.UnknownReference) when error.Field.EndsWith(".vermittlungsfallId", StringComparison.Ordinal) => "Diesen Vermittlungsfall gibt es in diesem Mandanten nicht.",
        _ => FieldErrorMessages.For(error),
    };

    /// <summary>
    /// The books refused the Buchung of the invoice. Their answer says why; field errors are moved to the fields of the invoice
    /// (dates, customer, the lines by their number).
    /// </summary>
    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Buchung<T>(RechnungResult<T> result)
        where T : class
    {
        var refusal = BuchungAnswers.Describe(
            result.Buchung!,
            new RefusalTexts("Die Buchung dieser Rechnung lässt sich so nicht ändern. Korrigiert wird mit einer Stornorechnung."));
        var errors = refusal.Errors
            .GroupBy(entry => RechnungField(entry.Key))
            .ToDictionary(group => group.Key, group => group.SelectMany(entry => entry.Value).Distinct().ToArray());
        var moved = refusal with { Errors = errors };
        return moved.IsValidation ? moved.AsValidationProblem() : moved.AsProblem();
    }

    private static string RechnungField(string field) => field switch
    {
        "belegdatum" => "rechnungsdatum",
        "leistungsdatum" => "leistungBis",
        "zahlungsdatum" => "bezahltAm",
        "belegnummer" => "nummer",
        _ => field,
    };

    private static Dictionary<string, string[]> Fields(IEnumerable<(string Field, string Message)> entries) =>
        entries.GroupBy(entry => entry.Field).ToDictionary(group => group.Key, group => group.Select(entry => entry.Message).Distinct().ToArray());

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
