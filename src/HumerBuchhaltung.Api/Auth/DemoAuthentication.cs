using System.Security.Claims;
using System.Text.Encodings.Web;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// Demo mode only: every request is treated as coming from one fictitious user, so that the
/// application can be shown and browser-tested without accounts. Never active with real data;
/// startup refuses the demo mode in the Production environment.
/// </summary>
internal sealed class DemoAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Demo";

    private static readonly Guid DemoUserId = new("00000000-0000-7000-8000-00000000d3a0");

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, DemoUserId.ToString()),
                new Claim(ClaimTypes.Email, "demo@example.invalid"),
                new Claim(AppClaimTypes.DisplayName, "Demo-Benutzerin"),
                new Claim(AppClaimTypes.IsAdmin, "true"),
                new Claim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor),
            ],
            SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    // "Sign out" has no meaning in demo mode; the next request is signed in again.
    protected override Task HandleChallengeAsync(AuthenticationProperties properties) => Task.CompletedTask;
}

internal static class DemoAuthenticationExtensions
{
    public static IServiceCollection AddDemoAuthentication(this IServiceCollection services)
    {
        services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = DemoAuthenticationHandler.SchemeName;
                options.DefaultSignOutScheme = DemoAuthenticationHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, DemoAuthenticationHandler>(DemoAuthenticationHandler.SchemeName, null);
        return services;
    }
}
