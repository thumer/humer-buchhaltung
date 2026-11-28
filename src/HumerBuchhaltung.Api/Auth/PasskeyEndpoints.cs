using System.Buffers.Text;
using System.Security.Claims;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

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
    public const int MaxPasskeysPerUser = 10;
    public const int NameMaxLength = 60;

    private const string DefaultName = "Passkey";

    public static RouteGroupBuilder MapPasskeyEndpoints(this RouteGroupBuilder api)
    {
        var open = api.MapGroup("/auth/passkey").AllowAnonymous().RequireRateLimiting(AuthEndpoints.RateLimitPolicy);

        open.MapPost("/options", async (SignInManager<AppUser> signIn) =>
                Json(await signIn.MakePasskeyRequestOptionsAsync(null)))
            .WithName("GetPasskeyLoginOptions")
            .WithSummary("Starts a sign-in with a passkey: returns the challenge for the browser.");

        open.MapPost("/login", LoginAsync)
            .WithName("PasskeyLogin")
            .WithSummary("Completes a sign-in with a passkey.");

        // No explicit policy: managing passkeys needs a complete session like all data.
        var own = api.MapGroup("/account/passkeys");

        own.MapGet("/", async (ClaimsPrincipal principal, UserManager<AppUser> users) =>
            {
                var user = await users.GetUserAsync(principal);
                return user is null
                    ? Results.Unauthorized()
                    : TypedResults.Ok(await ListAsync(users, user));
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

    /// <summary>Demo mode has no accounts: the page shows fictitious passkeys and changes nothing.</summary>
    public static RouteGroupBuilder MapDemoPasskeyEndpoints(this RouteGroupBuilder api, TimeProvider time)
    {
        var own = api.MapGroup("/account/passkeys");

        own.MapGet("/", () => TypedResults.Ok(new[]
        {
            new PasskeySummary("ZGVtby0x", "Handy", time.GetUtcNow().AddDays(-30)),
            new PasskeySummary("ZGVtby0y", "Laptop im Büro", time.GetUtcNow().AddDays(-3)),
        }));
        own.MapPost("/options", NotInDemo);
        own.MapPost("/", NotInDemo);
        own.MapDelete("/{id}", NotInDemo);
        return api;

        static ProblemHttpResult NotInDemo() => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Im Demo-Modus nicht möglich",
            detail: "Im Demo-Modus gibt es keine echten Zugänge; Passkeys lassen sich hier nur ansehen.");
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> LoginAsync(
        PasskeyLoginRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        TimeProvider time)
    {
        var assertion = await TryAsync(() => signIn.PerformPasskeyAssertionAsync(request.Credential.GetRawText()));
        if (assertion is not { Succeeded: true })
        {
            return Failed();
        }

        var user = assertion.User;

        // The handler already insists on user verification; this guards the rule "a passkey
        // counts as two factors" against a changed configuration.
        if (!assertion.Passkey.IsUserVerified)
        {
            return Failed();
        }

        // A deactivated account stays closed. A lock after wrong passwords does not apply:
        // otherwise anyone could keep the owner out by typing wrong passwords.
        if (user.IsDeactivatedAt(time.GetUtcNow()))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung gesperrt",
                detail: "Der Zugang ist deaktiviert.");
        }

        // Stores the new signature counter, which exposes a copied passkey.
        await users.AddOrUpdatePasskeyAsync(user, assertion.Passkey);
        await signIn.SignInWithClaimsAsync(user, request.RememberMe, [AuthEndpoints.MultiFactorClaim()]);
        await AuthEndpoints.RecordSignInAsync(users, user, time);
        return TypedResults.Ok(new LoginResponse(LoginNextStep.Done, new SessionInfo(AuthEndpoints.ToCurrentUser(user), true)));

        static ProblemHttpResult Failed() => TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Anmeldung fehlgeschlagen",
            detail: "Dieser Passkey wurde nicht erkannt. Bitte erneut versuchen oder mit Passwort anmelden.");
    }

    private static async Task<IResult> CreateOptionsAsync(
        PasskeyOptionsRequest request,
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        // Without the password, anyone at an unlocked computer could add their own passkey
        // and keep access for good.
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
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["password"] = ["Das Passwort stimmt nicht."] },
                title: "Der Passkey wurde nicht angelegt.");
        }

        if ((await users.GetPasskeysAsync(user)).Count >= MaxPasskeysPerUser)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Zu viele Passkeys",
                detail: $"Es sind höchstens {MaxPasskeysPerUser} Passkeys möglich. Bitte zuerst einen entfernen.");
        }

        var options = await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
        {
            Id = user.Id.ToString(),
            Name = user.Email ?? user.UserName ?? string.Empty,
            DisplayName = user.DisplayName,
        });
        return Json(options);
    }

    private static async Task<Results<Ok<PasskeySummary>, ProblemHttpResult, UnauthorizedHttpResult>> AddAsync(
        AddPasskeyRequest request,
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

        var attestation = await TryAsync(() => signIn.PerformPasskeyAttestationAsync(request.Credential.GetRawText()));

        // The challenge was issued for exactly one user; a passkey for anyone else is refused.
        if (attestation is not { Succeeded: true } || attestation.UserEntity.Id != user.Id.ToString())
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Passkey nicht angelegt",
                detail: "Der Passkey konnte nicht angelegt werden. Bitte den Vorgang neu beginnen.");
        }

        var passkey = attestation.Passkey;
        var name = request.Name?.Trim();
        passkey.Name = string.IsNullOrEmpty(name) ? DefaultName : name[..Math.Min(name.Length, NameMaxLength)];

        var result = await users.AddOrUpdatePasskeyAsync(user, passkey);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"The passkey could not be stored: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }

        try
        {
            await mailer.SendPasskeyAddedNoticeAsync(user, passkey.Name, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The passkey exists; a failing e-mail service must not undo that.
            AuthLog.NoticeFailed(loggerFactory.CreateLogger(typeof(PasskeyEndpoints)), user.Id, exception);
        }

        return TypedResults.Ok(ToSummary(passkey));
    }

    private static async Task<Results<NoContent, NotFound, UnauthorizedHttpResult>> RemoveAsync(
        string id,
        ClaimsPrincipal principal,
        UserManager<AppUser> users)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        // Looked up within the signed-in user's passkeys only: nobody removes someone else's.
        if (!Base64Url.IsValid(id) || await users.GetPasskeyAsync(user, Base64Url.DecodeFromChars(id)) is not { } passkey)
        {
            return TypedResults.NotFound();
        }

        await users.RemovePasskeyAsync(user, passkey.CredentialId);
        return TypedResults.NoContent();
    }

    private static async Task<PasskeySummary[]> ListAsync(UserManager<AppUser> users, AppUser user) =>
        [.. (await users.GetPasskeysAsync(user)).OrderBy(passkey => passkey.CreatedAt).Select(ToSummary)];

    private static PasskeySummary ToSummary(UserPasskeyInfo passkey) =>
        new(Base64Url.EncodeToString(passkey.CredentialId), passkey.Name ?? DefaultName, passkey.CreatedAt);

    private static ContentHttpResult Json(string json) => TypedResults.Content(json, "application/json");

    /// <summary>
    /// Runs a passkey ceremony step. Identity throws when the step has no challenge to answer
    /// (expired, already used, or never requested); for the caller that is simply a failure.
    /// </summary>
    private static async Task<T?> TryAsync<T>(Func<Task<T>> step)
        where T : class
    {
        try
        {
            return await step();
        }
        catch (Exception exception) when (exception is InvalidOperationException or PasskeyException or JsonException)
        {
            return null;
        }
    }
}
