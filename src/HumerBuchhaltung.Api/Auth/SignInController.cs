using System.Text.Json;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

public sealed record LoginRequest(string? Email, string? Password, bool RememberMe);

public sealed record VerifyCodeRequest(string? Code, bool UseRecoveryCode, bool RememberMe, bool RememberDevice);

/// <summary><see cref="Credential"/> is what the browser returned from <c>navigator.credentials.get()</c>.</summary>
public sealed record PasskeyLoginRequest(JsonElement Credential, bool RememberMe);

/// <summary>What the web app has to do next after a sign-in step.</summary>
public enum LoginNextStep
{
    /// <summary>Signed in completely.</summary>
    Done,

    /// <summary>Password accepted; the code of the authenticator app is needed.</summary>
    Code,

    /// <summary>Password accepted; a second factor must be set up before any data is shown.</summary>
    Setup,
}

public sealed record LoginResponse(LoginNextStep Next, SessionInfo? Session);

/// <summary>
/// Signing in: with password and code, or with a passkey. A passkey counts as a complete sign-in
/// with two factors, because the device must verify the person (fingerprint, face, PIN).
/// </summary>
/// <remarks>
/// Open to everyone on purpose: this is how a session comes about. Every request checks a
/// password, a code or a passkey and is therefore rate-limited.
/// </remarks>
[SignInStep]
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting(AuthRateLimit.Policy)]
public sealed class SignInController(ISignInService signIn, IOptions<AppOptions> options) : ApiController
{
    [HttpPost("login", Name = "Login")]
    [EndpointSummary("First sign-in step: e-mail address and password.")]
    public async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(LoginRequest request)
    {
        var outcome = await signIn.SignInAsync(request.Email, request.Password, request.RememberMe);
        return outcome.Status switch
        {
            SignInStatus.LockedOut => Locked(),
            SignInStatus.CodeRequired => TypedResults.Ok(new LoginResponse(LoginNextStep.Code, null)),
            SignInStatus.Done => Done(outcome),
            SignInStatus.SetupRequired => TypedResults.Ok(new LoginResponse(LoginNextStep.Setup, SessionInfo.For(outcome.User!, false, options.Value))),
            SignInStatus.Failed => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung fehlgeschlagen",
                detail: "E-Mail-Adresse oder Passwort stimmen nicht."),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    [HttpPost("login/code", Name = "VerifyLoginCode")]
    [EndpointSummary("Second sign-in step: code of the authenticator app or a recovery code.")]
    public async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> VerifyCodeAsync(VerifyCodeRequest request)
    {
        var outcome = await signIn.VerifyCodeAsync(request.Code, request.UseRecoveryCode, request.RememberMe, request.RememberDevice);
        return outcome.Status switch
        {
            SignInStatus.Expired => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung abgelaufen",
                detail: "Die Anmeldung hat zu lange gedauert. Bitte mit E-Mail-Adresse und Passwort neu beginnen."),
            SignInStatus.LockedOut => Locked(),
            SignInStatus.Done => Done(outcome),
            SignInStatus.Failed => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Code stimmt nicht",
                detail: request.UseRecoveryCode
                    ? "Dieser Wiederherstellungscode ist ungültig oder wurde schon verwendet."
                    : "Der Code stimmt nicht. Bitte den aktuellen Code aus der Authenticator-App eingeben."),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    [HttpPost("passkey/options", Name = "GetPasskeyLoginOptions")]
    [EndpointSummary("Starts a sign-in with a passkey: returns the challenge for the browser.")]
    public async Task<ContentHttpResult> GetPasskeyOptionsAsync() =>
        PasskeyJson.Answer(await signIn.CreatePasskeyChallengeAsync());

    [HttpPost("passkey/login", Name = "PasskeyLogin")]
    [EndpointSummary("Completes a sign-in with a passkey.")]
    public async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> PasskeyLoginAsync(PasskeyLoginRequest request)
    {
        var outcome = await signIn.SignInWithPasskeyAsync(PasskeyJson.Credential(request.Credential), request.RememberMe);
        return outcome.Status switch
        {
            SignInStatus.Done => Done(outcome),
            SignInStatus.Deactivated => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung gesperrt",
                detail: "Der Zugang ist deaktiviert."),
            SignInStatus.Failed => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung fehlgeschlagen",
                detail: "Dieser Passkey wurde nicht erkannt. Bitte erneut versuchen oder mit Passwort anmelden."),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    private Ok<LoginResponse> Done(SignInOutcome outcome) =>
        TypedResults.Ok(new LoginResponse(LoginNextStep.Done, SessionInfo.For(outcome.User!, true, options.Value)));

    private static ProblemHttpResult Locked() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Anmeldung gesperrt",
            detail: "Zu viele Fehlversuche oder der Zugang ist deaktiviert. Bitte später erneut versuchen.");
}
