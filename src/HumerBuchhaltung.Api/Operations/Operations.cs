using System.Diagnostics;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Operations;

internal static class RequestLimits
{
    /// <summary>Enough for every JSON request the application knows.</summary>
    public const long DefaultBodyBytes = 1 * 1024 * 1024;

    /// <summary>A seed file with several Mandanten and all their master data.</summary>
    public const long ImportBodyBytes = 5 * 1024 * 1024;
}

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
    /// The answer of a controller to a request it cannot read, the same as a minimal-API endpoint
    /// gives: a body that is not the expected JSON is a validation problem with the parser's
    /// finding under its JSON path (the keys starting with <c>$</c>); a missing body or an
    /// unreadable route or query value is a plain 400 problem. Nothing in the application
    /// validates through model state, so these errors are only ever about the form of a request.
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

internal static class WebAppFiles
{
    private static readonly TimeSpan OneYear = TimeSpan.FromDays(365);

    /// <summary>
    /// Files under /assets carry a hash of their content in the name and never change, so
    /// browsers may keep them. The page itself is always asked for again; that is how a new
    /// version reaches everyone at the next visit.
    /// </summary>
    public static StaticFileOptions Options { get; } = new()
    {
        OnPrepareResponse = context =>
        {
            var isHashedAsset = context.Context.Request.Path.StartsWithSegments("/assets");
            context.Context.Response.Headers.CacheControl = isHashedAsset
                ? $"public, max-age={(int)OneYear.TotalSeconds}, immutable"
                : "no-cache";
        },
    };
}

internal static class Telemetry
{
    private const string ConnectionStringName = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Sends requests, failures and timings to Application Insights when it is configured
    /// (in Azure). Recorded are paths, status codes and durations; no request or response
    /// bodies, no addresses, no signed-in names. Paths contain IDs only. The application
    /// signs in with its managed identity; the service accepts no keys.
    /// </summary>
    public static IServiceCollection AddTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration[ConnectionStringName];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return services;
        }

        services.AddOpenTelemetry().UseAzureMonitor(monitor =>
        {
            monitor.ConnectionString = connectionString;
            monitor.Credential = new DefaultAzureCredential();

            // The live view keeps an extra connection open and shows single requests as they
            // happen; nothing here needs that.
            monitor.EnableLiveMetrics = false;
        });
        return services;
    }
}
