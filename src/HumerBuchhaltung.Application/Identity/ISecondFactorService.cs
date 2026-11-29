namespace HumerBuchhaltung.Application.Identity;

public enum SecondFactorError
{
    /// <summary>The session belongs to an account that no longer exists.</summary>
    UnknownUser,

    AlreadySetUp,

    /// <summary>The first code from the authenticator app did not match.</summary>
    WrongCode,
}

/// <param name="SharedKey">The key in blocks of four, to be typed by hand.</param>
/// <param name="AuthenticatorUri">The <c>otpauth://</c> address a QR code is made of.</param>
public sealed record SecondFactorSetupResult(string? SharedKey, string? AuthenticatorUri, SecondFactorError? Error)
{
    public static SecondFactorSetupResult Failed(SecondFactorError error) => new(null, null, error);
}

public sealed record EnableSecondFactorResult(IReadOnlyList<string> RecoveryCodes, SecondFactorError? Error)
{
    public static EnableSecondFactorResult Failed(SecondFactorError error) => new([], error);
}

/// <summary>Setting up the authenticator app of the signed-in user.</summary>
public interface ISecondFactorService
{
    /// <summary>The key to add to an authenticator app; created on first use. Unknown user: <see cref="SecondFactorError.UnknownUser"/>.</summary>
    Task<SecondFactorSetupResult> GetSetupAsync(Guid userId);

    /// <summary>
    /// Confirms the authenticator app with a first code, switches the second factor on and returns
    /// new recovery codes. The current session is issued again as complete, keeping its lifetime:
    /// the code just presented is the second factor. Must be called for the signed-in user of the
    /// current request; issuing the session anew for anyone else throws <see cref="InvalidOperationException"/>.
    /// Unknown user: <see cref="SecondFactorError.UnknownUser"/>.
    /// </summary>
    Task<EnableSecondFactorResult> EnableAsync(Guid userId, string? code);

    /// <summary>How many unused recovery codes are left; unknown user (the account of the session no longer exists): null.</summary>
    Task<int?> CountRecoveryCodesAsync(Guid userId);
}
