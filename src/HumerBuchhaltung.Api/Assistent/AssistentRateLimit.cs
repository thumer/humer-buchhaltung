using System.Threading.RateLimiting;
using HumerBuchhaltung.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HumerBuchhaltung.Api.Assistent;

/// <summary>
/// Bounds the questions to the Assistent per person: each one goes to a paid service outside. Counts per signed-in account
/// in windows of one minute, so two people behind the same address (the App Service front end, one router at home) do not
/// share it.
/// </summary>
/// <remarks>
/// A filter on the action, not a policy of the rate-limiting middleware: that middleware runs before the sign-in is known
/// (its order is set for <c>AuthRateLimit</c>, which counts the steps of the sign-in per address and must stay so), so a
/// policy could only count per address. The filter runs after the access check of the Mandant, with the person known.
/// </remarks>
internal sealed class AssistentRateLimit : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter;

    public AssistentRateLimit(int fragenJeMinute)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fragenJeMinute);
        _limiter = PartitionedRateLimiter.Create<Guid, Guid>(person => RateLimitPartition.GetFixedWindowLimiter(
            person,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = fragenJeMinute, Window = TimeSpan.FromMinutes(1) }));
    }

    /// <summary>Whether this person may ask one more question now.</summary>
    public bool Erlaubt(Guid person)
    {
        using var lease = _limiter.AttemptAcquire(person);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>Answers 429 with a calm sentence when the person has asked as many questions as a minute allows.</summary>
internal sealed class AssistentRateLimitFilter(AssistentRateLimit limit) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.User.FindUserId() is { } person && !limit.Erlaubt(person))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Zu viele Fragen",
                Detail = "Zu viele Fragen in kurzer Zeit. Bitte eine Minute warten; die Frage bleibt im Feld.",
            })
            { StatusCode = StatusCodes.Status429TooManyRequests };
            return;
        }

        await next();
    }
}

internal static class AssistentRateLimitSetup
{
    public static IServiceCollection AddAssistentRateLimit(this IServiceCollection services, int fragenJeMinute) =>
        services.AddSingleton(new AssistentRateLimit(fragenJeMinute));
}
