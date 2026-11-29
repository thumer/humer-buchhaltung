namespace HumerBuchhaltung.Application.Identity;

public enum UserStatus
{
    /// <summary>Created by an administrator; no password has been set yet.</summary>
    Invited,

    Active,

    /// <summary>Switched off by an administrator. The account and its history stay.</summary>
    Deactivated,
}

/// <summary>A user as the administration page shows them.</summary>
public sealed record UserSummary(
    Guid Id,
    string Email,
    string DisplayName,
    bool IsAdmin,
    UserStatus Status,
    bool SecondFactorEnabled,
    DateTimeOffset? LockedUntil,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSignInAt,
    bool NeverUsed);

public sealed record NewUser(string? Email, string? DisplayName, bool IsAdmin);

public sealed record UserChange(string? DisplayName, bool IsAdmin);

public enum UserAdminError
{
    NotFound,
    InvalidEmail,
    InvalidDisplayName,
    EmailInUse,

    /// <summary>The action must not be applied to the administrator's own account.</summary>
    OwnAccount,

    /// <summary>The action would leave the application without an active administrator.</summary>
    LastAdmin,

    /// <summary>The account is deactivated and must be activated first.</summary>
    Deactivated,

    /// <summary>Someone set a password or signed in with the account; it can only be deactivated.</summary>
    AlreadyUsed,
}

/// <summary>
/// Outcome of an administrative action. <see cref="EmailSent"/> is false when the action itself
/// worked but the message to the user could not be handed to the e-mail service.
/// </summary>
public sealed record UserAdminResult(UserSummary? User, UserAdminError? Error, bool EmailSent = true)
{
    public static UserAdminResult Failed(UserAdminError error) => new(null, error);
}

/// <summary>
/// Managing the people who can sign in. There is no self-registration. Accounts are created by
/// an administrator and deactivated when no longer needed; only an invitation nobody ever
/// accepted can be withdrawn again.
/// </summary>
public interface IUserAdministrationService
{
    /// <summary>
    /// Whether this user is an administrator right now. Checked on every administrative request,
    /// because the session may be older than a withdrawn right.
    /// </summary>
    Task<bool> IsActiveAdminAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Creates an account without a password and e-mails a link for setting one.</summary>
    Task<UserAdminResult> InviteAsync(NewUser user, Uri baseUrl, CancellationToken cancellationToken);

    Task<UserAdminResult> UpdateAsync(Guid id, UserChange change, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>Switches the account off and ends its sessions.</summary>
    Task<UserAdminResult> DeactivateAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>Switches a deactivated account back on, or lifts a lock caused by failed sign-ins.</summary>
    Task<UserAdminResult> ActivateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>E-mails a fresh link for setting a password (repeats an invitation).</summary>
    Task<UserAdminResult> SendPasswordLinkAsync(Guid id, Uri baseUrl, CancellationToken cancellationToken);

    /// <summary>
    /// Removes authenticator app, recovery codes and passkeys after a lost phone. The user sets up a new
    /// second factor at the next sign-in and is told about the reset by e-mail.
    /// </summary>
    Task<UserAdminResult> ResetSecondFactorAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Removes an account nobody ever used: no password was set and nobody signed in. For an
    /// invitation sent by mistake or to a wrong address. Returns the account as it was.
    /// </summary>
    Task<UserAdminResult> WithdrawInvitationAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken);
}
