using System.Security.Claims;
using System.Text.Json;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>A passkey as its owner sees it. The ID is the credential ID in Base64url.</summary>
internal sealed record PasskeySummary(string Id, string Name, DateTimeOffset CreatedAt);

internal sealed record PasskeyOptionsRequest(string? Password);

/// <summary><see cref="Credential"/> is what the browser returned from <c>navigator.credentials.create()</c>.</summary>
internal sealed record AddPasskeyRequest(JsonElement Credential, string? Name);

/// <summary><see cref="Credential"/> is what the browser returned from <c>navigator.credentials.get()</c>.</summary>
internal sealed record PasskeyLoginRequest(JsonElement Credential, bool RememberMe);

/// <summary>
/// Passkeys: signing in with the phone's or computer's own unlock (fingerprint, face, PIN)
/// instead of password and code. The device must verify the person, so a passkey counts as
/// a complete sign-in with two factors.
/// </summary>
internal static class PasskeyEndpoints
{
    /// <summary>Signing in with a passkey.</summary>
    public static RouteGroupBuilder MapPasskeyLoginEndpoints(this RouteGroupBuilder api)
    {
        var open = api.MapGroup("/auth/passkey").AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy);

        open.MapPost("/options", async (ISignInService signIn) =>
                Json(await signIn.CreatePasskeyChallengeAsync()))
            .WithName("GetPasskeyLoginOptions")
            .WithSummary("Starts a sign-in with a passkey: returns the challenge for the browser.");

        open.MapPost("/login", LoginAsync)
            .WithName("PasskeyLogin")
            .WithSummary("Completes a sign-in with a passkey.");

        return api;
    }

    /// <summary>The signed-in user's own passkeys.</summary>
    public static RouteGroupBuilder MapOwnPasskeyEndpoints(this RouteGroupBuilder api)
    {
        // No explicit policy: managing passkeys needs a complete session like all data.
        var own = api.MapGroup("/account/passkeys");

        own.MapGet("/", async (ClaimsPrincipal principal, IOwnAccountService account) =>
            {
                var passkeys = principal.FindUserId() is { } userId ? await account.ListPasskeysAsync(userId) : null;
                return passkeys is null
                    ? Results.Unauthorized()
                    : TypedResults.Ok(passkeys.Select(ToSummary).ToArray());
            })
            .WithName("ListPasskeys")
            .WithSummary("Lists the passkeys of the signed-in user.");

        own.MapPost("/options", CreateOptionsAsync)
            .RequireRateLimiting(AuthEndpoints.RateLimitPolicy)
            .WithName("GetPasskeyCreationOptions")
            .WithSummary("Starts adding a passkey after confirming the password: returns the challenge for the browser.");

        own.MapPost("/", AddAsync)
            .WithName("AddPasskey")
            .WithSummary("Stores the passkey the browser created.");

        own.MapDelete("/{id}", RemoveAsync)
            .WithName("RemovePasskey")
            .WithSummary("Removes one passkey of the signed-in user.");

        return api;
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(PasskeyLoginRequest request, ISignInService signIn)
    {
        var outcome = await signIn.SignInWithPasskeyAsync(CredentialJson(request.Credential), request.RememberMe);
        return outcome.Status switch
        {
            SignInStatus.Done => TypedResults.Ok(new LoginResponse(LoginNextStep.Done, new SessionInfo(outcome.User!, true))),
            SignInStatus.Deactivated => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung gesperrt",
                detail: "Der Zugang ist deaktiviert."),
            SignInStatus.Failed => TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung fehlgeschlagen",
                detail: "Dieser Passkey wurde nicht erkannt. Bitte erneut versuchen oder mit Passwort anmelden."),
            _ => throw UnexpectedOutcome.Of(outcome.Status),
        };
    }

    private static async Task<IResult> CreateOptionsAsync(
        PasskeyOptionsRequest request,
        ClaimsPrincipal principal,
        IOwnAccountService account)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return Results.Unauthorized();
        }

        var result = await account.BeginAddPasskeyAsync(userId, request.Password);
        return result.Error switch
        {
            null => Json(result.OptionsJson!),
            OwnAccountError.LockedOut => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorübergehend gesperrt",
                detail: "Zu viele Fehlversuche. Bitte später erneut versuchen."),
            OwnAccountError.WrongPassword => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["password"] = ["Das Passwort stimmt nicht."] },
                title: "Der Passkey wurde nicht angelegt."),
            OwnAccountError.TooManyPasskeys => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Zu viele Passkeys",
                detail: $"Es sind höchstens {PasskeyRules.MaxPasskeysPerUser} Passkeys möglich. Bitte zuerst einen entfernen."),
            OwnAccountError.UnknownUser => Results.Unauthorized(),
            _ => throw UnexpectedOutcome.Of(result.Error),
        };
    }

    private static async Task<Results<Ok<PasskeySummary>, ProblemHttpResult, UnauthorizedHttpResult>> AddAsync(
        AddPasskeyRequest request,
        ClaimsPrincipal principal,
        IOwnAccountService account,
        CancellationToken cancellationToken)
    {
        if (principal.FindUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await account.AddPasskeyAsync(userId, CredentialJson(request.Credential), request.Name, cancellationToken);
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

    private static async Task<Results<NoContent, NotFound, UnauthorizedHttpResult>> RemoveAsync(
        string id,
        ClaimsPrincipal principal,
        IOwnAccountService account)
    {
        if (principal.FindUserId() is not { } userId)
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

    /// <summary>
    /// What the browser sent, as text. A request without the property binds to an empty element,
    /// whose text cannot be read: that is passed on as "nothing sent", which the service refuses.
    /// </summary>
    private static string? CredentialJson(JsonElement credential) =>
        credential.ValueKind == JsonValueKind.Undefined ? null : credential.GetRawText();

    private static PasskeySummary ToSummary(PasskeyInfo passkey) => new(passkey.Id, passkey.Name, passkey.CreatedAt);

    private static ContentHttpResult Json(string json) => TypedResults.Content(json, "application/json");
}
