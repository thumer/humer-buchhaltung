using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Users;

/// <summary>Answer to an administrative action; <see cref="EmailSent"/> is false when the user could not be notified.</summary>
public sealed record UserActionResponse(UserSummary User, bool EmailSent);

/// <summary>Managing users. Every action needs a complete session of an administrator.</summary>
[Route("api/users")]
public sealed class UsersController(IUserAdministrationService administration, IOptions<AppOptions> options) : AdminApiController
{
    [HttpGet(Name = "ListUsers")]
    [EndpointSummary("Lists everyone who can sign in.")]
    public async Task<Ok<IReadOnlyList<UserSummary>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await administration.ListAsync(cancellationToken));

    [HttpPost(Name = "InviteUser")]
    [EndpointSummary("Creates an account and e-mails a link for setting the password.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> InviteAsync(
        NewUser request,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.InviteAsync(request, HttpContext.PublicBaseUrl(options.Value), cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateUser")]
    [EndpointSummary("Changes display name and administrator right.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        UserChange request,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.UpdateAsync(id, request, ActingUserId, cancellationToken));

    [HttpPost("{id:guid}/deactivate", Name = "DeactivateUser")]
    [EndpointSummary("Switches an account off and ends its sessions.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> DeactivateAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.DeactivateAsync(id, ActingUserId, cancellationToken));

    [HttpPost("{id:guid}/activate", Name = "ActivateUser")]
    [EndpointSummary("Switches an account back on or lifts a lock after failed sign-ins.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> ActivateAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.ActivateAsync(id, cancellationToken));

    [HttpPost("{id:guid}/password-link", Name = "SendUserPasswordLink")]
    [EndpointSummary("E-mails a fresh link for setting the password.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> SendPasswordLinkAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.SendPasswordLinkAsync(id, HttpContext.PublicBaseUrl(options.Value), cancellationToken));

    [HttpPost("{id:guid}/second-factor/reset", Name = "ResetUserSecondFactor")]
    [EndpointSummary("Removes authenticator app and recovery codes of a user who lost the phone.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> ResetSecondFactorAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.ResetSecondFactorAsync(id, ActingUserId, cancellationToken));

    [HttpDelete("{id:guid}", Name = "WithdrawUserInvitation")]
    [EndpointSummary("Removes an account nobody ever used: an invitation that was never accepted.")]
    public async Task<Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult>> WithdrawInvitationAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.WithdrawInvitationAsync(id, ActingUserId, cancellationToken));

    private Guid ActingUserId => User.ToCurrentUser().Id;

    private static Results<Ok<UserActionResponse>, ValidationProblem, ProblemHttpResult> ToResponse(UserAdminResult result)
    {
        if (result.User is { } user)
        {
            return TypedResults.Ok(new UserActionResponse(user, result.EmailSent));
        }

        return result.Error switch
        {
            UserAdminError.InvalidEmail => InvalidInput.Field("email", "Bitte eine gültige E-Mail-Adresse eingeben."),
            UserAdminError.InvalidDisplayName => InvalidInput.Field(
                "displayName",
                $"Bitte einen Namen mit höchstens {UserRules.DisplayNameMaxLength} Zeichen eingeben."),
            UserAdminError.EmailInUse => InvalidInput.Field("email", "Für diese E-Mail-Adresse gibt es schon einen Zugang."),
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
}
