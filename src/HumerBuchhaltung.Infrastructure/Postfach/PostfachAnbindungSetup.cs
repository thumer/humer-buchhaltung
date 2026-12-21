using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// What the Postfachimport reaches outside: the mailboxes of the providers (<c>IPostfach</c>), the sign-in at them
/// (<c>IPostfachAnmeldung</c>) and the secret store (<c>IGeheimnisspeicher</c>).
/// </summary>
/// <remarks>
/// Every mailbox is always registered; without a client of its provider the sign-in does not offer it. Demo mode and
/// tests replace all three with <c>RemoveAll</c> and their own.
/// </remarks>
internal static class PostfachAnbindungSetup
{
    public static IServiceCollection AddPostfachAnbindungen(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);

        // No redirects: the access goes to the fixed hosts only, never to an address an answer names. Each call has its
        // own time limit (Postfach:Timeout). No request logging: addresses carry identifiers of mails and folders.
        services.AddHttpClient(PostfachHttpAbruf.ClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();

        services.AddSingleton<IPostfach, GraphPostfach>();
        services.AddSingleton<IPostfach, GmailPostfach>();

        // A singleton: it holds started sign-ins and access tokens in memory.
        services.AddSingleton<IPostfachAnmeldung, PostfachAnmeldung>();

        if (configuration.GetSection(PostfachOptions.SectionName).Get<PostfachOptions>() is { IsConfigured: true })
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            services.AddSingleton<IGeheimnisspeicher>(provider => new KeyVaultGeheimnisspeicher(
                new SecretClient(
                    new Uri(provider.GetRequiredService<IOptions<PostfachOptions>>().Value.KeyVaultUri!),
                    provider.GetRequiredService<TokenCredential>()),
                provider.GetRequiredService<ILogger<KeyVaultGeheimnisspeicher>>()));
        }
        else
        {
            services.AddSingleton<IGeheimnisspeicher, NichtEingerichteterGeheimnisspeicher>();
        }

        return services;
    }
}
