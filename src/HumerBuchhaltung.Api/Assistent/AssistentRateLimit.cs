using System.Security.Claims;
using System.Threading.RateLimiting;

namespace HumerBuchhaltung.Api.Assistent;

/// <summary>
/// Bounds the questions to the Assistent per person: each one goes to a paid service outside. Counts per signed-in account
/// (not per address, so that two people at one router do not share it) in windows of one minute.
/// </summary>
internal static class AssistentRateLimit
{
    public const string Policy = "assistent";

    public static IServiceCollection AddAssistentRateLimit(this IServiceCollection services, int fragenJeMinute) =>
        services.AddRateLimiter(limiter => limiter.AddPolicy(Policy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = fragenJeMinute,
                    Window = TimeSpan.FromMinutes(1),
                })));
}
