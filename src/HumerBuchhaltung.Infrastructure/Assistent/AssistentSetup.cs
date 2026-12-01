using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>The Assistent: its model (Azure when set up, else „not set up“), its tools and its service.</summary>
internal static class AssistentSetup
{
    public static IServiceCollection AddAssistent(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AssistentOptions.SectionName);
        services.Configure<AssistentOptions>(section);
        if (section.Get<AssistentOptions>() is { IsConfigured: true })
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());

            // No redirects: the token goes to the configured endpoint only.
            services.AddHttpClient<IAssistentModell, AzureOpenAiAssistentModell>(client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        }
        else
        {
            services.AddSingleton<IAssistentModell, NichtEingerichtetesAssistentModell>();
        }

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

        // These two only draft a card; a person takes it over or not.
        services.AddScoped<IAssistentWerkzeug, BuchungVorschlagenWerkzeug>();
        services.AddScoped<IAssistentWerkzeug, KategorieAendernWerkzeug>();

        services.AddScoped<IAssistentService, AssistentService>();
        return services;
    }

    /// <summary>Demo mode: the stand-in instead of any model outside.</summary>
    public static IServiceCollection AddDemoAssistent(this IServiceCollection services)
    {
        services.RemoveAll<IAssistentModell>();
        return services.AddSingleton<IAssistentModell, DemoAssistentModell>();
    }
}
