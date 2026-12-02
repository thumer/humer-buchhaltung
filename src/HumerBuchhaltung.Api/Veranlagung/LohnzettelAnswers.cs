using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Veranlagung;

/// <summary>Turns the outcome of a step on a Lohnzettel into the answer, with German sentences that say what to do.</summary>
internal static class LohnzettelAnswers
{
    /// <summary>The amounts of the Lohnzettel, for the sentence on a negative one.</summary>
    private static readonly HashSet<string> Betraege =
    [
        "bruttobezuege",
        "steuerfreieBezuege",
        "sonstigeBezuege",
        "svBeitraegeSonstigeBezuege",
        "svBeitraegeLaufendeBezuege",
        "uebrigeAbzuege",
        "steuerpflichtigeBezuege",
        "anrechenbareLohnsteuer",
        "pendlerpauschale",
        "pendlereuro",
        "homeofficePauschaleArbeitgeber",
    ];

    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(LohnzettelResult<T> result)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            LohnzettelFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            LohnzettelFailure.NotFound => NotFound(),
            LohnzettelFailure.Stale => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Inzwischen geändert",
                detail: "Dieser Lohnzettel wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    public static ProblemHttpResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Lohnzettel nicht gefunden",
            detail: "Diesen Lohnzettel gibt es (in diesem Mandanten) nicht mehr.");

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("von" or "bis", FieldErrorCode.OutOfRange) => "Der Tag muss im Jahr des Lohnzettels liegen.",
        ("bis", FieldErrorCode.Inconsistent) => "„Bis“ darf nicht vor „Von“ liegen.",
        ("steuerpflichtigeBezuege", FieldErrorCode.Inconsistent) =>
            "Die steuerpflichtigen Bezüge (Kennzahl 245) können nicht höher sein als die Bruttobezüge (Kennzahl 210). Bitte beide Beträge am Lohnzettel prüfen.",
        ("homeofficeTage", FieldErrorCode.OutOfRange) => $"Bitte zwischen 0 und {Lohnzettel.MaxHomeofficeTage} Tage angeben.",
        ("homeofficeTage", FieldErrorCode.Inconsistent) => "Es können nicht mehr Homeoffice- oder Telearbeitstage sein, als der Zeitraum von „Von“ bis „Bis“ Tage hat.",
        ("belegId", FieldErrorCode.UnknownReference) => "Diesen Beleg gibt es in diesem Mandanten nicht. Bitte die Datei zuerst unter „Belege“ hochladen.",
        ("belegId", FieldErrorCode.Inconsistent) =>
            "Dieser Beleg gehört schon zu einer Buchung oder zu einem anderen Lohnzettel oder ist verworfen. Bitte einen Beleg wählen, der in der Belegprüfung wartet.",
        (var field, FieldErrorCode.OutOfRange) when Betraege.Contains(field) => "Bitte den Betrag ohne Minus angeben, wie er auf dem Lohnzettel steht.",
        _ => FieldErrorMessages.For(error),
    };
}
