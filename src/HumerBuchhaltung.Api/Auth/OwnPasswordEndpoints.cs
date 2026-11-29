using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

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
        ClaimsPrincipal principal,
        IOwnAccountService account,
        CancellationToken cancellationToken)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword, cancellationToken);
        return result.Error switch
        {
            null => TypedResults.NoContent(),
            OwnAccountError.NotAllowedInDemoMode => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Im Demo-Modus nicht möglich",
                detail: "Das Passwort der Demo-Benutzerin bleibt, wie es ist."),
            OwnAccountError.LockedOut => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorübergehend gesperrt",
                detail: "Zu viele Fehlversuche. Bitte später erneut versuchen."),
            OwnAccountError.WrongPassword => Invalid("currentPassword", "Das aktuelle Passwort stimmt nicht."),
            OwnAccountError.SamePassword => Invalid("newPassword", "Das neue Passwort ist dasselbe wie das aktuelle."),
            OwnAccountError.PasswordRejected => Invalid("newPassword", [.. result.Problems.Select(AuthEndpoints.PasswordMessage).Distinct()]),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    private static ValidationProblem Invalid(string field, params string[] messages) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = messages },
            title: "Das Passwort wurde nicht geändert.");
}
