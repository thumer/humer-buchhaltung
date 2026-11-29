using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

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

        own.MapGet("/", async Task<Results<Ok<SecondEmailInfo>, UnauthorizedHttpResult>> (ClaimsPrincipal principal, IOwnAccountService account) =>
            {
                if (principal.FindUserId() is not { } userId)
                {
                    return TypedResults.Unauthorized();
                }

                var result = await account.GetSecondEmailAsync(userId);
                return result.Error switch
                {
                    null => TypedResults.Ok(new SecondEmailInfo(result.Email)),
                    OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
                    _ => throw UnexpectedOutcome.Of(result.Error),
                };
            })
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
        IOwnAccountService account,
        CancellationToken cancellationToken)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.SetSecondEmailAsync(userId, request.Email, request.Password, cancellationToken);
        return result.Error switch
        {
            null => TypedResults.Ok(new SecondEmailInfo(result.Email)),
            OwnAccountError.InvalidEmail => Invalid("email", "Bitte eine gültige E-Mail-Adresse eingeben, zum Beispiel name@example.org."),
            OwnAccountError.SameAsAccountEmail => Invalid("email", "Das ist bereits die Adresse des Zugangs. Als zweite Adresse bitte eine andere eingeben."),
            OwnAccountError.LockedOut => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorübergehend gesperrt",
                detail: "Zu viele Fehlversuche. Bitte später erneut versuchen."),
            OwnAccountError.WrongPassword => Invalid("password", "Das Passwort stimmt nicht."),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die zweite E-Mail-Adresse wurde nicht geändert.");
}
