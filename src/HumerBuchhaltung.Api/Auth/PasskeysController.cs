using System.Text.Json;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>A passkey as its owner sees it. The ID is the credential ID in Base64url.</summary>
public sealed record PasskeySummary(string Id, string Name, DateTimeOffset CreatedAt);

public sealed record PasskeyOptionsRequest(string? Password);

/// <summary><see cref="Credential"/> is what the browser returned from <c>navigator.credentials.create()</c>.</summary>
public sealed record AddPasskeyRequest(JsonElement Credential, string? Name);

/// <summary>The signed-in user's own passkeys. Adding one needs the password as well.</summary>
/// <remarks>No explicit policy: managing passkeys needs a complete session like all data.</remarks>
[Route("api/account/passkeys")]
public sealed class PasskeysController(IOwnAccountService account) : ApiController
{
    [HttpGet(Name = "ListPasskeys")]
    [EndpointSummary("Lists the passkeys of the signed-in user.")]
    public async Task<Results<Ok<PasskeySummary[]>, UnauthorizedHttpResult>> ListAsync()
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        return await account.ListPasskeysAsync(userId) is { } passkeys
            ? TypedResults.Ok(passkeys.Select(ToSummary).ToArray())
            : TypedResults.Unauthorized();
    }

    [HttpPost("options", Name = "GetPasskeyCreationOptions")]
    [EnableRateLimiting(AuthRateLimit.Policy)]
    [EndpointSummary("Starts adding a passkey after confirming the password: returns the challenge for the browser.")]
    public async Task<Results<ContentHttpResult, ProblemHttpResult, ValidationProblem, UnauthorizedHttpResult>> CreateOptionsAsync(
        PasskeyOptionsRequest request)
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.BeginAddPasskeyAsync(userId, request.Password);
        return result.Error switch
        {
            null => PasskeyJson.Answer(result.OptionsJson!),
            OwnAccountError.LockedOut => AccountAnswers.LockedOut(),
            OwnAccountError.WrongPassword => InvalidInput.WithTitle("Der Passkey wurde nicht angelegt.", "password", "Das Passwort stimmt nicht."),
            OwnAccountError.TooManyPasskeys => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Zu viele Passkeys",
                detail: $"Es sind höchstens {PasskeyRules.MaxPasskeysPerUser} Passkeys möglich. Bitte zuerst einen entfernen."),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    [HttpPost(Name = "AddPasskey")]
    [EndpointSummary("Stores the passkey the browser created.")]
    public async Task<Results<Ok<PasskeySummary>, ProblemHttpResult, UnauthorizedHttpResult>> AddAsync(
        AddPasskeyRequest request,
        CancellationToken cancellationToken)
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.AddPasskeyAsync(userId, PasskeyJson.Credential(request.Credential), request.Name, cancellationToken);
        return result.Error switch
        {
            null => TypedResults.Ok(ToSummary(result.Passkey!)),
            OwnAccountError.PasskeyRejected => TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Passkey nicht angelegt",
                detail: "Der Passkey konnte nicht angelegt werden. Bitte den Vorgang neu beginnen."),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    [HttpDelete("{id}", Name = "RemovePasskey")]
    [EndpointSummary("Removes one passkey of the signed-in user.")]
    public async Task<Results<NoContent, NotFound, UnauthorizedHttpResult>> RemoveAsync(string id)
    {
        if (User.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var error = await account.RemovePasskeyAsync(userId, id);
        return error switch
        {
            null => TypedResults.NoContent(),
            OwnAccountError.PasskeyNotFound => TypedResults.NotFound(),
            OwnAccountError.UnknownUser => TypedResults.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(error),
        };
    }

    private static PasskeySummary ToSummary(PasskeyInfo passkey) => new(passkey.Id, passkey.Name, passkey.CreatedAt);
}
