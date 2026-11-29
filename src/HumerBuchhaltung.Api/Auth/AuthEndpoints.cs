using System.Security.Claims;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

internal sealed record LoginRequest(string? Email, string? Password, bool RememberMe);

internal sealed record VerifyCodeRequest(string? Code, bool UseRecoveryCode, bool RememberMe, bool RememberDevice);

internal sealed record EnableSecondFactorRequest(string? Code);

/// <param name="Email">The address the person signs in with.</param>
/// <param name="SendTo">
/// Where the link should go, typed out in full: the address of the account or its second address.
/// Without it the link goes to the address of the account.
/// </param>
internal sealed record ForgotPasswordRequest(string? Email, string? SendTo = null);

internal sealed record PasswordLinkOptionsRequest(string? Email);

/// <summary>The addresses a password link can be sent to, shortened so that only their owner recognises them.</summary>
internal sealed record PasswordLinkOptions(IReadOnlyList<string> Addresses);

/// <param name="ResetSecondFactor">
/// Also removes authenticator app, recovery codes and passkeys: for someone who lost the phone.
/// </param>
internal sealed record SetPasswordRequest(string? Email, string? Token, string? NewPassword, bool ResetSecondFactor = false);

/// <summary>The session as the web app needs it: who is signed in and whether the second factor was presented.</summary>
internal sealed record SessionInfo(CurrentUser User, bool SecondFactorVerified);

/// <summary>What the web app has to do next after a sign-in step.</summary>
internal enum LoginNextStep
{
    /// <summary>Signed in completely.</summary>
    Done,

    /// <summary>Password accepted; the code of the authenticator app is needed.</summary>
    Code,

    /// <summary>Password accepted; a second factor must be set up before any data is shown.</summary>
    Setup,
}

internal sealed record LoginResponse(LoginNextStep Next, SessionInfo? Session);

internal sealed record SecondFactorSetup(string SharedKey, string AuthenticatorUri);

internal sealed record RecoveryCodes(IReadOnlyList<string> Codes);

internal sealed record RecoveryCodeCount(int Remaining);

