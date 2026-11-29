using System.Security.Claims;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Users;

/// <summary>Answer to an administrative action; <see cref="EmailSent"/> is false when the user could not be notified.</summary>
internal sealed record UserActionResponse(UserSummary User, bool EmailSent);

internal static class UserEndpoints
{
    /// <summary>Managing users. Every endpoint needs a complete session of an administrator.</summary>
    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/users")
            .RequireAuthorization(AuthPolicies.Admin)
            .AddEndpointFilter<ActiveAdminFilter>();

        users.MapGet("/", async (IUserAdministrationService administration, CancellationToken cancellationToken) =>
                TypedResults.Ok(await administration.ListAsync(cancellationToken)))
            .WithName("ListUsers")
            .WithSummary("Lists everyone who can sign in.");

        users.MapPost("/", async (
                NewUser request,
                HttpContext context,
                IUserAdministrationService administration,
                IOptions<AppOptions> options,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.InviteAsync(request, context.PublicBaseUrl(options.Value), cancellationToken)))
            .WithName("InviteUser")
            .WithSummary("Creates an account and e-mails a link for setting the password.");

        users.MapPut("/{id:guid}", async (
                Guid id,
                UserChange request,
                ClaimsPrincipal principal,
                IUserAdministrationService administration,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.UpdateAsync(id, request, principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("UpdateUser")
            .WithSummary("Changes display name and administrator right.");

        users.MapPost("/{id:guid}/deactivate", async (
                Guid id,
                ClaimsPrincipal principal,
                IUserAdministrationService administration,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.DeactivateAsync(id, principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("DeactivateUser")
            .WithSummary("Switches an account off and ends its sessions.");

        users.MapPost("/{id:guid}/activate", async (
                Guid id,
                IUserAdministrationService administration,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.ActivateAsync(id, cancellationToken)))
            .WithName("ActivateUser")
            .WithSummary("Switches an account back on or lifts a lock after failed sign-ins.");

        users.MapPost("/{id:guid}/password-link", async (
                Guid id,
                HttpContext context,
                IUserAdministrationService administration,
                IOptions<AppOptions> options,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.SendPasswordLinkAsync(id, context.PublicBaseUrl(options.Value), cancellationToken)))
            .WithName("SendUserPasswordLink")
            .WithSummary("E-mails a fresh link for setting the password.");

        users.MapPost("/{id:guid}/second-factor/reset", async (
                Guid id,
                ClaimsPrincipal principal,
                IUserAdministrationService administration,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.ResetSecondFactorAsync(id, principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("ResetUserSecondFactor")
            .WithSummary("Removes authenticator app and recovery codes of a user who lost the phone.");

        users.MapDelete("/{id:guid}", async (
                Guid id,
                ClaimsPrincipal principal,
                IUserAdministrationService administration,
                CancellationToken cancellationToken) =>
                ToResponse(await administration.WithdrawInvitationAsync(id, principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("WithdrawUserInvitation")
            .WithSummary("Removes an account nobody ever used: an invitation that was never accepted.");

        return api;
    }

    private static Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult> ToResponse(UserAdminResult result)
    {
        if (result.User is { } user)
        {
            return TypedResults.Ok(new UserActionResponse(user, result.EmailSent));
        }

        return result.Error switch
        {
            UserAdminError.InvalidEmail => Invalid("email", "Bitte eine gültige E-Mail-Adresse eingeben."),
            UserAdminError.InvalidDisplayName => Invalid(
                "displayName",
                $"Bitte einen Namen mit höchstens {UserRules.DisplayNameMaxLength} Zeichen eingeben."),
            UserAdminError.EmailInUse => Invalid("email", "Für diese E-Mail-Adresse gibt es schon einen Zugang."),
            UserAdminError.OwnAccount => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Beim eigenen Zugang nicht möglich",
                detail: "Das kann nur ein anderer Administrator für diesen Zugang erledigen."),
            UserAdminError.AlreadyUsed => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Zugang wurde schon verwendet",
                detail: "Für diesen Zugang wurde schon ein Passwort festgelegt oder jemand hat sich damit angemeldet. Er lässt sich nur deaktivieren."),
            UserAdminError.Deactivated => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Zugang ist deaktiviert",
                detail: "Der Zugang ist deaktiviert. Bitte zuerst aktivieren."),
            _ => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Zugang nicht gefunden",
                detail: "Diesen Zugang gibt es nicht."),
        };
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die Eingabe wurde nicht übernommen.");
}

/// <summary>
/// The administrator right in the session can be a few minutes old. Before anything is done to
/// other users it is checked against the database, so that a withdrawn right ends at once.
/// </summary>
internal sealed class ActiveAdminFilter(IUserAdministrationService administration) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var userId = context.HttpContext.User.ToCurrentUser().Id;
        if (!await administration.IsActiveAdminAsync(userId, context.HttpContext.RequestAborted))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
