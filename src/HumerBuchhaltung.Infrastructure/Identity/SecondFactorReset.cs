using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Removes everything a lost phone may carry: the authenticator app, the recovery codes and
/// the passkeys. At the next sign-in the person sets up a second factor anew.
/// </summary>
internal static class SecondFactorReset
{
    /// <summary>Whether there is anything to reset.</summary>
    public static async Task<bool> HasSecondFactorAsync(UserManager<AppUser> users, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(user);
        return user.TwoFactorEnabled || (await users.GetPasskeysAsync(user)).Count > 0;
    }

    public static async Task ApplyAsync(UserManager<AppUser> users, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(user);

        // Each of these calls also renews the security stamp, which ends the user's sessions
        // and the trust in devices that skipped the code.
        await SaveAsync(users.SetTwoFactorEnabledAsync(user, false));
        await SaveAsync(users.ResetAuthenticatorKeyAsync(user));
        await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);

        // A passkey signs in without password and code. A lost phone may carry one, so they go too.
        foreach (var passkey in await users.GetPasskeysAsync(user))
        {
            await SaveAsync(users.RemovePasskeyAsync(user, passkey.CredentialId));
        }
    }

    private static async Task SaveAsync(Task<IdentityResult> operation)
    {
        var result = await operation;
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"The user could not be saved: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }
}
