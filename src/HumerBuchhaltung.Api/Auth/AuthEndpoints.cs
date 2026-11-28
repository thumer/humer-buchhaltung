using System.Security.Claims;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

internal sealed record LoginRequest(string? Email, string? Password, bool RememberMe);

internal sealed record ForgotPasswordRequest(string? Email);

internal sealed record SetPasswordRequest(string? Email, string? Token, string? NewPassword);

internal static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    /// <summary>Path of the page in the web app where a password is set; the token travels in the URL fragment.</summary>
    public const string SetPasswordPath = "/passwort-setzen";

    // Accounts locked further ahead than this were deactivated on purpose, not by failed attempts.
    private static readonly TimeSpan DeactivatedThreshold = TimeSpan.FromDays(365);

    /// <summary>Endpoints that only need the session: who am I, sign out.</summary>
    public static RouteGroupBuilder MapSessionEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");

        auth.MapGet("/me", (ClaimsPrincipal principal) => TypedResults.Ok(principal.ToCurrentUser()))
            .WithName("GetCurrentUser")
            .WithSummary("Returns the signed-in user.");

        auth.MapPost("/logout", async (HttpContext context) =>
            {
                await context.SignOutAsync();
                return TypedResults.NoContent();
            })
            .WithName("Logout")
            .WithSummary("Ends the session.");

        return api;
    }

    /// <summary>Endpoints that need the user database: sign in and set a password.</summary>
    public static RouteGroupBuilder MapPasswordEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/login", LoginAsync)
            .WithName("Login")
            .WithSummary("Signs in with e-mail address and password.");

        auth.MapPost("/password/forgot", ForgotPasswordAsync)
            .WithName("ForgotPassword")
            .WithSummary("Sends a link for setting a new password, if the address belongs to an account.");

        auth.MapPost("/password/set", SetPasswordAsync)
            .WithName("SetPassword")
            .WithSummary("Sets a new password using the token from the e-mailed link.");

        return api;
    }

    private static async Task<Results<Ok<CurrentUser>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        TimeProvider time)
    {
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return SignInFailed();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Anmeldung gesperrt",
                detail: "Zu viele Fehlversuche oder der Zugang ist deaktiviert. Bitte später erneut versuchen.");
        }

        if (!result.Succeeded)
        {
            return SignInFailed();
        }

        var now = time.GetUtcNow();
        user.LastSignInAt = now;
        await users.UpdateAsync(user);

        // Without "stay signed in" the session ends after a working day at the latest;
        // with it, the long lifetime of the cookie configuration applies.
        var properties = new AuthenticationProperties
        {
            IsPersistent = request.RememberMe,
            ExpiresUtc = request.RememberMe ? null : now.Add(IdentitySetup.ShortSession),
        };
        await signIn.SignInAsync(user, properties);

        return TypedResults.Ok(new CurrentUser(user.Id, user.Email ?? string.Empty, user.DisplayName, user.IsAdmin));
    }

    private static async Task<NoContent> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        IEmailSender email,
        IOptions<AppOptions> options,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // The answer is the same whether or not the address is known.
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user?.Email is null || IsDeactivated(user, time))
        {
            return TypedResults.NoContent();
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var baseUrl = options.Value.PublicUrl?.TrimEnd('/')
            ?? $"{context.Request.Scheme}://{context.Request.Host}";

        // The token is placed in the fragment so that it never reaches server or proxy logs.
        var link = $"{baseUrl}{SetPasswordPath}#email={Uri.EscapeDataString(user.Email)}&token={Uri.EscapeDataString(token)}";
        var hours = (int)IdentitySetup.PasswordLinkLifetime.TotalHours;
        var body =
            $"""
             Guten Tag,

             für diese Adresse wurde angefordert, ein Passwort für die Humer Buchhaltung festzulegen.
             Über diesen Link kann das Passwort gesetzt werden:

             {link}

             Der Link gilt {hours} Stunden und nur einmal.
             Wer das nicht angefordert hat, kann diese Nachricht ignorieren; es ändert sich nichts.
             """;

        await email.SendAsync(
            new EmailMessage(user.Email, "Passwort für die Humer Buchhaltung festlegen", body),
            cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> SetPasswordAsync(
        SetPasswordRequest request,
        UserManager<AppUser> users,
        TimeProvider time)
    {
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || string.IsNullOrEmpty(request.Token) || IsDeactivated(user, time))
        {
            return InvalidLink();
        }

        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword ?? string.Empty);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                return InvalidLink();
            }

            var messages = result.Errors.Select(PasswordMessage).Distinct().ToArray();
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["newPassword"] = messages },
                title: "Das Passwort wurde nicht übernommen.");
        }

        // Following the link proved control of the mailbox; earlier failed attempts no longer count.
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await users.ResetAccessFailedCountAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        return TypedResults.NoContent();
    }

    private static bool IsDeactivated(AppUser user, TimeProvider time) =>
        user.LockoutEnd is { } end && end > time.GetUtcNow().Add(DeactivatedThreshold);

    private static ProblemHttpResult SignInFailed() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Anmeldung fehlgeschlagen",
            detail: "E-Mail-Adresse oder Passwort stimmen nicht.");

    private static ProblemHttpResult InvalidLink() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Link ungültig",
            detail: "Der Link ist ungültig oder abgelaufen. Bitte einen neuen Link anfordern.");

    private static string PasswordMessage(IdentityError error) => error.Code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) =>
            $"Das Passwort muss mindestens {IdentitySetup.MinimumPasswordLength} Zeichen lang sein.",
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) =>
            "Das Passwort muss mindestens vier verschiedene Zeichen enthalten.",
        _ => "Das Passwort erfüllt die Anforderungen nicht.",
    };
}
