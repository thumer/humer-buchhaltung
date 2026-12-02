using System.Threading.RateLimiting;
using HumerBuchhaltung.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HumerBuchhaltung.Api.Pruefung;

/// <summary>
/// Bounds the reviews by the language model per person: each one sends up to 150 Buchungen to a paid service outside and may
/// take minutes. Counts per signed-in account over all Mandanten and scopes, in a sliding window of ten minutes, so that a
/// burst at the turn of a window does not double it.
/// </summary>
/// <remarks>
/// A filter on the action for the same reason as <see cref="Assistent.AssistentRateLimit"/>: the rate-limiting middleware runs
/// before the sign-in is known and could only count per address. It runs after the access check of the Mandant, so a refused
/// access (404) uses up nothing.
/// </remarks>
internal sealed class PruefDurchsichtRateLimit : IDisposable
{
    /// <summary>The window the reviews of a person are counted in.</summary>
    public static readonly TimeSpan Fenster = TimeSpan.FromMinutes(10);

    private readonly PartitionedRateLimiter<Guid> _limiter;

    public PruefDurchsichtRateLimit(int durchsichtenJeFenster)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durchsichtenJeFenster);
        _limiter = PartitionedRateLimiter.Create<Guid, Guid>(person => RateLimitPartition.GetSlidingWindowLimiter(
            person,
            _ => new SlidingWindowRateLimiterOptions { PermitLimit = durchsichtenJeFenster, Window = Fenster, SegmentsPerWindow = 10 }));
    }

    /// <summary>Whether this person may start one more review now.</summary>
    public bool Erlaubt(Guid person)
    {
        using var lease = _limiter.AttemptAcquire(person);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>Answers 429 with a calm sentence when the person has started as many reviews as ten minutes allow.</summary>
internal sealed class PruefDurchsichtRateLimitFilter(PruefDurchsichtRateLimit limit) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.User.FindUserId() is { } person && !limit.Erlaubt(person))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Zu viele Durchsichten",
                Detail = "Zu viele Durchsichten durch die KI in kurzer Zeit. Bitte in zehn Minuten noch einmal versuchen; die letzte Durchsicht bleibt bis dahin stehen.",
            })
            { StatusCode = StatusCodes.Status429TooManyRequests };
            return;
        }

        await next();
    }
}

internal static class PruefDurchsichtRateLimitSetup
{
    public static IServiceCollection AddPruefDurchsichtRateLimit(this IServiceCollection services, int durchsichtenJeFenster) =>
        services.AddSingleton(new PruefDurchsichtRateLimit(durchsichtenJeFenster));
}
