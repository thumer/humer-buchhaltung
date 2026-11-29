namespace HumerBuchhaltung.Application.Identity;

public enum OwnAccountError
{
    /// <summary>The session belongs to an account that no longer exists.</summary>
    UnknownUser,

    /// <summary>Too many failed password confirmations; the account is locked for a while.</summary>
    LockedOut,

    /// <summary>The password that confirms the change is wrong. Counts as a failed attempt.</summary>
    WrongPassword,

    TooManyPasskeys,

    /// <summary>The browser's answer was not a valid passkey for this user and the current challenge.</summary>
    PasskeyRejected,

    /// <summary>No such passkey among the user's own.</summary>
    PasskeyNotFound,

    InvalidEmail,

    /// <summary>The second address is the address of the account itself.</summary>
    SameAsAccountEmail,

    /// <summary>In demo mode the fictitious user's password stays as it is.</summary>
    NotAllowedInDemoMode,

    /// <summary>The new password is the current one.</summary>
    SamePassword,

    /// <summary>The new password breaks a rule; see <see cref="ChangePasswordResult.Problems"/>.</summary>
    PasswordRejected,
}

/// <summary>A passkey as its owner sees it. The ID is the credential ID in Base64url.</summary>
public sealed record PasskeyInfo(string Id, string Name, DateTimeOffset CreatedAt);

/// <param name="OptionsJson">The JSON the browser passes to <c>navigator.credentials.create()</c>.</param>
public sealed record PasskeyOptionsResult(string? OptionsJson, OwnAccountError? Error)
{
    public static PasskeyOptionsResult Failed(OwnAccountError error) => new(null, error);
}

public sealed record AddPasskeyResult(PasskeyInfo? Passkey, OwnAccountError? Error)
{
    public static AddPasskeyResult Failed(OwnAccountError error) => new(null, error);
}

/// <param name="Email">The second address after the call; null when there is none.</param>
public sealed record SecondEmailResult(string? Email, OwnAccountError? Error)
{
    public static SecondEmailResult Failed(OwnAccountError error) => new(null, error);
}

public sealed record ChangePasswordResult(OwnAccountError? Error, IReadOnlyList<PasswordProblem> Problems)
{
    public static ChangePasswordResult Done { get; } = new(null, []);

    public static ChangePasswordResult Failed(OwnAccountError error, IReadOnlyList<PasswordProblem>? problems = null) =>
        new(error, problems ?? []);
}

/// <summary>
/// What signed-in users change on their own account: passkeys, the second e-mail address and the
/// password. Every change that opens the account to someone else needs the password and is
/// reported to the first address.
/// </summary>
public interface IOwnAccountService
{
    /// <summary>
    /// The user's passkeys, oldest first. Unknown user (the account of the session no longer
    /// exists): null.
    /// </summary>
    Task<IReadOnlyList<PasskeyInfo>?> ListPasskeysAsync(Guid userId);

    /// <summary>
    /// Confirms the password (a failure counts towards the lock) and starts adding a passkey.
    /// Unknown user: <see cref="OwnAccountError.UnknownUser"/>.
    /// </summary>
    Task<PasskeyOptionsResult> BeginAddPasskeyAsync(Guid userId, string? password);

    /// <summary>
    /// Stores the passkey the browser created for the challenge of <see cref="BeginAddPasskeyAsync"/>.
    /// <paramref name="credentialJson"/> null (nothing sent) counts as a rejected passkey.
    /// Unknown user: <see cref="OwnAccountError.UnknownUser"/>.
    /// </summary>
    Task<AddPasskeyResult> AddPasskeyAsync(Guid userId, string? credentialJson, string? name, CancellationToken cancellationToken);

    /// <summary>
    /// Removes one of the user's own passkeys. Returns null when it is gone, otherwise the error;
    /// unknown user: <see cref="OwnAccountError.UnknownUser"/>.
    /// </summary>
    Task<OwnAccountError?> RemovePasskeyAsync(Guid userId, string id);

    /// <summary>The second address, null when there is none. Unknown user: <see cref="OwnAccountError.UnknownUser"/>.</summary>
    Task<SecondEmailResult> GetSecondEmailAsync(Guid userId);

    /// <summary>
    /// Sets, changes or (with an empty address) removes the second address after confirming the password.
    /// Unknown user: <see cref="OwnAccountError.UnknownUser"/>.
    /// </summary>
    Task<SecondEmailResult> SetSecondEmailAsync(Guid userId, string? email, string? password, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the password, knowing the current one. The current session goes on, issued anew and
    /// exactly as complete as it was; every other session of the user ends at its next check.
    /// Must be called for the signed-in user of the current request: issuing the session anew for
    /// anyone else throws <see cref="InvalidOperationException"/>.
    /// Unknown user: <see cref="OwnAccountError.UnknownUser"/>.
    /// </summary>
    Task<ChangePasswordResult> ChangePasswordAsync(Guid userId, string? currentPassword, string? newPassword, CancellationToken cancellationToken);
}
