using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal sealed partial class PasswordLinkService(
    UserManager<AppUser> users,
    AccountMailer mailer,
    TimeProvider time,
    ILogger<PasswordLinkService> logger) : IPasswordLinkService
{
    /// <remarks>
    /// An account with a second address shows two entries; that much the answer gives away, as
    /// the price of the hint (decision of 29.11.2026).
    /// </remarks>
    public async Task<IReadOnlyList<string>> GetMaskedRecipientsAsync(string? email)
    {
        var typed = email?.Trim() ?? string.Empty;
        var user = typed.Length == 0 ? null : await users.FindByEmailAsync(typed);
        if (user?.Email is null || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return [UserRules.MaskEmail(typed)];
        }

        return user.SecondEmail is null
            ? [UserRules.MaskEmail(user.Email)]
            : [UserRules.MaskEmail(user.Email), UserRules.MaskEmail(user.SecondEmail)];
    }

    public async Task RequestAsync(string? email, string? sendTo, Uri baseUrl, CancellationToken cancellationToken)
    {
        // The outcome is the same whether or not the address is known.
        var user = string.IsNullOrWhiteSpace(email)
            ? null
            : await users.FindByEmailAsync(email.Trim());
        if (user?.Email is null || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return;
        }

        var recipient = UserRules.PasswordLinkRecipient(sendTo, user.Email, user.SecondEmail);
        if (recipient is null)
        {
            return;
        }

        try
        {
            await mailer.SendPasswordLinkAsync(user, baseUrl, cancellationToken, recipient);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A failure must not change the answer, or it would reveal that the address exists.
            EmailFailed(logger, exception);
        }
    }

    public async Task<SetPasswordResult> SetPasswordAsync(
        string? email,
        string? token,
        string? newPassword,
        bool resetSecondFactor,
        CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(email)
            ? null
            : await users.FindByEmailAsync(email.Trim());
        if (user is null || string.IsNullOrEmpty(token) || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return SetPasswordResult.Failed(SetPasswordError.InvalidLink);
        }

        var result = await users.ResetPasswordAsync(user, token, newPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                return SetPasswordResult.Failed(SetPasswordError.InvalidLink);
            }

            return SetPasswordResult.Failed(SetPasswordError.PasswordRejected, PasswordProblems.From(result));
        }

        // Following the link proved control of the mailbox; earlier failed attempts no longer count.
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await users.ResetAccessFailedCountAsync(user);
        await users.SetLockoutEndDateAsync(user, null);

        // The second factor stays unless the person asks for it to go, too: the way back in after
        // losing the phone. It means that the mailbox alone opens the account (decision of 29.11.2026).
        if (resetSecondFactor && await SecondFactorReset.HasSecondFactorAsync(users, user))
        {
            await SecondFactorReset.ApplyAsync(users, user);
            SecondFactorResetByLink(logger, user.Id);
            try
            {
                await mailer.SendSecondFactorResetNoticeAsync(user, byAdministrator: false, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The reset happened; a failing e-mail service must not turn the answer into an error.
                ResetNoticeFailed(logger, user.Id, exception);
            }
        }

        return SetPasswordResult.Done;
    }

    // The method names are the event names in the log; they stay as they were in the endpoints.
    [LoggerMessage(Level = LogLevel.Error, Message = "The e-mail with the password link could not be sent.")]
    private static partial void EmailFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: second factor reset through the password link.")]
    private static partial void SecondFactorResetByLink(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The notice about the reset second factor could not be sent to user {UserId}.")]
    private static partial void ResetNoticeFailed(ILogger logger, Guid userId, Exception exception);
}
