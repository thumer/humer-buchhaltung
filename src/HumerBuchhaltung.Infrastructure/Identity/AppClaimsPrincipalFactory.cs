using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>Adds display name and admin flag to the session so that requests need no extra lookup.</summary>
internal sealed class AppClaimsPrincipalFactory(UserManager<AppUser> userManager, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AppClaimTypes.DisplayName, user.DisplayName));
        if (user.IsAdmin)
        {
            identity.AddClaim(new Claim(AppClaimTypes.IsAdmin, "true"));
        }

        return identity;
    }
}
