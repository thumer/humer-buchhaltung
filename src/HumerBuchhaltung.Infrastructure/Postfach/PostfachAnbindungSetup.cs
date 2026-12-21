using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// What the Postfachimport reaches outside: the mailboxes of the providers (<c>IPostfach</c>), the sign-in at them
/// (<c>IPostfachAnmeldung</c>) and the secret store (<c>IGeheimnisspeicher</c>).
/// </summary>
internal static class PostfachAnbindungSetup
{
    public static IServiceCollection AddPostfachAnbindungen(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return services;
    }
}
