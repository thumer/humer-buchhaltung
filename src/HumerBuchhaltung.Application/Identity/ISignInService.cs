namespace HumerBuchhaltung.Application.Identity;

public enum SignInStatus
{
    /// <summary>Signed in completely, with the second factor.</summary>
    Done,

    /// <summary>Password accepted; the code of the authenticator app is needed.</summary>
    CodeRequired,

    /// <summary>Password accepted, signed in without a second factor; one must be set up before any data is shown.</summary>
    SetupRequired,

    /// <summary>Unknown address, wrong password, wrong code or an unrecognised passkey.</summary>
    Failed,

    /// <summary>Too many failed attempts, or the account is deactivated.</summary>
    LockedOut,

    /// <summary>The code step came too late: the password step has to be repeated.</summary>
    Expired,

    /// <summary>A recognised passkey of a deactivated account.</summary>
    Deactivated,
}

/// <summary>
/// Outcome of a sign-in step. <see cref="User"/> is set for <see cref="SignInStatus.Done"/> and
/// <see cref="SignInStatus.SetupRequired"/>, the two outcomes that leave a session behind.
/// </summary>
public sealed record SignInOutcome(SignInStatus Status, CurrentUser? User = null);

/// <summary>
/// Signing in a person. Sessions are cookies of the current request: the implementation reaches
/// that request through the sign-in machinery of the framework and issues or upgrades them there.
/// </summary>
public interface ISignInService
{
    /// <summary>First step: e-mail address and password. A failed password counts towards the lock.</summary>
    Task<SignInOutcome> SignInAsync(string? email, string? password, bool rememberMe);

    /// <summary>
    /// Second step: the code of the authenticator app or a recovery code. Needs the short-lived
    /// mark the first step left in the request.
    /// </summary>
    Task<SignInOutcome> VerifyCodeAsync(string? code, bool useRecoveryCode, bool rememberMe, bool rememberDevice);

    /// <summary>Starts a sign-in with a passkey. Returns the JSON the browser passes to <c>navigator.credentials.get()</c>.</summary>
    Task<string> CreatePasskeyChallengeAsync();

    /// <summary>
    /// Completes a sign-in with a passkey. <paramref name="credentialJson"/> is what the browser
    /// returned; null (nothing sent) counts as a passkey that was not recognised.
    /// </summary>
    Task<SignInOutcome> SignInWithPasskeyAsync(string? credentialJson, bool rememberMe);
}
