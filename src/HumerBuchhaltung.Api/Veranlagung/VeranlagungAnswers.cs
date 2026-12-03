using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Veranlagung;

/// <summary>Turns the outcome of a step of the Veranlagung into the answer, with German sentences that say what to do.</summary>
internal static class VeranlagungAnswers
{
    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(VeranlagungResult<T> result)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            VeranlagungFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            VeranlagungFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Einreichung nicht gefunden",
                detail: "Diese Einreichung gibt es (in diesem Mandanten) nicht."),
            VeranlagungFailure.Conflict => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Inzwischen geändert",
                detail: "Die Veranlagung dieses Jahres wurde inzwischen geändert oder schon als eingereicht markiert. Bitte die Seite neu laden; "
                    + "eine berichtigte Erklärung wird als Berichtigung der gültigen Einreichung markiert."),
            VeranlagungFailure.KeinRegelwerk => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: $"Für dieses Jahr gibt es noch keine Regeln der Arbeitnehmerveranlagung. Möglich sind {FieldErrorMessages.JahreMitRegelwerk()}."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("datum", FieldErrorCode.OutOfRange) => "Eingereicht wird nach dem Ende des Jahres und nicht in der Zukunft. Bitte den Tag laut FinanzOnline angeben.",
        ("mobiliarVortragStart", FieldErrorCode.OutOfRange) => "Bitte den Vortrag ohne Minus angeben.",
        ("grund", FieldErrorCode.Required) => "Bitte kurz angeben, warum die Einreichung zurückgenommen wird.",
        ("version", FieldErrorCode.Required) => "Bitte die Seite neu laden und die Änderung noch einmal eintragen.",
        _ => FieldErrorMessages.For(error),
    };
}
