using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;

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
}
