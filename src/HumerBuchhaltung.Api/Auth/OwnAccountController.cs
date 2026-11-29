using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HumerBuchhaltung.Api.Auth;

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <param name="Email">The new second address; empty removes it.</param>
/// <param name="Password">The person's password, to confirm the change.</param>
public sealed record SetSecondEmailRequest(string? Email, string? Password);

public sealed record SecondEmailInfo(string? Email);

/// <summary>
/// The signed-in user's own account: the password and the second e-mail address. Only the person
/// sets the second address, never an administrator: whoever reads that mailbox can get into the
/// account and with it into the Mandanten of that person, which the administrator right does not open.
/// </summary>
/// <remarks>No explicit policy: this needs a complete session like all data.</remarks>
[Route("api/account")]
public sealed class OwnAccountController(IOwnAccountService account) : ApiController
{
    private const string PasswordNotChanged = "Das Passwort wurde nicht geändert.";
    private const string SecondEmailNotChanged = "Die zweite E-Mail-Adresse wurde nicht geändert.";

    [HttpPut("password", Name = "ChangeOwnPassword")]
    [EnableRateLimiting(AuthRateLimit.Policy)]
    [EndpointSummary("Changes the password of the signed-in user after confirming the current one.")]
    public async Task<Results<NoContent, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (User.FindUserId() is not { } userId)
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
            OwnAccountError.LockedOut => AccountAnswers.LockedOut(),
            OwnAccountError.WrongPassword => InvalidInput.WithTitle(PasswordNotChanged, "currentPassword", "Das aktuelle Passwort stimmt nicht."),
            OwnAccountError.SamePassword => InvalidInput.WithTitle(PasswordNotChanged, "newPassword", "Das neue Passwort ist dasselbe wie das aktuelle."),
            OwnAccountError.PasswordRejected => InvalidInput.WithTitle(PasswordNotChanged, "newPassword", AccountAnswers.PasswordMessages(result.Problems)),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    [HttpGet("second-email", Name = "GetSecondEmail")]
    [EndpointSummary("Returns the second e-mail address of the signed-in user.")]
    public async Task<Results<Ok<SecondEmailInfo>, UnauthorizedHttpResult>> GetSecondEmailAsync()
    {
        if (User.FindUserId() is not { } userId)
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
    }

    [HttpPut("second-email", Name = "SetSecondEmail")]
    [EnableRateLimiting(AuthRateLimit.Policy)]
    [EndpointSummary("Sets, changes or removes the second e-mail address after confirming the password.")]
    public async Task<Results<Ok<SecondEmailInfo>, ValidationProblem, ProblemHttpResult, UnauthorizedHttpResult>> SetSecondEmailAsync(
        SetSecondEmailRequest request,
        CancellationToken cancellationToken)
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.SetSecondEmailAsync(userId, request.Email, request.Password, cancellationToken);
        return result.Error switch
        {
            null => TypedResults.Ok(new SecondEmailInfo(result.Email)),
            OwnAccountError.InvalidEmail => InvalidInput.WithTitle(
                SecondEmailNotChanged,
                "email",
                "Bitte eine gültige E-Mail-Adresse eingeben, zum Beispiel name@example.org."),
            OwnAccountError.SameAsAccountEmail => InvalidInput.WithTitle(
                SecondEmailNotChanged,
                "email",
                "Das ist bereits die Adresse des Zugangs. Als zweite Adresse bitte eine andere eingeben."),
            OwnAccountError.LockedOut => AccountAnswers.LockedOut(),
            OwnAccountError.WrongPassword => InvalidInput.WithTitle(SecondEmailNotChanged, "password", "Das Passwort stimmt nicht."),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }
}
