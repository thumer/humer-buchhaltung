using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Pruefung;

/// <summary>Turns the outcome of a step of the Prüfung into the answer, with German sentences that say what to do.</summary>
internal static class PruefungAnswers
{
    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(PruefungResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            PruefungFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            PruefungFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Entscheidung nicht gefunden",
                detail: "Diese Entscheidung gibt es nicht (mehr)."),
            PruefungFailure.NichtMehrAktuell => Conflict(
                "Nicht mehr aktuell",
                "Ein gewählter Hinweis wird inzwischen nicht mehr gefunden, etwa weil die Buchung geändert wurde. Es wurde nichts entschieden. Bitte die Prüfung neu laden."),
            PruefungFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Diese Entscheidung wurde inzwischen an anderer Stelle geändert. Bitte die Prüfung neu laden und noch einmal versuchen."),
            PruefungFailure.Laeuft => Conflict(
                "Durchsicht läuft",
                "Für diesen Mandanten läuft gerade schon eine Durchsicht durch die KI. Bitte warten, bis sie fertig ist; ihr Ergebnis erscheint dann auf dieser Seite."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("jahr", _) => "Bitte ein Jahr zwischen 2000 und 2100 angeben.",
        ("zeitraum", _) => "Diesen Voranmeldungszeitraum gibt es für den Mandanten in diesem Jahr nicht. Bitte „Ganzes Jahr“ oder einen Zeitraum aus der Liste wählen.",
        ("schluessel", FieldErrorCode.Inconsistent) => "Mehrere auf einmal lassen sich nur bloße Hinweise vermerken. Fehler und was „bitte ansehen“ ist, bitte einzeln ansehen und begründen.",
        ("schluessel", FieldErrorCode.TooMany) => $"Bitte höchstens {PruefEntscheidungEingabe.MaxSchluessel} Hinweise auf einmal entscheiden.",
        ("schluessel", _) => "Bitte mindestens einen Hinweis wählen.",
        ("begruendung", FieldErrorCode.TooLong) => $"Bitte die Begründung auf höchstens {Pruefentscheidung.BegruendungMaxLength.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Zeichen kürzen.",
        ("begruendung", _) => "Bitte kurz begründen, warum es so stimmt – zum Beispiel „Teilzahlung, Rest folgt im Dezember“.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
