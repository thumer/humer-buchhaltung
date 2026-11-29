using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>Issuing the session cookie of a person who presented a second factor.</summary>
internal static class MultiFactorSession
{
    /// <summary>Marks a session as complete; only such sessions are served data.</summary>
    public static Claim Claim() => new(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor);

    /// <summary>
    /// Issues the session of the current request anew, for as long as it was meant to last: after a
    /// new password ended every session, or after the second factor was just set up.
    /// </summary>
    /// <param name="signIn">Holds the current request; the cookie it reads and writes belongs to it.</param>
    /// <param name="user">Must be the user the current request is signed in as.</param>
    /// <param name="secondFactorPresented">
    /// True when the second factor was presented in this very request, which makes the session
    /// complete. Otherwise the session stays as complete as it was.
    /// </param>
    /// <exception cref="InvalidOperationException">The current request is not signed in as <paramref name="user"/>.</exception>
    public static async Task ReissueAsync(SignInManager<AppUser> signIn, AppUser user, bool secondFactorPresented)
    {
        // Re-issuing hands out a session for the given user. Called for anyone but the person of
        // the current request, it would sign that request in as someone else.
        var current = signIn.Context.User;
        if (signIn.UserManager.GetUserId(current) != user.Id.ToString())
        {
            throw new InvalidOperationException("Only the session of the signed-in user can be issued anew.");
        }

        var complete = secondFactorPresented || current.HasClaim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor);
        var session = await signIn.Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var persistent = session.Properties?.IsPersistent ?? false;
        await signIn.SignInWithClaimsAsync(user, persistent, complete ? [Claim()] : []);
    }
}
