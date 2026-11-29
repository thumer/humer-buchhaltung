namespace HumerBuchhaltung.Application.Identity;

public enum SetPasswordError
{
    /// <summary>Unknown or deactivated account, missing, expired or already used token.</summary>
    InvalidLink,

    /// <summary>The new password breaks a rule; see <see cref="SetPasswordResult.Problems"/>.</summary>
    PasswordRejected,
}

public sealed record SetPasswordResult(SetPasswordError? Error, IReadOnlyList<PasswordProblem> Problems)
{
    public static SetPasswordResult Done { get; } = new(null, []);

    public static SetPasswordResult Failed(SetPasswordError error, IReadOnlyList<PasswordProblem>? problems = null) =>
        new(error, problems ?? []);
}

/// <summary>
/// "Forgot password": the e-mailed link for setting a password, asked for on the sign-in page.
/// Nothing here may reveal whether an address belongs to an account, apart from the deliberate
/// hint of <see cref="GetMaskedRecipientsAsync"/>.
/// </summary>
public interface IPasswordLinkService
{
    /// <summary>
    /// Where a link for this sign-in address can go, shortened so that only the owner recognises it.
    /// An address nobody signs in with gives the typed address itself, shortened, like an account
    /// without a second address.
    /// </summary>
    Task<IReadOnlyList<string>> GetMaskedRecipientsAsync(string? email);

    /// <summary>
    /// Sends the link when the address belongs to an active account and <paramref name="sendTo"/>
    /// names one of its addresses (or nothing). Completes the same way in every case, including
    /// when the e-mail cannot be sent.
    /// </summary>
    Task RequestAsync(string? email, string? sendTo, Uri baseUrl, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the new password with the token from the link. With <paramref name="resetSecondFactor"/>
    /// authenticator app, recovery codes and passkeys go as well, for someone who lost the phone.
    /// </summary>
    Task<SetPasswordResult> SetPasswordAsync(string? email, string? token, string? newPassword, bool resetSecondFactor, CancellationToken cancellationToken);
}
