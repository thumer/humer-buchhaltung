using System.Reflection;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Infrastructure;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services
    .AddOptions<AppOptions>()
    .Bind(builder.Configuration.GetSection(AppOptions.SectionName));
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseExceptionHandler();
    app.UseHttpsRedirection();
}

// After publishing, the built React app lives in wwwroot.
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

api.MapGet("/health", async (IOptions<AppOptions> options, IDatabaseStatus database, CancellationToken cancellationToken) =>
        new HealthResponse(
            "ok",
            AppVersion.Current,
            options.Value.Mode,
            await database.CheckAsync(cancellationToken)))
    .WithName("GetHealth")
    .WithSummary("Reports that the application is running, its version, operating mode and database state.");

// Unknown API paths return 404 instead of the web app.
api.MapFallback(() => Results.Problem(statusCode: StatusCodes.Status404NotFound));

// Every other path belongs to the web app (client-side routing).
app.MapFallbackToFile("index.html");

app.Run();

internal sealed record HealthResponse(string Status, string Version, OperatingMode Mode, DatabaseState Database);

internal static class AppVersion
{
    public static string Current { get; } =
        typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";
}

/// <summary>Entry point, visible to the integration tests.</summary>
public partial class Program;