internal static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    /// <summary>Endpoints that work with the session alone and therefore also in demo mode.</summary>
    public static RouteGroupBuilder MapSessionEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").RequireAuthorization(AuthPolicies.AnySession);

        auth.MapGet("/me", (ClaimsPrincipal principal) => TypedResults.Ok(principal.ToSessionInfo()))
            .WithName("GetSession")
            .WithSummary("Returns the signed-in user and whether the second factor was presented.");

        auth.MapPost("/logout", async (HttpContext context) =>
            {
                await context.SignOutAsync();
                return TypedResults.NoContent();
            })
            .WithName("Logout")
            .WithSummary("Ends the session.");

        return api;
    }

    /// <summary>Endpoints that need the user database: sign in, second factor, set a password.</summary>
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        var open = api.MapGroup("/auth").AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

        open.MapPost("/login", LoginAsync)
            .WithName("Login")
            .WithSummary("First sign-in step: e-mail address and password.");

        open.MapPost("/login/code", VerifyCodeAsync)
            .WithName("VerifyLoginCode")
            .WithSummary("Second sign-in step: code of the authenticator app or a recovery code.");

        open.MapPost("/password/options", PasswordLinkOptionsAsync)
            .WithName("GetPasswordLinkOptions")
            .WithSummary("Shows, shortened, the addresses a password link for this sign-in address can be sent to.");

        open.MapPost("/password/forgot", ForgotPasswordAsync)
            .WithName("ForgotPassword")
            .WithSummary("Sends a link for setting a new password, if the address belongs to the account.");

        open.MapPost("/password/set", SetPasswordAsync)
            .WithName("SetPassword")
            .WithSummary("Sets a new password using the token from the e-mailed link.");

        // Reachable with a password-only session: this is where the second factor gets set up.
        var setup = api.MapGroup("/auth/second-factor").RequireAuthorization(AuthPolicies.AnySession);

        setup.MapGet("/setup", GetSetupAsync)
            .WithName("GetSecondFactorSetup")
            .WithSummary("Returns the key to add to an authenticator app.");

        setup.MapPost("/enable", EnableAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .WithName("EnableSecondFactor")
            .WithSummary("Confirms the authenticator app with a first code and returns the recovery codes.");

        // No explicit policy: like all data, this needs a session with the second factor.
        api.MapGet("/auth/second-factor/recovery-codes", async (ClaimsPrincipal principal, ISecondFactorService secondFactor) =>
            {
                var remaining = principal.FindUserId() is { } userId ? await secondFactor.CountRecoveryCodesAsync(userId) : null;
                return remaining is null
                    ? Results.Unauthorized()
                    : TypedResults.Ok(new RecoveryCodeCount(remaining.Value));
            })
            .WithName("CountRecoveryCodes")
            .WithSummary("Returns how many unused recovery codes are left.");

        return api;
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(LoginRequest request, ISignInService signIn)
    {
        var outcome = await signIn.SignInAsync(request.Email, request.Password, request.RememberMe);
        return outcome.Status switch
        {
            SignInStatus.LockedOut => Locked(),
            SignInStatus.CodeRequired => TypedResults.Ok(new LoginResponse(LoginNextStep.Code, null)),
            SignInStatus.Done => TypedResults.Ok(new LoginResponse(LoginNextStep.Done, new SessionInfo(outcome.User!, true))),
            SignInStatus.SetupRequired => TypedResults.Ok(new LoginResponse(LoginNextStep.Setup, new SessionInfo(outcome.User!, false))),
            SignInStatus.Failed => SignInFailed(),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> VerifyCodeAsync(VerifyCodeRequest request, ISignInService signIn)
    {
        var outcome = await signIn.VerifyCodeAsync(request.Code, request.UseRecoveryCode, request.RememberMe, request.RememberDevice);
        return outcome.Status switch
        {
            SignInStatus.Expired => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung abgelaufen",
                detail: "Die Anmeldung hat zu lange gedauert. Bitte mit E-Mail-Adresse und Passwort neu beginnen."),
            SignInStatus.LockedOut => Locked(),
            SignInStatus.Done => TypedResults.Ok(new LoginResponse(LoginNextStep.Done, new SessionInfo(outcome.User!, true))),
            SignInStatus.Failed => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Code stimmt nicht",
                detail: request.UseRecoveryCode
                    ? "Dieser Wiederherstellungscode ist ungültig oder wurde schon verwendet."
                    : "Der Code stimmt nicht. Bitte den aktuellen Code aus der Authenticator-App eingeben."),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    private static async Task<Results<Ok<SecondFactorSetup>, ProblemHttpResult>> GetSetupAsync(
        ClaimsPrincipal principal,
        ISecondFactorService secondFactor)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await secondFactor.GetSetupAsync(userId);
        return result.Error switch
        {
            null => TypedResults.Ok(new SecondFactorSetup(result.SharedKey!, result.AuthenticatorUri!)),
            SecondFactorError.AlreadySetUp => AlreadySetUp(),
            SecondFactorError.UnknownUser => TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    private static async Task<Results<Ok<RecoveryCodes>, ProblemHttpResult, ValidationProblem>> EnableAsync(
        EnableSecondFactorRequest request,
        ClaimsPrincipal principal,
        ISecondFactorService secondFactor)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await secondFactor.EnableAsync(userId, request.Code);
        return result.Error switch
        {
            null => TypedResults.Ok(new RecoveryCodes(result.RecoveryCodes)),
            SecondFactorError.AlreadySetUp => AlreadySetUp(),
            SecondFactorError.WrongCode => TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["code"] = ["Der Code stimmt nicht. Bitte den aktuellen sechsstelligen Code aus der App eingeben."],
                },
                title: "Die Authenticator-App wurde nicht bestätigt."),
            SecondFactorError.UnknownUser => TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    /// <summary>
    /// Shows, shortened, where a password link for this sign-in address can go. For an address
    /// nobody signs in with, the answer looks like that of an account without a second address:
    /// the typed address itself, shortened. An account with a second address shows two entries;
    /// that much the answer gives away, as the price of the hint (decision of 29.11.2026).
    /// </summary>
    private static async Task<Ok<PasswordLinkOptions>> PasswordLinkOptionsAsync(
        PasswordLinkOptionsRequest request,
        IPasswordLinkService passwordLinks) =>
        TypedResults.Ok(new PasswordLinkOptions(await passwordLinks.GetMaskedRecipientsAsync(request.Email)));

    private static async Task<NoContent> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        HttpContext context,
        IPasswordLinkService passwordLinks,
        IOptions<AppOptions> options,
        CancellationToken cancellationToken)
    {
        // The answer is the same whether or not the address is known, and whether or not a link was sent.
        await passwordLinks.RequestAsync(request.Email, request.SendTo, context.PublicBaseUrl(options.Value), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> SetPasswordAsync(
        SetPasswordRequest request,
        IPasswordLinkService passwordLinks,
        CancellationToken cancellationToken)
    {
        var result = await passwordLinks.SetPasswordAsync(
            request.Email,
            request.Token,
            request.NewPassword,
            request.ResetSecondFactor,
            cancellationToken);
        return result.Error switch
        {
            null => TypedResults.NoContent(),
            SetPasswordError.PasswordRejected => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["newPassword"] = result.Problems.Select(PasswordMessage).Distinct().ToArray() },
                title: "Das Passwort wurde nicht übernommen."),
            SetPasswordError.InvalidLink => InvalidLink(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    private static ProblemHttpResult SignInFailed() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Anmeldung fehlgeschlagen",
            detail: "E-Mail-Adresse oder Passwort stimmen nicht.");

    private static ProblemHttpResult Locked() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Anmeldung gesperrt",
            detail: "Zu viele Fehlversuche oder der Zugang ist deaktiviert. Bitte später erneut versuchen.");

    private static ProblemHttpResult AlreadySetUp() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Bereits eingerichtet",
            detail: "Für diesen Zugang ist der zweite Faktor schon eingerichtet.");

    private static ProblemHttpResult InvalidLink() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Link ungültig",
            detail: "Der Link ist ungültig oder abgelaufen. Bitte einen neuen Link anfordern.");

    public static string PasswordMessage(PasswordProblem problem) => problem switch
    {
        PasswordProblem.TooShort =>
            $"Das Passwort muss mindestens {IdentitySetup.MinimumPasswordLength} Zeichen lang sein.",
        PasswordProblem.TooFewDifferentCharacters =>
            "Das Passwort muss mindestens vier verschiedene Zeichen enthalten.",
        PasswordProblem.Other => "Das Passwort erfüllt die Anforderungen nicht.",
        _ => throw UnexpectedOutcome.Of(problem),
    };
}

internal static class AuthPolicies
{
    /// <summary>Any signed-in session, even one that has not presented a second factor yet.</summary>
    public const string AnySession = "AnySession";

    /// <summary>A complete session of an administrator: manages users, grants no access to data of a Mandant.</summary>
    public const string Admin = "Admin";

    /// <summary>The device that fetches backups, recognised by its token. Opens the backup endpoints only.</summary>
    public const string Backup = "Backup";
}
