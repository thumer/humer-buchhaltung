using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>The administrator's part of the Postfachimport: connecting mailboxes and assigning folders.</summary>
internal static class PostfachVerwaltungSetup
{
    public static IServiceCollection AddPostfachVerwaltung(this IServiceCollection services) =>
        services.AddScoped<IPostfachVerwaltungService, PostfachVerwaltungService>();
}
