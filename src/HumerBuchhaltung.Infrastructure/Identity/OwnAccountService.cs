using System.Buffers.Text;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal sealed partial class OwnAccountService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    AccountMailer mailer,
    IOptions<AppOptions> options,
    ILogger<OwnAccountService> logger) : IOwnAccountService
{
    public async Task<IReadOnlyList<PasskeyInfo>?> ListPasskeysAsync(Guid userId)
    {
        var user = await FindAsync(userId);
        return user is null
            ? null
            : [.. (await users.GetPasskeysAsync(user)).OrderBy(passkey => passkey.CreatedAt).Select(ToInfo)];
    }

    public async Task<PasskeyOptionsResult> BeginAddPasskeyAsync(Guid userId, string? password)
    {
        var user = await FindAsync(userId);
        if (user is null)
        {
            return PasskeyOptionsResult.Failed(OwnAccountError.UnknownUser);
        }

        // Without the password, anyone at an unlocked computer could add their own passkey
        // and keep access for good.
        var check = await signIn.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return PasskeyOptionsResult.Failed(OwnAccountError.LockedOut);
        }

        if (!check.Succeeded)
        {
            return PasskeyOptionsResult.Failed(OwnAccountError.WrongPassword);
        }

        if ((await users.GetPasskeysAsync(user)).Count >= PasskeyRules.MaxPasskeysPerUser)
        {
            return PasskeyOptionsResult.Failed(OwnAccountError.TooManyPasskeys);
        }

        var json = await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
        {
            Id = user.Id.ToString(),
            Name = user.Email ?? user.UserName ?? string.Empty,
            DisplayName = user.DisplayName,
        });
        return new PasskeyOptionsResult(json, null);
    }

    public async Task<AddPasskeyResult> AddPasskeyAsync(Guid userId, string? credentialJson, string? name, CancellationToken cancellationToken)
    {
        var user = await FindAsync(userId);
        if (user is null)
        {
            return AddPasskeyResult.Failed(OwnAccountError.UnknownUser);
        }

        var attestation = await PasskeyCeremony.TryAsync(credentialJson, json => signIn.PerformPasskeyAttestationAsync(json));

        // The challenge was issued for exactly one user; a passkey for anyone else is refused.
        if (attestation is not { Succeeded: true } || attestation.UserEntity.Id != user.Id.ToString())
        {
            return AddPasskeyResult.Failed(OwnAccountError.PasskeyRejected);
        }

        var passkey = attestation.Passkey;
        passkey.Name = PasskeyRules.NormalizeName(name);

        var result = await users.AddOrUpdatePasskeyAsync(user, passkey);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"The passkey could not be stored: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }

        try
        {
            await mailer.SendPasskeyAddedNoticeAsync(user, passkey.Name, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The passkey exists; a failing e-mail service must not undo that.
            NoticeFailed(logger, user.Id, exception);
        }

        return new AddPasskeyResult(ToInfo(passkey), null);
    }

    public async Task<OwnAccountError?> RemovePasskeyAsync(Guid userId, string id)
    {
        var user = await FindAsync(userId);
        if (user is null)
        {
            return OwnAccountError.UnknownUser;
        }

        // Looked up within the signed-in user's passkeys only: nobody removes someone else's.
        if (!Base64Url.IsValid(id) || await users.GetPasskeyAsync(user, Base64Url.DecodeFromChars(id)) is not { } passkey)
        {
            return OwnAccountError.PasskeyNotFound;
        }

        await users.RemovePasskeyAsync(user, passkey.CredentialId);
        return null;
    }

    public async Task<SecondEmailResult> GetSecondEmailAsync(Guid userId) =>
        await FindAsync(userId) is { } user
            ? new SecondEmailResult(user.SecondEmail, null)
            : SecondEmailResult.Failed(OwnAccountError.UnknownUser);

    public async Task<SecondEmailResult> SetSecondEmailAsync(Guid userId, string? email, string? password, CancellationToken cancellationToken)
    {
        var user = await FindAsync(userId);
        if (user is null)
        {
            return SecondEmailResult.Failed(OwnAccountError.UnknownUser);
        }

        // The address is checked before the password, so that a typing error in it costs no attempt.
        var remove = string.IsNullOrWhiteSpace(email);
        var normalized = remove ? null : UserRules.NormalizeEmail(email);
        if (!remove && normalized is null)
        {
            return SecondEmailResult.Failed(OwnAccountError.InvalidEmail);
        }

        if (UserRules.SameEmail(normalized, user.Email))
        {
            return SecondEmailResult.Failed(OwnAccountError.SameAsAccountEmail);
        }

        // Without the password, anyone at an unlocked computer could enter their own address
        // and take the account over with a password link.
        var check = await signIn.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return SecondEmailResult.Failed(OwnAccountError.LockedOut);
        }

        if (!check.Succeeded)
        {
            return SecondEmailResult.Failed(OwnAccountError.WrongPassword);
        }

        if (UserRules.SameEmail(normalized, user.SecondEmail) || (normalized is null && user.SecondEmail is null))
        {
            return new SecondEmailResult(user.SecondEmail, null);
        }

        user.SecondEmail = normalized;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"The user could not be saved: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }

        SecondEmailChanged(logger, user.Id, normalized is not null);
        try
        {
            await mailer.SendSecondEmailChangedNoticeAsync(user, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change happened; a failing e-mail service must not turn the answer into an error.
            NoticeFailed(logger, user.Id, exception);
        }

        return new SecondEmailResult(user.SecondEmail, null);
    }

    public async Task<ChangePasswordResult> ChangePasswordAsync(Guid userId, string? currentPassword, string? newPassword, CancellationToken cancellationToken)
    {
        var user = await FindAsync(userId);
        if (user is null)
        {
            return ChangePasswordResult.Failed(OwnAccountError.UnknownUser);
        }

        // Everyone in the demo is the same fictitious person, whose password is written into the
        // demo itself; changing it would lock every visitor out of the confirmations.
        if (options.Value.Mode == OperatingMode.Demo)
        {
            return ChangePasswordResult.Failed(OwnAccountError.NotAllowedInDemoMode);
        }

        // Counts as a failed sign-in, so that the current password cannot be guessed here.
        var check = await signIn.CheckPasswordSignInAsync(user, currentPassword ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return ChangePasswordResult.Failed(OwnAccountError.LockedOut);
        }

        if (!check.Succeeded)
        {
            return ChangePasswordResult.Failed(OwnAccountError.WrongPassword);
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return ChangePasswordResult.Failed(OwnAccountError.SamePassword);
        }

        var result = await users.ChangePasswordAsync(user, currentPassword!, newPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            return ChangePasswordResult.Failed(OwnAccountError.PasswordRejected, PasswordProblems.From(result));
        }

        // The new password ends every session of this user at its next check. This one goes on:
        // it is issued anew, as complete as it was and for as long as it was meant to last.
        await MultiFactorSession.ReissueAsync(signIn, user, secondFactorPresented: false);

        PasswordChanged(logger, user.Id);
        try
        {
            await mailer.SendPasswordChangedNoticeAsync(user, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change happened; a failing e-mail service must not turn the answer into an error.
            NoticeFailed(logger, user.Id, exception);
        }

        return ChangePasswordResult.Done;
    }

    private Task<AppUser?> FindAsync(Guid userId) => users.FindByIdAsync(userId.ToString());

    private static PasskeyInfo ToInfo(UserPasskeyInfo passkey) =>
        new(Base64Url.EncodeToString(passkey.CredentialId), passkey.Name ?? PasskeyRules.DefaultName, passkey.CreatedAt);

    // The method names are the event names in the log; they stay as they were in the endpoints.
    [LoggerMessage(Level = LogLevel.Error, Message = "A notice about a change of the account could not be sent to user {UserId}.")]
    private static partial void NoticeFailed(ILogger logger, Guid userId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} changed the own password.")]
    private static partial void PasswordChanged(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: second e-mail address changed (now set: {IsSet}).")]
    private static partial void SecondEmailChanged(ILogger logger, Guid userId, bool isSet);
}
