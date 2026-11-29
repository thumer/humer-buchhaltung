using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Identity;

public static class IdentitySetup
{
    /// <summary>Session length without "stay signed in".</summary>
    public static readonly TimeSpan ShortSession = TimeSpan.FromHours(12);

    /// <summary>Session length with "stay signed in" on a trusted device.</summary>
    public static readonly TimeSpan LongSession = TimeSpan.FromDays(30);

    /// <summary>How long a device stays trusted, so that the second factor is not asked again.</summary>
    public static readonly TimeSpan TrustedDevice = TimeSpan.FromDays(30);

    /// <summary>How long a link for setting a password stays valid.</summary>
    public static readonly TimeSpan PasswordLinkLifetime = TimeSpan.FromHours(24);

    /// <summary>How long a session may go on before it is checked against the database again.</summary>
    public static readonly TimeSpan SessionRecheckInterval = TimeSpan.FromMinutes(5);

    public const int MinimumPasswordLength = 10;
    public const int MaxFailedSignInAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public const int RecoveryCodeCount = 10;

    /// <summary>
    /// Standard claim "authentication methods reference". Identity writes "pwd" after a password
    /// alone and "mfa" once a second factor was presented; data is only served to "mfa" sessions.
    /// </summary>
    public const string AuthenticationMethodClaim = "amr";
    public const string MultiFactor = "mfa";

    public static IServiceCollection AddAppIdentity(this IServiceCollection services, bool requireSecureCookies)
    {
        services
            .AddIdentityCore<AppUser>(ConfigureIdentity)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();

        services.Configure<DataProtectionTokenProviderOptions>(options =>
            options.TokenLifespan = PasswordLinkLifetime);

        services.AddScoped<AccountMailer>();
        services.AddScoped<IUserAdministrationService, UserAdministrationService>();
        services.AddScoped<ISignInService, SignInService>();
        services.AddScoped<IPasswordLinkService, PasswordLinkService>();
        services.AddScoped<ISecondFactorService, SecondFactorService>();
        services.AddScoped<IOwnAccountService, OwnAccountService>();

        // The session is rebuilt from the database at this interval, so that a deactivated
        // account or a changed right takes effect soon. That rebuild must not forget that a
        // second factor was presented.
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = SessionRecheckInterval;
            options.OnRefreshingPrincipal = context =>
            {
                var identity = context.NewPrincipal?.Identities.FirstOrDefault();
                var previous = context.CurrentPrincipal?.FindAll(AuthenticationMethodClaim) ?? [];
                foreach (var claim in previous)
                {
                    if (identity is not null && !identity.HasClaim(claim.Type, claim.Value))
                    {
                        identity.AddClaim(new Claim(claim.Type, claim.Value));
                    }
                }

                return Task.CompletedTask;
            };
        });

        services
            .AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();

        var securePolicy = requireSecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;

        services.ConfigureApplicationCookie(cookie =>
        {
            Harden(cookie, "hb.session", securePolicy);
            cookie.ExpireTimeSpan = LongSession;
            cookie.SlidingExpiration = true;

            // Without "stay signed in" the session ends after a working day at the latest.
            cookie.Events.OnSigningIn = context =>
            {
                if (!context.Properties.IsPersistent)
                {
                    context.Properties.ExpiresUtc ??= TimeProvider.System.GetUtcNow().Add(ShortSession);
                }

                return Task.CompletedTask;
            };

            // This is an API for a single-page app: answer with status codes, never redirect.
            cookie.Events.OnRedirectToLogin = context => Respond(context, StatusCodes.Status401Unauthorized);
            cookie.Events.OnRedirectToAccessDenied = context => Respond(context, StatusCodes.Status403Forbidden);
        });

        // Short-lived: carries the user between the password step and the code step.
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, cookie =>
            Harden(cookie, "hb.signin", securePolicy));

        // Marks a device on which the second factor was presented recently.
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, cookie =>
        {
            Harden(cookie, "hb.device", securePolicy);
            cookie.ExpireTimeSpan = TrustedDevice;
        });

        return services;
    }

    /// <summary>
    /// Identity options shared by the application and by every stand-alone database context.
    /// The schema version decides which tables the model contains.
    /// </summary>
    public static void ConfigureIdentity(IdentityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Version 3 adds the passkey table.
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;

        // Length matters more than character classes; a long passphrase is welcome.
        options.Password.RequiredLength = MinimumPasswordLength;
        options.Password.RequiredUniqueChars = 4;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = MaxFailedSignInAttempts;
        options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;

        options.User.RequireUniqueEmail = true;
    }

    private static void Harden(CookieAuthenticationOptions cookie, string name, CookieSecurePolicy securePolicy)
    {
        cookie.Cookie.Name = name;
        cookie.Cookie.HttpOnly = true;
        cookie.Cookie.SameSite = SameSiteMode.Strict;
        cookie.Cookie.SecurePolicy = securePolicy;
    }

    private static Task Respond(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
