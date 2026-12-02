using System.Globalization;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Anlagen;

/// <summary>Turns the outcome of the asset register into the answer, with German sentences.</summary>
internal static class AnlagenverzeichnisAnswers
{
    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(AnlagenverzeichnisResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            AnlagenverzeichnisFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(Message).Distinct().ToArray())),
            AnlagenverzeichnisFailure.StaleVersion => Problem(
                StatusCodes.Status409Conflict,
                "Inzwischen geändert",
                "Dieses Wirtschaftsgut wurde inzwischen geändert. Bitte neu laden und die Änderung noch einmal machen."),
            AnlagenverzeichnisFailure.YearClosed => Problem(
                StatusCodes.Status409Conflict,
                "Jahr abgeschlossen",
                $"Das würde das Anlagenverzeichnis {Jahre(result.Jahre)} ändern, und dieses Jahr ist abgeschlossen. Was abgeschlossen ist, bleibt stehen; eine Korrektur ist ein eigener Vorgang im offenen Jahr."),
            AnlagenverzeichnisFailure.NoRegelwerk => Problem(
                StatusCodes.Status422UnprocessableEntity,
                "Kein Regelwerk",
                $"Für {Jahre(result.Jahre)} gibt es noch kein Regelwerk. Die Abschreibung wird gerechnet, sobald die Regeln für dieses Jahr feststehen."),
            AnlagenverzeichnisFailure.AlreadyDisposed => Problem(
                StatusCodes.Status409Conflict,
                "Schon ausgeschieden",
                "Für dieses Wirtschaftsgut ist schon ein Abgang erfasst. Zum Ändern zuerst den Abgang zurücknehmen."),
            AnlagenverzeichnisFailure.NotDisposed => Problem(
                StatusCodes.Status409Conflict,
                "Kein Abgang",
                "Für dieses Wirtschaftsgut ist kein Abgang erfasst."),
            AnlagenverzeichnisFailure.InUse => Problem(
                StatusCodes.Status409Conflict,
                "Wird noch verwendet",
                "Dieses Wirtschaftsgut wird an anderer Stelle noch verwendet und kann deshalb nicht gelöscht werden."),
            _ => StammdatenAnswers.NotFound(),
        };
    }

    /// <summary>The year asked for is missing or outside what the application keeps.</summary>
    public static ValidationProblem InvalidJahr() => InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");

    /// <summary>The German sentence for a field of a Wirtschaftsgut or an Abgang; the general one where nothing more precise fits.</summary>
    public static string Message(FieldError error) => (error.Field, error.Code) switch
    {
        ("anschaffungskosten", FieldErrorCode.OutOfRange) => "Bitte die Anschaffungskosten netto angeben, mehr als 0 €.",
        ("nutzungsdauerJahre", FieldErrorCode.OutOfRange) => "Die Nutzungsdauer liegt zwischen 1 und 100 Jahren.",
        ("anschaffungsdatum", FieldErrorCode.Inconsistent) => "Die Anschaffung liegt nach der Inbetriebnahme. Bitte beide Tage prüfen.",
        ("uebernahme.stichtag", FieldErrorCode.InvalidValue) => "Übernommen wird immer zum 31.12. eines Jahres; für diese Bücher zum 31.12.2025.",
        ("uebernahme.stichtag", FieldErrorCode.Inconsistent) => "Am Stichtag muss das Wirtschaftsgut schon in Betrieb gewesen sein.",
        ("uebernahme.buchwert", FieldErrorCode.OutOfRange) => "Der Buchwert liegt zwischen 0 € und den Anschaffungskosten.",
        ("abgang", FieldErrorCode.Inconsistent) => "Das Wirtschaftsgut ist vor diesen Tagen ausgeschieden. Bitte zuerst den Abgang zurücknehmen.",
        ("datum", FieldErrorCode.Inconsistent) => "Ein Abgang liegt nach der Inbetriebnahme und nach dem Stichtag einer Übernahme.",
        ("erloes", FieldErrorCode.OutOfRange) => "Der Erlös kann nicht negativ sein. Ohne Erlös das Feld leer lassen.",
        ("version", FieldErrorCode.Required) => "Die Version, auf der die Änderung beruht, fehlt.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Problem(int status, string title, string detail) =>
        TypedResults.Problem(statusCode: status, title: title, detail: detail);

    private static string Jahre(IReadOnlyList<int> jahre)
    {
        var text = jahre.Select(jahr => jahr.ToString(CultureInfo.InvariantCulture)).ToList();
        return text.Count <= 1 ? string.Concat(text) : $"{string.Join(", ", text[..^1])} und {text[^1]}";
    }
}
