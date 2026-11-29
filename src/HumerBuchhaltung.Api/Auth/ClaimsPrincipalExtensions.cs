using System.Security.Claims;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;

namespace HumerBuchhaltung.Api.Auth;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>Reads the signed-in user from the session. Only call for authenticated requests.</summary>
    public static CurrentUser ToCurrentUser(this ClaimsPrincipal principal)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out var userId))
        {
            throw new InvalidOperationException("The session carries no user ID.");
        }

        return new CurrentUser(
            userId,
            principal.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            principal.FindFirstValue(AppClaimTypes.DisplayName) ?? string.Empty,
            principal.HasClaim(AppClaimTypes.IsAdmin, "true"));
    }

    /// <summary>
    /// The ID of the account the session was issued for, or null when it carries none. Reads the
    /// same claim the framework's user lookup reads; a value that is not an ID throws, as that lookup does.
    /// </summary>
    /// <remarks>
    /// For actions on the person's own account, always in the form
    /// <c>if (User.FindUserId() is not { } userId) { return 401; }</c>, answering with the same 401
    /// as for an account that no longer exists. Elsewhere <see cref="ToCurrentUser"/> applies: a
    /// session without the ID cannot pass the policies there, so its absence is a programming error.
    /// </remarks>
    public static Guid? FindUserId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? Guid.Parse(id) : null;

    public static bool HasPresentedSecondFactor(this ClaimsPrincipal principal) =>
        principal.HasClaim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor);

    public static SessionInfo ToSessionInfo(this ClaimsPrincipal principal, AppOptions options) =>
        SessionInfo.For(principal.ToCurrentUser(), principal.HasPresentedSecondFactor(), options);
}

internal static class HttpContextExtensions
{
    /// <summary>
    /// The address under which users reach the application, for links sent by e-mail. In
    /// production it is configured; the address of the current request is only a fallback for
    /// local development, because request headers can be forged.
    /// </summary>
    public static Uri PublicBaseUrl(this HttpContext context, AppOptions options) =>
        new(string.IsNullOrWhiteSpace(options.PublicUrl)
            ? $"{context.Request.Scheme}://{context.Request.Host}"
            : options.PublicUrl);
}
