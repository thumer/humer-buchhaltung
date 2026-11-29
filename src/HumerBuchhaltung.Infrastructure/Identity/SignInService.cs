using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal sealed class SignInService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    TimeProvider time) : ISignInService
{
    public async Task<SignInOutcome> SignInAsync(string? email, string? password, bool rememberMe)
    {
        var user = string.IsNullOrWhiteSpace(email)
            ? null
            : await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            return new SignInOutcome(SignInStatus.Failed);
        }

        var result = await signIn.PasswordSignInAsync(user, password ?? string.Empty, rememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return new SignInOutcome(SignInStatus.LockedOut);
        }

        if (result.RequiresTwoFactor)
        {
            return new SignInOutcome(SignInStatus.CodeRequired);
        }

        if (!result.Succeeded)
        {
            return new SignInOutcome(SignInStatus.Failed);
        }

        // The password alone was enough. With a second factor set up, that only happens on a
        // device that presented it recently ("trusted device"); such a session counts as complete.
        if (user.TwoFactorEnabled)
        {
            await signIn.SignInWithClaimsAsync(user, rememberMe, [MultiFactorSession.Claim()]);
        }

        await RecordSignInAsync(user);
        return new SignInOutcome(user.TwoFactorEnabled ? SignInStatus.Done : SignInStatus.SetupRequired, ToCurrentUser(user));
    }

    public async Task<SignInOutcome> VerifyCodeAsync(string? code, bool useRecoveryCode, bool rememberMe, bool rememberDevice)
    {
        // Set by the password step and valid for a few minutes only.
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return new SignInOutcome(SignInStatus.Expired);
        }

        // Only blanks are removed: the hyphen is part of a recovery code.
        var typed = (code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var result = useRecoveryCode
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(typed.ToUpperInvariant())
            : await signIn.TwoFactorAuthenticatorSignInAsync(typed, rememberMe, rememberDevice);

        if (result.IsLockedOut)
        {
            return new SignInOutcome(SignInStatus.LockedOut);
        }

        if (!result.Succeeded)
        {
            return new SignInOutcome(SignInStatus.Failed);
        }

        // After a recovery code Identity always creates a short session. Issue it again so that
        // "stay signed in" is honoured and the session is marked as multi-factor in any case.
        if (useRecoveryCode)
        {
            await signIn.SignInWithClaimsAsync(user, rememberMe, [MultiFactorSession.Claim()]);
        }

        await RecordSignInAsync(user);
        return new SignInOutcome(SignInStatus.Done, ToCurrentUser(user));
    }

    public Task<string> CreatePasskeyChallengeAsync() => signIn.MakePasskeyRequestOptionsAsync(null);

    public async Task<SignInOutcome> SignInWithPasskeyAsync(string? credentialJson, bool rememberMe)
    {
        var assertion = await PasskeyCeremony.TryAsync(credentialJson, json => signIn.PerformPasskeyAssertionAsync(json));
        if (assertion is not { Succeeded: true })
        {
            return new SignInOutcome(SignInStatus.Failed);
        }

        var user = assertion.User;

        // The handler already insists on user verification; this guards the rule "a passkey
        // counts as two factors" against a changed configuration.
        if (!assertion.Passkey.IsUserVerified)
        {
            return new SignInOutcome(SignInStatus.Failed);
        }

        // A deactivated account stays closed. A lock after wrong passwords does not apply:
        // otherwise anyone could keep the owner out by typing wrong passwords.
        if (user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return new SignInOutcome(SignInStatus.Deactivated);
        }

        // Stores the new signature counter, which exposes a copied passkey.
        await users.AddOrUpdatePasskeyAsync(user, assertion.Passkey);
        await signIn.SignInWithClaimsAsync(user, rememberMe, [MultiFactorSession.Claim()]);
        await RecordSignInAsync(user);
        return new SignInOutcome(SignInStatus.Done, ToCurrentUser(user));
    }

    private async Task RecordSignInAsync(AppUser user)
    {
        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user);
    }

    private static CurrentUser ToCurrentUser(AppUser user) =>
        new(user.Id, user.Email ?? string.Empty, user.DisplayName, user.IsAdmin);
}
