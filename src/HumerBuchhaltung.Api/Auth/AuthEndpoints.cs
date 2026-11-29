using System.Security.Claims;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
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

    private const string Issuer = "Humer Buchhaltung";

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
        api.MapGet("/auth/second-factor/recovery-codes", async (ClaimsPrincipal principal, UserManager<AppUser> users) =>
            {
                var user = await users.GetUserAsync(principal);
                return user is null
                    ? Results.Unauthorized()
                    : TypedResults.Ok(new RecoveryCodeCount(await users.CountRecoveryCodesAsync(user)));
            })
            .WithName("CountRecoveryCodes")
            .WithSummary("Returns how many unused recovery codes are left.");

        return api;
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        TimeProvider time)
    {
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return SignInFailed();
        }

        var result = await signIn.PasswordSignInAsync(user, request.Password ?? string.Empty, request.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Locked();
        }

        if (result.RequiresTwoFactor)
        {
            return TypedResults.Ok(new LoginResponse(LoginNextStep.Code, null));
        }

        if (!result.Succeeded)
        {
            return SignInFailed();
        }

        // The password alone was enough. With a second factor set up, that only happens on a
        // device that presented it recently ("trusted device"); such a session counts as complete.
        if (user.TwoFactorEnabled)
        {
            await signIn.SignInWithClaimsAsync(user, request.RememberMe, [MultiFactorClaim()]);
        }

        await RecordSignInAsync(users, user, time);
        var session = new SessionInfo(ToCurrentUser(user), user.TwoFactorEnabled);
        return TypedResults.Ok(new LoginResponse(user.TwoFactorEnabled ? LoginNextStep.Done : LoginNextStep.Setup, session));
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> VerifyCodeAsync(
        VerifyCodeRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        TimeProvider time)
    {
        // Set by the password step and valid for a few minutes only.
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung abgelaufen",
                detail: "Die Anmeldung hat zu lange gedauert. Bitte mit E-Mail-Adresse und Passwort neu beginnen.");
        }

        // Only blanks are removed: the hyphen is part of a recovery code.
        var code = (request.Code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var result = request.UseRecoveryCode
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(code.ToUpperInvariant())
            : await signIn.TwoFactorAuthenticatorSignInAsync(code, request.RememberMe, request.RememberDevice);

        if (result.IsLockedOut)
        {
            return Locked();
        }

        if (!result.Succeeded)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Code stimmt nicht",
                detail: request.UseRecoveryCode
                    ? "Dieser Wiederherstellungscode ist ungültig oder wurde schon verwendet."
                    : "Der Code stimmt nicht. Bitte den aktuellen Code aus der Authenticator-App eingeben.");
        }

        // After a recovery code Identity always creates a short session. Issue it again so that
        // "stay signed in" is honoured and the session is marked as multi-factor in any case.
        if (request.UseRecoveryCode)
        {
            await signIn.SignInWithClaimsAsync(user, request.RememberMe, [MultiFactorClaim()]);
        }

        await RecordSignInAsync(users, user, time);
        return TypedResults.Ok(new LoginResponse(LoginNextStep.Done, new SessionInfo(ToCurrentUser(user), true)));
    }

    private static async Task<Results<Ok<SecondFactorSetup>, ProblemHttpResult>> GetSetupAsync(
        ClaimsPrincipal principal,
        UserManager<AppUser> users)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        if (user.TwoFactorEnabled)
        {
            return AlreadySetUp();
        }

        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user) ?? string.Empty;
        }

        var account = Uri.EscapeDataString(user.Email ?? user.UserName ?? string.Empty);
        var issuer = Uri.EscapeDataString(Issuer);
        var uri = $"otpauth://totp/{issuer}:{account}?secret={key}&issuer={issuer}&digits=6";
        return TypedResults.Ok(new SecondFactorSetup(FormatKey(key), uri));
    }

    private static async Task<Results<Ok<RecoveryCodes>, ProblemHttpResult, ValidationProblem>> EnableAsync(
        EnableSecondFactorRequest request,
        HttpContext context,
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        if (user.TwoFactorEnabled)
        {
            return AlreadySetUp();
        }

        var code = (request.Code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code);
        if (!valid)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["code"] = ["Der Code stimmt nicht. Bitte den aktuellen sechsstelligen Code aus der App eingeben."],
                },
                title: "Die Authenticator-App wurde nicht bestätigt.");
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, IdentitySetup.RecoveryCodeCount) ?? [];

        // The second factor was just presented: upgrade the current session, keeping its lifetime.
        var current = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var persistent = current.Properties?.IsPersistent ?? false;
        await signIn.SignInWithClaimsAsync(user, persistent, [MultiFactorClaim()]);

        return TypedResults.Ok(new RecoveryCodes([.. codes]));
    }

    /// <summary>
    /// Shows, shortened, where a password link for this sign-in address can go. For an address
    /// nobody signs in with, the answer looks like that of an account without a second address:
    /// the typed address itself, shortened. An account with a second address shows two entries;
    /// that much the answer gives away, as the price of the hint (decision of 29.11.2026).
    /// </summary>
    private static async Task<Ok<PasswordLinkOptions>> PasswordLinkOptionsAsync(
        PasswordLinkOptionsRequest request,
        UserManager<AppUser> users,
        TimeProvider time)
    {
        var typed = request.Email?.Trim() ?? string.Empty;
        var user = typed.Length == 0 ? null : await users.FindByEmailAsync(typed);
        if (user?.Email is null || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return TypedResults.Ok(new PasswordLinkOptions([UserRules.MaskEmail(typed)]));
        }

        return TypedResults.Ok(new PasswordLinkOptions(user.SecondEmail is null
            ? [UserRules.MaskEmail(user.Email)]
            : [UserRules.MaskEmail(user.Email), UserRules.MaskEmail(user.SecondEmail)]));
    }

    private static async Task<NoContent> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        AccountMailer mailer,
        IOptions<AppOptions> options,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        // The answer is the same whether or not the address is known.
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user?.Email is null || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return TypedResults.NoContent();
        }

        // The link only ever goes to an address stored with the account. What was typed chooses
        // between them; anything else sends nothing, with the same answer.
        var sendTo = string.IsNullOrWhiteSpace(request.SendTo) || UserRules.SameEmail(request.SendTo, user.Email)
            ? user.Email
            : UserRules.SameEmail(request.SendTo, user.SecondEmail) ? user.SecondEmail : null;
        if (sendTo is null)
        {
            return TypedResults.NoContent();
        }

        try
        {
            await mailer.SendPasswordLinkAsync(user, context.PublicBaseUrl(options.Value), cancellationToken, sendTo);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A failure must not change the answer, or it would reveal that the address exists.
            AuthLog.EmailFailed(loggerFactory.CreateLogger(typeof(AuthEndpoints)), exception);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> SetPasswordAsync(
        SetPasswordRequest request,
        UserManager<AppUser> users,
        AccountMailer mailer,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || string.IsNullOrEmpty(request.Token) || user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return InvalidLink();
        }

        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                return InvalidLink();
            }

            var messages = result.Errors.Select(PasswordMessage).Distinct().ToArray();
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["newPassword"] = messages },
                title: "Das Passwort wurde nicht übernommen.");
        }

        // Following the link proved control of the mailbox; earlier failed attempts no longer count.
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await users.ResetAccessFailedCountAsync(user);
        await users.SetLockoutEndDateAsync(user, null);

        // The second factor stays unless the person asks for it to go, too: the way back in after
        // losing the phone. It means that the mailbox alone opens the account (decision of 29.11.2026).
        if (request.ResetSecondFactor && await SecondFactorReset.HasSecondFactorAsync(users, user))
        {
            await SecondFactorReset.ApplyAsync(users, user);
            var logger = loggerFactory.CreateLogger(typeof(AuthEndpoints));
            AuthLog.SecondFactorResetByLink(logger, user.Id);
            try
            {
                await mailer.SendSecondFactorResetNoticeAsync(user, byAdministrator: false, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The reset happened; a failing e-mail service must not turn the answer into an error.
                AuthLog.ResetNoticeFailed(logger, user.Id, exception);
            }
        }

        return TypedResults.NoContent();
    }

    public static async Task RecordSignInAsync(UserManager<AppUser> users, AppUser user, TimeProvider time)
    {
        user.LastSignInAt = time.GetUtcNow();
        await users.UpdateAsync(user);
    }

    public static CurrentUser ToCurrentUser(AppUser user) =>
        new(user.Id, user.Email ?? string.Empty, user.DisplayName, user.IsAdmin);

    public static Claim MultiFactorClaim() =>
        new(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor);

    /// <summary>Groups the key in blocks of four so that it can be typed by hand.</summary>
    private static string FormatKey(string key) =>
        string.Join(' ', key.ToLowerInvariant().Chunk(4).Select(block => new string(block)));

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

    public static string PasswordMessage(IdentityError error) => error.Code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) =>
            $"Das Passwort muss mindestens {IdentitySetup.MinimumPasswordLength} Zeichen lang sein.",
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) =>
            "Das Passwort muss mindestens vier verschiedene Zeichen enthalten.",
        _ => "Das Passwort erfüllt die Anforderungen nicht.",
    };
}

internal static partial class AuthLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "The e-mail with the password link could not be sent.")]
    public static partial void EmailFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A notice about a change of the account could not be sent to user {UserId}.")]
    public static partial void NoticeFailed(ILogger logger, Guid userId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} changed the own password.")]
    public static partial void PasswordChanged(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: second e-mail address changed (now set: {IsSet}).")]
    public static partial void SecondEmailChanged(ILogger logger, Guid userId, bool isSet);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId}: second factor reset through the password link.")]
    public static partial void SecondFactorResetByLink(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The notice about the reset second factor could not be sent to user {UserId}.")]
    public static partial void ResetNoticeFailed(ILogger logger, Guid userId, Exception exception);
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
