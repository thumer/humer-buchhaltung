using System.Reflection;
using HumerBuchhaltung.Application;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services
    .AddOptions<AnwendungsOptionen>()
    .Bind(builder.Configuration.GetSection(AnwendungsOptionen.Abschnitt));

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

// Die gebaute React-Oberfläche liegt nach dem Veröffentlichen in wwwroot.
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

api.MapGet("/zustand", (IOptions<AnwendungsOptionen> optionen) =>
        new Zustand("ok", Programmversion.Aktuell, optionen.Value.Modus.ToString()))
    .WithName("ZustandLesen")
    .WithSummary("Meldet, ob die Anwendung läuft, in welcher Version und in welchem Betriebsmodus.");

// Unbekannte API-Pfade liefern 404 und nicht die Oberfläche.
api.MapFallback(() => Results.Problem(statusCode: StatusCodes.Status404NotFound));

// Alle anderen Pfade gehören der Oberfläche (Routing im Browser).
app.MapFallbackToFile("index.html");

app.Run();

/// <summary>Antwort der Zustandsabfrage.</summary>
internal sealed record Zustand(string Status, string Version, string Modus);

internal static class Programmversion
{
    public static string Aktuell { get; } =
        typeof(Programmversion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unbekannt";
}

/// <summary>Einstiegspunkt, sichtbar für die Integrationstests.</summary>
public partial class Program;
