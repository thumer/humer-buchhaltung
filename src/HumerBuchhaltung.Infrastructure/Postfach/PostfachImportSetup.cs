using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>The Postfachimport of a Mandant: its service and the run in the background.</summary>
internal static class PostfachImportSetup
{
    public static IServiceCollection AddPostfachImport(this IServiceCollection services)
    {
        services.AddScoped<IPostfachImportVorpruefung, PostfachImportVorpruefung>();
        services.AddScoped<IPostfachImportService, PostfachImportService>();
        services.AddSingleton<PostfachImportAnstoesse>();
        services.AddHostedService<PostfachAbholung>();
        return services;
    }
}
