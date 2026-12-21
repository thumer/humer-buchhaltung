using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// The Postfachimport: its settings, what it reaches outside, the pre-check, and the services of the administration and of
/// a Mandant.
/// </summary>
internal static class PostfachSetup
{
    public static IServiceCollection AddPostfach(this IServiceCollection services, IConfiguration configuration)
    {
        // A half setup stops the start with the reason, instead of failing quietly at the first fetch.
        services.AddOptions<PostfachOptions>()
            .Bind(configuration.GetSection(PostfachOptions.SectionName))
            .Validate(eingestellt => eingestellt.Fehler().Count == 0, "The settings of section Postfach are invalid; see PostfachOptions.Fehler.")
            .ValidateOnStart();

        services.AddPostfachAnbindungen(configuration);
        services.AddScoped<PostfachVorpruefung>();
        services.AddPostfachVerwaltung();
        services.AddPostfachImport();
        return services;
    }
}
