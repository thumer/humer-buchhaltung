using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal sealed class SecondFactorService(UserManager<AppUser> users, SignInManager<AppUser> signIn) : ISecondFactorService
{
    /// <summary>The name the authenticator app shows next to the code.</summary>
    private const string Issuer = "Humer Buchhaltung";

    public async Task<SecondFactorSetupResult> GetSetupAsync(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return SecondFactorSetupResult.Failed(SecondFactorError.UnknownUser);
        }

        if (user.TwoFactorEnabled)
        {
            return SecondFactorSetupResult.Failed(SecondFactorError.AlreadySetUp);
        }

        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user) ?? string.Empty;
        }

        var account = Uri.EscapeDataString(user.Email ?? user.UserName ?? string.Empty);
        var issuer = Uri.EscapeDataString(Issuer);
        var uri = $"otpauth://totp/{issuer}:{account}?secret={key}&issuer={issuer}&digits=6";
        return new SecondFactorSetupResult(FormatKey(key), uri, null);
    }

    public async Task<EnableSecondFactorResult> EnableAsync(Guid userId, string? code)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return EnableSecondFactorResult.Failed(SecondFactorError.UnknownUser);
        }

        if (user.TwoFactorEnabled)
        {
            return EnableSecondFactorResult.Failed(SecondFactorError.AlreadySetUp);
        }

        var typed = (code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, typed);
        if (!valid)
        {
            return EnableSecondFactorResult.Failed(SecondFactorError.WrongCode);
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, IdentitySetup.RecoveryCodeCount) ?? [];

        // The second factor was just presented: upgrading the current session to a complete one,
        // keeping its lifetime, is the purpose of this step.
        await MultiFactorSession.ReissueAsync(signIn, user, secondFactorPresented: true);

        return new EnableSecondFactorResult([.. codes], null);
    }

    public async Task<int?> CountRecoveryCodesAsync(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : await users.CountRecoveryCodesAsync(user);
    }

    /// <summary>Groups the key in blocks of four so that it can be typed by hand.</summary>
    private static string FormatKey(string key) =>
        string.Join(' ', key.ToLowerInvariant().Chunk(4).Select(block => new string(block)));
}
