using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal sealed partial class UserAdministrationService(
    UserManager<AppUser> users,
    AppDbContext context,
    AccountMailer mailer,
    TimeProvider time,
    ILogger<UserAdministrationService> logger) : IUserAdministrationService
{
    public async Task<bool> IsActiveAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is { IsAdmin: true } && !user.IsDeactivatedAt(time.GetUtcNow());
    }

    public async Task<IReadOnlyList<UserSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await users.Users
            .AsNoTracking()
            .OrderBy(user => user.DisplayName)
            .ThenBy(user => user.Email)
            .ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        return [.. all.Select(user => ToSummary(user, now))];
    }

    public async Task<UserAdminResult> InviteAsync(NewUser user, Uri baseUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        var email = UserRules.NormalizeEmail(user.Email);
        if (email is null)
        {
            return UserAdminResult.Failed(UserAdminError.InvalidEmail);
        }

        var displayName = UserRules.NormalizeDisplayName(user.DisplayName);
        if (displayName is null)
        {
            return UserAdminResult.Failed(UserAdminError.InvalidDisplayName);
        }

        if (await users.FindByEmailAsync(email) is not null)
        {
            return UserAdminResult.Failed(UserAdminError.EmailInUse);
        }

        var created = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            DisplayName = displayName,
            IsAdmin = user.IsAdmin,
            CreatedAt = time.GetUtcNow(),
        };
        var result = await users.CreateAsync(created);
        if (!result.Succeeded)
        {
            var codes = result.Errors.Select(error => error.Code).ToArray();
            if (codes.Any(code => code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
            {
                return UserAdminResult.Failed(UserAdminError.EmailInUse);
            }

            if (codes.Any(code => code is nameof(IdentityErrorDescriber.InvalidEmail) or nameof(IdentityErrorDescriber.InvalidUserName)))
            {
                return UserAdminResult.Failed(UserAdminError.InvalidEmail);
            }

            throw new InvalidOperationException($"The user could not be created: {string.Join(", ", codes)}");
        }

        LogInvited(logger, created.Id, created.IsAdmin);
        var sent = await TrySendAsync(created.Id, () => mailer.SendInvitationAsync(created, baseUrl, cancellationToken));
        return Done(created, sent);
    }

    public async Task<UserAdminResult> UpdateAsync(Guid id, UserChange change, Guid actingUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        var displayName = UserRules.NormalizeDisplayName(change.DisplayName);
        if (displayName is null)
        {
            return UserAdminResult.Failed(UserAdminError.InvalidDisplayName);
        }

        // Nobody removes their own administrator right: there would be no way back without another administrator.
        if (id == actingUserId && user.IsAdmin && !change.IsAdmin)
        {
            return UserAdminResult.Failed(UserAdminError.OwnAccount);
        }

        var adminChanged = user.IsAdmin != change.IsAdmin;
        user.DisplayName = displayName;
        user.IsAdmin = change.IsAdmin;
        await SaveAsync(users.UpdateAsync(user));
        if (adminChanged)
        {
            LogAdminChanged(logger, user.Id, user.IsAdmin, actingUserId);
        }

        return Done(user);
    }

    public async Task<UserAdminResult> DeactivateAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken)
    {
        if (id == actingUserId)
        {
            return UserAdminResult.Failed(UserAdminError.OwnAccount);
        }

        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        await SaveAsync(users.SetLockoutEnabledAsync(user, true));
        await SaveAsync(users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue));

        // Ends the sessions of this user at their next check against the database.
        await SaveAsync(users.UpdateSecurityStampAsync(user));
        LogDeactivated(logger, user.Id, actingUserId);
        return Done(user);
    }

    public async Task<UserAdminResult> ActivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        await SaveAsync(users.SetLockoutEndDateAsync(user, null));
        await SaveAsync(users.ResetAccessFailedCountAsync(user));
        LogActivated(logger, user.Id);
        return Done(user);
    }

    public async Task<UserAdminResult> SendPasswordLinkAsync(Guid id, Uri baseUrl, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        if (user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return UserAdminResult.Failed(UserAdminError.Deactivated);
        }

        var sent = await TrySendAsync(user.Id, () => user.PasswordHash is null
            ? mailer.SendInvitationAsync(user, baseUrl, cancellationToken)
            : mailer.SendPasswordLinkAsync(user, baseUrl, cancellationToken));
        return Done(user, sent);
    }

    public async Task<UserAdminResult> ResetSecondFactorAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken)
    {
        // Otherwise someone at an administrator's unlocked computer could replace that
        // administrator's authenticator app. A second administrator has to do it.
        if (id == actingUserId)
        {
            return UserAdminResult.Failed(UserAdminError.OwnAccount);
        }

        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        await SecondFactorReset.ApplyAsync(users, user);
        LogSecondFactorReset(logger, user.Id, actingUserId);

        var sent = await TrySendAsync(user.Id, () => mailer.SendSecondFactorResetNoticeAsync(user, byAdministrator: true, cancellationToken));
        return Done(user, sent);
    }

    public async Task<UserAdminResult> WithdrawInvitationAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken)
    {
        if (id == actingUserId)
        {
            return UserAdminResult.Failed(UserAdminError.OwnAccount);
        }

        var user = await users.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return UserAdminResult.Failed(UserAdminError.NotFound);
        }

        // Only what nobody ever used may disappear. An account someone worked with stays, so that
        // everything recorded under it keeps its author; such an account is deactivated instead.
        if (!NeverUsed(user))
        {
            return UserAdminResult.Failed(UserAdminError.AlreadyUsed);
        }

        // The assignments to Mandanten go with the account, in the same step and visible in the change log.
        // The filter by Mandant is lifted on purpose, limited to this one user.
        var assignments = await context.MandantAccess.IgnoreQueryFilters()
            .Where(access => access.UserId == id)
            .ToListAsync(cancellationToken);
        context.RemoveRange(assignments);

        var summary = Done(user);
        await SaveAsync(users.DeleteAsync(user));
        LogInvitationWithdrawn(logger, id, actingUserId);
        return summary;
    }

    /// <summary>No password was ever set and nobody ever signed in: the invitation was never accepted.</summary>
    private static bool NeverUsed(AppUser user) => user.PasswordHash is null && user.LastSignInAt is null;

    private UserAdminResult Done(AppUser user, bool emailSent = true) =>
        new(ToSummary(user, time.GetUtcNow()), null, emailSent);

    private static UserSummary ToSummary(AppUser user, DateTimeOffset now)
    {
        var deactivated = user.IsDeactivatedAt(now);
        var status = deactivated
            ? UserStatus.Deactivated
            : user.PasswordHash is null ? UserStatus.Invited : UserStatus.Active;
        var lockedUntil = !deactivated && user.LockoutEnd is { } end && end > now ? end : (DateTimeOffset?)null;
        return new UserSummary(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            user.IsAdmin,
            status,
            user.TwoFactorEnabled,
            lockedUntil,
            user.CreatedAt,
            user.LastSignInAt,
            NeverUsed(user));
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

    /// <summary>The action already happened; a failing e-mail service must not undo or hide it.</summary>
    private async Task<bool> TrySendAsync(Guid userId, Func<Task> send)
    {
        try
        {
            await send();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogEmailFailed(logger, userId, exception);
            return false;
        }
    }

    // For operations: the same events also appear in the change log, with names. These lines
    // go to the application log and carry IDs only, never addresses or names.
    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} invited (administrator: {IsAdmin}).")]
    private static partial void LogInvited(ILogger logger, Guid userId, bool isAdmin);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: administrator right set to {IsAdmin} by {ActingUserId}.")]
    private static partial void LogAdminChanged(ILogger logger, Guid userId, bool isAdmin, Guid actingUserId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} deactivated by {ActingUserId}.")]
    private static partial void LogDeactivated(ILogger logger, Guid userId, Guid actingUserId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} activated.")]
    private static partial void LogActivated(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: second factor reset by {ActingUserId}.")]
    private static partial void LogSecondFactorReset(ILogger logger, Guid userId, Guid actingUserId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Invitation of user {UserId} withdrawn by {ActingUserId}; the account was removed.")]
    private static partial void LogInvitationWithdrawn(ILogger logger, Guid userId, Guid actingUserId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The e-mail to user {UserId} could not be sent.")]
    private static partial void LogEmailFailed(ILogger logger, Guid userId, Exception exception);
}
