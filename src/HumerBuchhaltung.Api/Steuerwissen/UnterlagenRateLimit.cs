using System.Threading.RateLimiting;
using HumerBuchhaltung.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HumerBuchhaltung.Api.Steuerwissen;

/// <summary>
/// Bounds per person how often Unterlagen are uploaded, replaced or prepared again: each of these sends their text to the
/// service for vectors, which costs. Counted per signed-in account in windows of ten minutes, over the general Unterlagen and
/// those of every Mandant together – as <c>AssistentRateLimit</c>, a filter after the access check, with the person known.
/// </summary>
internal sealed class UnterlagenRateLimit : IDisposable
{
    public static readonly TimeSpan Fenster = TimeSpan.FromMinutes(10);

    private readonly PartitionedRateLimiter<Guid> _limiter;

    public UnterlagenRateLimit(int jeFenster)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jeFenster);
        _limiter = PartitionedRateLimiter.Create<Guid, Guid>(person => RateLimitPartition.GetFixedWindowLimiter(
            person,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = jeFenster, Window = Fenster }));
    }

    /// <summary>Whether this person may upload or prepare one more now.</summary>
    public bool Erlaubt(Guid person)
    {
        using var lease = _limiter.AttemptAcquire(person);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>Answers 429 with a calm sentence when the person has uploaded or prepared as many as ten minutes allow.</summary>
internal sealed class UnterlagenRateLimitFilter(UnterlagenRateLimit limit) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.User.FindUserId() is { } person && !limit.Erlaubt(person))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Zu viele Unterlagen",
                Detail = "In kurzer Zeit wurden viele Unterlagen hochgeladen oder vorbereitet. Bitte etwa zehn Minuten warten und es dann noch einmal versuchen.",
            })
            { StatusCode = StatusCodes.Status429TooManyRequests };
            return;
        }

        await next();
    }
}

internal static class UnterlagenRateLimitSetup
{
    public static IServiceCollection AddUnterlagenRateLimit(this IServiceCollection services, int jeZehnMinuten) =>
        services.AddSingleton(new UnterlagenRateLimit(jeZehnMinuten));
}
