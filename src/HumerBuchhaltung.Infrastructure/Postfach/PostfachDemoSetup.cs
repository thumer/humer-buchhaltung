using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: the Postfachimport reaches nothing outside. The mailboxes of the providers, the sign-in at them and the
/// Key Vault are replaced by an invented mailbox (<see cref="DemoPostfach"/>), a sign-in without a provider
/// (<see cref="DemoPostfachAnmeldung"/>) and the secret store in memory. With these it counts as set up; the services,
/// controllers and the run in the background are those of real operation, and the settings of real operation stay as they are.
/// </summary>
internal static class PostfachDemoSetup
{
    public static IServiceCollection AddDemoPostfach(this IServiceCollection services)
    {
        services.RemoveAll<IPostfach>();
        services.AddSingleton<DemoPostfach>();
        services.AddSingleton<IPostfach>(provider => provider.GetRequiredService<DemoPostfach>());

        services.RemoveAll<IPostfachAnmeldung>();
        services.AddSingleton<IPostfachAnmeldung, DemoPostfachAnmeldung>();

        services.RemoveAll<IGeheimnisspeicher>();
        services.AddSingleton<IGeheimnisspeicher, SpeicherGeheimnisspeicher>();
        return services;
    }
}
