using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

/// <param name="Email">The address the person signs in with.</param>
/// <param name="SendTo">
/// Where the link should go, typed out in full: the address of the account or its second address.
/// Without it the link goes to the address of the account.
/// </param>
public sealed record ForgotPasswordRequest(string? Email, string? SendTo = null);

public sealed record PasswordLinkOptionsRequest(string? Email);

/// <summary>The addresses a password link can be sent to, shortened so that only their owner recognises them.</summary>
public sealed record PasswordLinkOptions(IReadOnlyList<string> Addresses);

/// <param name="ResetSecondFactor">
/// Also removes authenticator app, recovery codes and passkeys: for someone who lost the phone.
/// </param>
public sealed record SetPasswordRequest(string? Email, string? Token, string? NewPassword, bool ResetSecondFactor = false);

/// <summary>Forgotten password: a link by e-mail, and setting a new password with it.</summary>
/// <remarks>
/// Open to everyone on purpose: whoever forgot the password has no session. Rate-limited against
/// guessing tokens and flooding mailboxes. No answer may tell whether an address exists.
/// </remarks>
[SignInStep]
[Route("api/auth/password")]
[AllowAnonymous]
[EnableRateLimiting(AuthRateLimit.Policy)]
public sealed class PasswordLinkController(IPasswordLinkService passwordLinks, IOptions<AppOptions> options) : ApiController
{
    /// <summary>
    /// Shows, shortened, where a password link for this sign-in address can go. For an address
    /// nobody signs in with, the answer looks like that of an account without a second address:
    /// the typed address itself, shortened. An account with a second address shows two entries;
    /// that much the answer gives away, as the price of the hint (decision of 29.11.2026).
    /// </summary>
    [HttpPost("options", Name = "GetPasswordLinkOptions")]
    [EndpointSummary("Shows, shortened, the addresses a password link for this sign-in address can be sent to.")]
    public async Task<Ok<PasswordLinkOptions>> GetOptionsAsync(PasswordLinkOptionsRequest request) =>
        TypedResults.Ok(new PasswordLinkOptions(await passwordLinks.GetMaskedRecipientsAsync(request.Email)));

    [HttpPost("forgot", Name = "ForgotPassword")]
    [EndpointSummary("Sends a link for setting a new password, if the address belongs to the account.")]
    public async Task<NoContent> ForgotAsync(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        // The answer is the same whether or not the address is known, and whether or not a link was sent.
        await passwordLinks.RequestAsync(request.Email, request.SendTo, HttpContext.PublicBaseUrl(options.Value), cancellationToken);
        return TypedResults.NoContent();
    }

    [HttpPost("set", Name = "SetPassword")]
    [EndpointSummary("Sets a new password using the token from the e-mailed link.")]
    public async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> SetAsync(
        SetPasswordRequest request,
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
            SetPasswordError.PasswordRejected => InvalidInput.WithTitle(
                "Das Passwort wurde nicht übernommen.",
                "newPassword",
                AccountAnswers.PasswordMessages(result.Problems)),
            SetPasswordError.InvalidLink => TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Link ungültig",
                detail: "Der Link ist ungültig oder abgelaufen. Bitte einen neuen Link anfordern."),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }
}
