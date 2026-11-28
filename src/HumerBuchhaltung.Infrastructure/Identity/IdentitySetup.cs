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

    /// <summary>How long a link for setting a password stays valid.</summary>
    public static readonly TimeSpan PasswordLinkLifetime = TimeSpan.FromHours(24);

    public const int MinimumPasswordLength = 12;
    public const int MaxFailedSignInAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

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

        services
            .AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();

        services.ConfigureApplicationCookie(cookie =>
        {
            cookie.Cookie.Name = "hb.session";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Strict;
            cookie.Cookie.SecurePolicy = requireSecureCookies
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
            cookie.ExpireTimeSpan = LongSession;
            cookie.SlidingExpiration = true;

            // This is an API for a single-page app: answer with status codes, never redirect.
            cookie.Events.OnRedirectToLogin = context => Respond(context, StatusCodes.Status401Unauthorized);
            cookie.Events.OnRedirectToAccessDenied = context => Respond(context, StatusCodes.Status403Forbidden);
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

    private static Task Respond(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
