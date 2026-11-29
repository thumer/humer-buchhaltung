using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Api.Auth;

/// <param name="Email">The new second address; empty removes it.</param>
/// <param name="Password">The person's password, to confirm the change.</param>
internal sealed record SetSecondEmailRequest(string? Email, string? Password);

internal sealed record SecondEmailInfo(string? Email);

internal static class SecondEmailEndpoints
{
    /// <summary>
    /// The signed-in user's own second e-mail address. Only the person sets it, never an
    /// administrator: whoever reads that mailbox can get into the account and with it into the
    /// Mandanten of that person, which the administrator right does not open.
    /// </summary>
    public static RouteGroupBuilder MapOwnSecondEmailEndpoints(this RouteGroupBuilder api)
    {
        // No explicit policy: this needs a complete session like all data.
        var own = api.MapGroup("/account/second-email");

        own.MapGet("/", async Task<Results<Ok<SecondEmailInfo>, UnauthorizedHttpResult>> (ClaimsPrincipal principal, UserManager<AppUser> users) =>
                await users.GetUserAsync(principal) is { } user
                    ? TypedResults.Ok(new SecondEmailInfo(user.SecondEmail))
                    : TypedResults.Unauthorized())
            .WithName("GetSecondEmail")
            .WithSummary("Returns the second e-mail address of the signed-in user.");

        own.MapPut("/", SetAsync)
            .RequireRateLimiting(AuthEndpoints.RateLimitPolicy)
            .WithName("SetSecondEmail")
            .WithSummary("Sets, changes or removes the second e-mail address after confirming the password.");

        return api;
    }

    private static async Task<Results<Ok<SecondEmailInfo>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> SetAsync(
        SetSecondEmailRequest request,
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        AccountMailer mailer,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        var remove = string.IsNullOrWhiteSpace(request.Email);
        var email = remove ? null : UserRules.NormalizeEmail(request.Email);
        if (!remove && email is null)
        {
            return Invalid("email", "Bitte eine gültige E-Mail-Adresse eingeben, zum Beispiel name@example.org.");
        }

        if (UserRules.SameEmail(email, user.Email))
        {
            return Invalid("email", "Das ist bereits die Adresse des Zugangs. Als zweite Adresse bitte eine andere eingeben.");
        }

        // Without the password, anyone at an unlocked computer could enter their own address
        // and take the account over with a password link.
        var check = await signIn.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorübergehend gesperrt",
                detail: "Zu viele Fehlversuche. Bitte später erneut versuchen.");
        }

        if (!check.Succeeded)
        {
            return Invalid("password", "Das Passwort stimmt nicht.");
        }

        if (UserRules.SameEmail(email, user.SecondEmail) || (email is null && user.SecondEmail is null))
        {
            return TypedResults.Ok(new SecondEmailInfo(user.SecondEmail));
        }

        user.SecondEmail = email;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"The user could not be saved: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }

        var logger = loggerFactory.CreateLogger(typeof(SecondEmailEndpoints));
        AuthLog.SecondEmailChanged(logger, user.Id, email is not null);
        try
        {
            await mailer.SendSecondEmailChangedNoticeAsync(user, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change happened; a failing e-mail service must not turn the answer into an error.
            AuthLog.NoticeFailed(logger, user.Id, exception);
        }

        return TypedResults.Ok(new SecondEmailInfo(user.SecondEmail));
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die zweite E-Mail-Adresse wurde nicht geändert.");
}
