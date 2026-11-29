using System.Security.Claims;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

internal static class OwnPasswordEndpoints
{
    /// <summary>The signed-in user changes the own password, knowing the current one.</summary>
    public static RouteGroupBuilder MapOwnPasswordEndpoints(this RouteGroupBuilder api)
    {
        // No explicit policy: this needs a complete session like all data.
        api.MapPut("/account/password", ChangeAsync)
            .RequireRateLimiting(AuthEndpoints.RateLimitPolicy)
            .WithName("ChangeOwnPassword")
            .WithSummary("Changes the password of the signed-in user after confirming the current one.");

        return api;
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> ChangeAsync(
        ChangePasswordRequest request,
        HttpContext context,
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        AccountMailer mailer,
        IOptions<AppOptions> options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        // Everyone in the demo is the same fictitious person, whose password is written into the
        // demo itself; changing it would lock every visitor out of the confirmations.
        if (options.Value.Mode == OperatingMode.Demo)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Im Demo-Modus nicht möglich",
                detail: "Das Passwort der Demo-Benutzerin bleibt, wie es ist.");
        }

        // Counts as a failed sign-in, so that the current password cannot be guessed here.
        var check = await signIn.CheckPasswordSignInAsync(user, request.CurrentPassword ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorübergehend gesperrt",
                detail: "Zu viele Fehlversuche. Bitte später erneut versuchen.");
        }

        if (!check.Succeeded)
        {
            return Invalid("currentPassword", "Das aktuelle Passwort stimmt nicht.");
        }

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            return Invalid("newPassword", "Das neue Passwort ist dasselbe wie das aktuelle.");
        }

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            return Invalid("newPassword", [.. result.Errors.Select(AuthEndpoints.PasswordMessage).Distinct()]);
        }

        // The new password ends every session of this user at its next check. This one goes on:
        // it is issued anew, as complete as it was and for as long as it was meant to last.
        var current = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var persistent = current.Properties?.IsPersistent ?? false;
        await signIn.SignInWithClaimsAsync(user, persistent, [AuthEndpoints.MultiFactorClaim()]);

        var logger = loggerFactory.CreateLogger(typeof(OwnPasswordEndpoints));
        AuthLog.PasswordChanged(logger, user.Id);
        try
        {
            await mailer.SendPasswordChangedNoticeAsync(user, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change happened; a failing e-mail service must not turn the answer into an error.
            AuthLog.NoticeFailed(logger, user.Id, exception);
        }

        return TypedResults.NoContent();
    }

    private static ValidationProblem Invalid(string field, params string[] messages) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = messages },
            title: "Das Passwort wurde nicht geändert.");
}
