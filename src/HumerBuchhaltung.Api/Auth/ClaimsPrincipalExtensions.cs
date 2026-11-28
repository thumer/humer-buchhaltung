using System.Security.Claims;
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

    public static bool HasPresentedSecondFactor(this ClaimsPrincipal principal) =>
        principal.HasClaim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor);

    public static SessionInfo ToSessionInfo(this ClaimsPrincipal principal) =>
        new(principal.ToCurrentUser(), principal.HasPresentedSecondFactor());
}
