using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Assistent;

/// <summary>Turns the outcome of a step of the Assistent into the answer, with calm German sentences that say what to do.</summary>
internal static class AssistentAnswers
{
    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(AssistentResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            AssistentFailure.Invalid => InvalidInput.Fields(
                result.Errors.GroupBy(error => error.Field).ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            AssistentFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Nicht gefunden",
                detail: "Das gibt es in diesem Mandanten nicht (mehr)."),
            AssistentFailure.Stale => Conflict("Inzwischen geändert", "Das wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und es noch einmal versuchen."),
            AssistentFailure.Archiviert => Conflict("Thread archiviert", "Dieser Thread ist archiviert. Bitte ihn aus dem Archiv zurückholen oder einen neuen Thread beginnen."),
            AssistentFailure.Laeuft => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Der Assistent antwortet gerade",
                detail: $"Der Assistent beantwortet in diesem Thread gerade eine Frage{(result.Fuer is { } fuer ? $" von {fuer}" : string.Empty)}. Bitte warten, bis die Antwort da ist, und dann noch einmal senden; die Nachricht bleibt im Feld.",
                extensions: new Dictionary<string, object?> { ["laeuft"] = true }),
            AssistentFailure.NichtEingerichtet => Conflict("Assistent nicht eingerichtet", "Der Assistent ist nicht eingerichtet; es geht nichts an ein Sprachmodell. Bitte der Verwaltung Bescheid geben."),
            AssistentFailure.KarteErledigt => Conflict("Schon erledigt", "Diese Karte wurde schon übernommen, verworfen oder ist nicht mehr möglich. Bitte die Seite neu laden."),
            AssistentFailure.Buchung => Buchung(result),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("text", FieldErrorCode.Required) => "Bitte eine Frage eingeben.",
        ("text", FieldErrorCode.TooLong) => $"Bitte die Frage auf höchstens {error.Limit} Zeichen kürzen.",
        ("titel", FieldErrorCode.Required) => "Bitte einen Titel eingeben.",
        ("titel", FieldErrorCode.TooLong) => $"Bitte einen Titel mit höchstens {error.Limit} Zeichen eingeben.",
        (var field, _) when field.StartsWith("pruefhinweis.", StringComparison.Ordinal) => "Dieser Prüfhinweis lässt sich so nicht zuordnen. Bitte den Thread über „Im Assistenten klären“ auf der Seite Prüfung öffnen.",
        _ => FieldErrorMessages.For(error),
    };

    /// <summary>The books refused the card; their answer says why, and the card is closed as no longer possible.</summary>
    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Buchung<T>(AssistentResult<T> result)
        where T : class =>
        BuchungAnswers.From(result.Buchung!, "Diese Buchung lässt sich so nicht mehr ändern. Die Karte ist geschlossen; korrigiert wird in der Buchungsliste.").Result switch
        {
            ValidationProblem problem => problem,
            ProblemHttpResult problem => problem,
            _ => throw UnexpectedOutcome.Of(result.Buchung!.Failure),
        };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
