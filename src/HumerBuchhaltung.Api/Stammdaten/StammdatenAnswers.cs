using HumerBuchhaltung.Application.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>Turns the outcome of a change to master data into the answer, the same for every kind.</summary>
internal static class StammdatenAnswers
{
    public static Results<Ok<Stored<TData>>, ValidationProblem, ProblemHttpResult> From<TData>(StammdatenResult<TData> result)
    {
        if (result.Value is { } stored)
        {
            return TypedResults.Ok(stored);
        }

        return result.Failure switch
        {
            StammdatenFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(FieldErrorMessages.For).Distinct().ToArray())),
            StammdatenFailure.InUse => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Wird noch verwendet",
                detail: "Dieser Eintrag wird an anderer Stelle noch verwendet und kann deshalb nicht gelöscht werden."),
            StammdatenFailure.InBankregel => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Wird von einer Bankregel verwendet",
                detail: "Eine gelernte Regel der Bank schlägt diesen Eintrag vor. Bitte die Regel zuerst auf der Seite „Bank“ unter „Gelernte Regeln“ löschen."),
            _ => NotFound(),
        };
    }

    public static ProblemHttpResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Eintrag nicht gefunden",
            detail: "Diesen Eintrag gibt es nicht (mehr).");
}
