using System.Threading.RateLimiting;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>Slows down guessing of passwords and codes and flooding of the mailbox with password links.</summary>
internal static class AuthRateLimit
{
    /// <summary>The policy for every request that checks a password, a code or sends a link.</summary>
    public const string Policy = "auth";

    /// <summary>Counts requests per caller address in windows of one minute.</summary>
    public static IServiceCollection AddAuthRateLimit(this IServiceCollection services, int requestsPerMinute) =>
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(Policy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = requestsPerMinute,
                        Window = TimeSpan.FromMinutes(1),
                    }));
        });
}
