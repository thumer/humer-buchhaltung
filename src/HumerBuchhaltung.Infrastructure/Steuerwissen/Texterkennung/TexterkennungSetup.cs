using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>
/// The text recognition of scanned Unterlagen: Azure AI Content Understanding on the resource of the Belegerkennung when
/// that is set up and <see cref="AssistentOptions.TexterkennungEnabled"/> is on, else „not set up“.
/// </summary>
internal static class TexterkennungSetup
{
    public static IServiceCollection AddTexterkennung(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<UnterlagenTexterkennung>();
        var verbindung = configuration.GetSection(BelegerkennungOptions.SectionName).Get<BelegerkennungOptions>();
        var assistent = configuration.GetSection(AssistentOptions.SectionName).Get<AssistentOptions>() ?? new AssistentOptions();
        if (verbindung is { IsConfigured: true } && assistent.TexterkennungEnabled)
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());

            // No redirects: the token goes to the configured endpoint only. The time limit is the recognition's own.
            services.AddHttpClient<ITexterkennung, ContentUnderstandingTexterkennung>(client => client.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        }
        else
        {
            services.AddSingleton<ITexterkennung, NichtEingerichteteTexterkennung>();
        }

        return services;
    }

    /// <summary>Demo mode: the stand-in with invented text instead of any connection outside.</summary>
    public static IServiceCollection AddDemoTexterkennung(this IServiceCollection services)
    {
        services.RemoveAll<ITexterkennung>();
        return services.AddSingleton<ITexterkennung, DemoTexterkennung>();
    }
}
