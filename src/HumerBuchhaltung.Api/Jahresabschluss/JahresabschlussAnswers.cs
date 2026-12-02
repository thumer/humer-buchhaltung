using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Jahresabschluss;

/// <summary>Turns the outcome of closing a year into the answer, with German sentences that say what to do.</summary>
internal static class JahresabschlussAnswers
{
    public static Results<Ok<JahresabschlussStand>, ValidationProblem, ProblemHttpResult> From(JahresabschlussResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Value is { } stand)
        {
            return TypedResults.Ok(stand);
        }

        return result.Failure switch
        {
            JahresabschlussFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            JahresabschlussFailure.KeineGewinnermittlung => Conflict(
                "Nichts abzuschließen",
                "Dieser Mandant ermittelt in diesem Jahr keinen Gewinn (laut Steuerprofil). Ein Jahresabschluss ist hier nicht nötig."),
            JahresabschlussFailure.Abgeschlossen => Conflict(
                "Schon abgeschlossen",
                "Dieses Jahr ist bereits abgeschlossen. Ein zweites Mal wird es nicht abgeschlossen, und zurücknehmen lässt sich der Abschluss nicht."),
            JahresabschlussFailure.Hindert => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Noch nicht abzuschließen",
                detail: $"Vorher ist noch etwas zu erledigen: {string.Join(" ", result.Hindernisse.Select(punkt => punkt.Text))}",
                extensions: new Dictionary<string, object?> { ["hindernisse"] = result.Hindernisse }),
            JahresabschlussFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Seit dem Öffnen der Seite hat sich in diesem Jahr etwas geändert. Bitte die Checkliste noch einmal ansehen und dann abschließen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("bestaetigt", _) => "Bitte bestätigen, dass das Jahr abgeschlossen wird und sich das nicht zurücknehmen lässt.",
        ("stand", _) => "Der Stand der Checkliste fehlt. Bitte die Seite neu laden und noch einmal abschließen.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
