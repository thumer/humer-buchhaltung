using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// The Assistent: the connection to the model (Azure when set up, else „not set up“) under its key, the metered model every
/// caller gets, the use per Mandant, the tools and the service.
/// </summary>
internal static class AssistentSetup
{
    private const string HttpClientName = "assistent-modell";

    public static IServiceCollection AddAssistent(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AssistentOptions.SectionName);

        // Wrong limits or a half setup stop the start with the reason, instead of failing quietly at the first question.
        services.AddOptions<AssistentOptions>()
            .Bind(section)
            .Validate(eingestellt => eingestellt.Fehler().Count == 0, "The settings of section Assistent are invalid; see AssistentOptions.Fehler.")
            .ValidateOnStart();

        const string Schluessel = AssistentModellAnbindung.Schluessel;
        if (section.Get<AssistentOptions>() is { IsConfigured: true })
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());

            // No redirects: the token goes to the configured endpoint only.
            services.AddHttpClient(HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddKeyedTransient<IAssistentModell>(Schluessel, (provider, _) => new AzureOpenAiAssistentModell(
                provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
                provider.GetRequiredService<TokenCredential>(),
                provider.GetRequiredService<IOptions<AssistentOptions>>(),
                provider.GetRequiredService<ILogger<AzureOpenAiAssistentModell>>()));
        }
        else
        {
            services.AddKeyedSingleton<IAssistentModell, NichtEingerichtetesAssistentModell>(Schluessel);
        }

        // What every caller gets: the model behind the monthly limit of the open Mandant, with every call recorded.
        services.AddScoped<AssistentVerbrauchService>();
        services.AddScoped<IAssistentVerbrauchService>(provider => provider.GetRequiredService<AssistentVerbrauchService>());
        services.AddScoped<IAssistentModell, GemessenesAssistentModell>();

        // Every tool only reads, and only the open Mandant, through the services of the application.
        services.AddScoped<IAssistentWerkzeug, BuchungenSuchenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, BuchungLesenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, EingangLesenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, BelegeSuchenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, BelegLesenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, StammdatenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, EinnahmenAusgabenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, UvaWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, AnlagenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, OffenePunkteWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, RechnungenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, VermittlungsfaelleWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, FahrtenEigenverbrauchWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, SteuerprofilWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, PruefhinweiseWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, VeranlagungWerkzeug>();

        // These two only draft a card; a person takes it over or not.
        services.AddScoped<IAssistentWerkzeug, BuchungVorschlagenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, KategorieAendernWerkzeug>();

        services.AddScoped<IAssistentService, AssistentService>();

        // Steuerwissen: Unterlagen, their preparation in the background, and the tool that searches them.
        services.AddScoped<Application.Steuerwissen.ISteuerwissenService, Steuerwissen.SteuerwissenService>();
        services.AddSingleton<Steuerwissen.UnterlagenWarteschlange>();
        services.AddScoped<Steuerwissen.UnterlagenEinbettung>();
        services.AddHostedService<Steuerwissen.UnterlagenVorbereitung>();
        services.AddScoped<IAssistentWerkzeug, SteuerwissenWerkzeug>();
        Steuerwissen.Texterkennung.TexterkennungSetup.AddTexterkennung(services, configuration);
        return services;
    }

    /// <summary>Demo mode: the stand-in instead of any connection outside; the metered model stays in front of it.</summary>
    public static IServiceCollection AddDemoAssistent(this IServiceCollection services)
    {
        services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
        Steuerwissen.Texterkennung.TexterkennungSetup.AddDemoTexterkennung(services);
        return services.AddKeyedSingleton<IAssistentModell, DemoAssistentModell>(AssistentModellAnbindung.Schluessel);
    }
}
