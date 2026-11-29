using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HumerBuchhaltung.Api.Auth;

public sealed record EnableSecondFactorRequest(string? Code);

public sealed record SecondFactorSetup(string SharedKey, string AuthenticatorUri);

public sealed record RecoveryCodes(IReadOnlyList<string> Codes);

public sealed record RecoveryCodeCount(int Remaining);

/// <summary>Setting up the authenticator app and looking after the recovery codes.</summary>
[SignInStep]
[Route("api/auth/second-factor")]
public sealed class SecondFactorController(ISecondFactorService secondFactor) : ApiController
{
    // Reachable with a password-only session: this is where the second factor gets set up.
    [HttpGet("setup", Name = "GetSecondFactorSetup")]
    [Authorize(Policy = AuthPolicies.AnySession)]
    [EndpointSummary("Returns the key to add to an authenticator app.")]
    public async Task<Results<Ok<SecondFactorSetup>, ProblemHttpResult>> GetSetupAsync()
    {
        if (User.FindUserId() is not { } userId)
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

    // Reachable with a password-only session: this is where the second factor gets set up.
    [HttpPost("enable", Name = "EnableSecondFactor")]
    [Authorize(Policy = AuthPolicies.AnySession)]
    [EnableRateLimiting(AuthRateLimit.Policy)]
    [EndpointSummary("Confirms the authenticator app with a first code and returns the recovery codes.")]
    public async Task<Results<Ok<RecoveryCodes>, ProblemHttpResult, ValidationProblem>> EnableAsync(EnableSecondFactorRequest request)
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await secondFactor.EnableAsync(userId, request.Code);
        return result.Error switch
        {
            null => TypedResults.Ok(new RecoveryCodes(result.RecoveryCodes)),
            SecondFactorError.AlreadySetUp => AlreadySetUp(),
            SecondFactorError.WrongCode => InvalidInput.WithTitle(
                "Die Authenticator-App wurde nicht bestätigt.",
                "code",
                "Der Code stimmt nicht. Bitte den aktuellen sechsstelligen Code aus der App eingeben."),
            SecondFactorError.UnknownUser => TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    // No explicit policy: like all data, this needs a session with the second factor.
    [HttpGet("recovery-codes", Name = "CountRecoveryCodes")]
    [EndpointSummary("Returns how many unused recovery codes are left.")]
    public async Task<Results<Ok<RecoveryCodeCount>, UnauthorizedHttpResult>> CountRecoveryCodesAsync()
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        return await secondFactor.CountRecoveryCodesAsync(userId) is { } remaining
            ? TypedResults.Ok(new RecoveryCodeCount(remaining))
            : TypedResults.Unauthorized();
    }

    private static ProblemHttpResult AlreadySetUp() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Bereits eingerichtet",
            detail: "Für diesen Zugang ist der zweite Faktor schon eingerichtet.");
}
