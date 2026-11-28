using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Users;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var appOptions = builder.Configuration.GetSection(AppOptions.SectionName).Get<AppOptions>() ?? new AppOptions();
var isDemo = appOptions.Mode == OperatingMode.Demo;
if (isDemo && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("The demo mode signs everyone in automatically and must not run in the Production environment.");
}

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services
    .AddOptions<AppOptions>()
    .Bind(builder.Configuration.GetSection(AppOptions.SectionName));

var hasDatabase = builder.Services.AddInfrastructure(
    builder.Configuration,
    requireSecureCookies: !builder.Environment.IsDevelopment());

if (isDemo)
{
    builder.Services.AddDemoAuthentication();
    builder.Services.AddDemoUserAdministration();
}
else if (!hasDatabase)
{
    throw new InvalidOperationException(
        "No database is configured. Set ConnectionStrings:Database, or start with the 'demo' launch profile.");
}

// A passkey is bound to the domain it was created for. In production that domain comes from
// the configured address, never from request headers; locally the request's host is used.
if (Uri.TryCreate(appOptions.PublicUrl, UriKind.Absolute, out var publicUrl))
{
    builder.Services.Configure<IdentityPasskeyOptions>(options => options.ServerDomain = publicUrl.Host);
}

// Data is only served to sessions that presented a second factor. That is the fallback for
// every endpoint; the few exceptions (health, sign-in, setting up the second factor) say so explicitly.
var fullSession = new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .RequireClaim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor)
    .Build();
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(fullSession)
    .SetFallbackPolicy(fullSession)
    .AddPolicy(AuthPolicies.AnySession, policy => policy.RequireAuthenticatedUser())
    .AddPolicy(AuthPolicies.Admin, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor)
        .RequireClaim(AppClaimTypes.IsAdmin, "true"));

// Slows down guessing of passwords and flooding of the mailbox with reset links.
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy(AuthEndpoints.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = appOptions.AuthRequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}
else
{
    app.UseExceptionHandler();
    app.UseHttpsRedirection();
}

// After publishing, the built React app lives in wwwroot.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api").AddEndpointFilter<WebClientHeaderFilter>();

// Public on purpose: used by the App Service health check and the deployment workflow.
// It reveals only whether the application works and which build is running.
api.MapGet("/health", async (IOptions<AppOptions> options, IDatabaseStatus database, CancellationToken cancellationToken) =>
    {
        var state = await database.CheckAsync(cancellationToken);
        var healthy = state == DatabaseState.Reachable
            || (state == DatabaseState.NotConfigured && options.Value.Mode == OperatingMode.Demo);
        return new HealthResponse(healthy ? "ok" : "degraded", AppVersion.Current);
    })
    .AllowAnonymous()
    .WithName("GetHealth")
    .WithSummary("Reports whether the application and its database work, and which version is running.");

api.MapSessionEndpoints();
if (!isDemo)
{
    api.MapAccountEndpoints();
    api.MapPasskeyEndpoints();
}
else
{
    api.MapDemoPasskeyEndpoints(app.Services.GetRequiredService<TimeProvider>());
}

api.MapUserEndpoints();

// Unknown API paths return 404 instead of the web app.
api.MapFallback(() => Results.Problem(statusCode: StatusCodes.Status404NotFound)).AllowAnonymous();

// Every other path belongs to the web app (client-side routing).
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

internal sealed record HealthResponse(string Status, string Version);

internal static class AppVersion
{
    public static string Current { get; } =
        typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
}

/// <summary>Entry point, visible to the integration tests.</summary>
public partial class Program;
