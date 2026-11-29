using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Operations;

internal static class ErrorResponses
{
    /// <summary>
    /// Every error answer gets a number that also appears in the log, so that a reported problem
    /// can be found. Unexpected errors say nothing technical: no exception text leaves the server.
    /// </summary>
    public static void Customize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

        if (problem.Status >= StatusCodes.Status500InternalServerError)
        {
            problem.Title = "Unerwarteter Fehler";
            problem.Detail = "Das hat nicht funktioniert. Bitte später erneut versuchen.";
        }
        else if (problem.Detail is null)
        {
            problem.Title = problem.Status switch
            {
                StatusCodes.Status401Unauthorized => "Nicht angemeldet",
                StatusCodes.Status403Forbidden => "Keine Berechtigung",
                StatusCodes.Status404NotFound => "Nicht gefunden",
                StatusCodes.Status405MethodNotAllowed => "Anfrage nicht möglich",
                StatusCodes.Status413PayloadTooLarge => "Zu groß",
                StatusCodes.Status415UnsupportedMediaType => "Format nicht unterstützt",
                StatusCodes.Status429TooManyRequests => "Zu viele Anfragen",
                _ => problem.Title,
            };
        }
    }

    /// <summary>
    /// The answer to a request that cannot be read. A body that is not the expected JSON is a
    /// validation problem with the parser's finding under its JSON path (the keys starting with
    /// <c>$</c>), so that the caller learns where the JSON breaks; a missing body or an unreadable
    /// route or query value is a plain 400 problem. Model state is never validated
    /// (<see cref="ControllerSetup"/>), so these errors are only ever about the form of a request.
    /// </summary>
    public static IActionResult InvalidRequest(ActionContext context)
    {
        var jsonErrors = context.ModelState
            .Where(entry => entry.Key.StartsWith('$') && entry.Value is { Errors.Count: > 0 })
            .ToDictionary(entry => entry.Key, entry => entry.Value!.Errors.Select(error => error.ErrorMessage).ToArray());

        return new HttpResultAction(jsonErrors.Count > 0
            ? TypedResults.ValidationProblem(jsonErrors)
            : TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest));
    }
}
