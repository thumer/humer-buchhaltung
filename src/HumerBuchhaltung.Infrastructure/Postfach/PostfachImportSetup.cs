using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>The Postfachimport of a Mandant: its service and the run in the background.</summary>
internal static class PostfachImportSetup
{
    public static IServiceCollection AddPostfachImport(this IServiceCollection services)
    {
        // Only while no sign-in is registered before (PostfachAnbindungSetup): then no mailbox is reached.
        services.TryAddSingleton<IPostfachAnmeldung, PostfachImportOhneAnmeldung>();

        services.AddScoped<IPostfachImportVorpruefung, PostfachImportVorpruefung>();
        services.AddScoped<IPostfachImportService, PostfachImportService>();
        services.AddSingleton<PostfachImportAnstoesse>();
        services.AddHostedService<PostfachAbholung>();
        return services;
    }
}
