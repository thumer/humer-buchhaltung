using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>What the Postfachimport registers to reach outside, and that demo mode and tests can replace it.</summary>
[TestClass]
public sealed class PostfachAnbindungSetupTests
{
    [TestMethod]
    public void Registers_BothMailboxes_OneSignIn_AndNoStoreWithoutKeyVault()
    {
        using var provider = Build([]);

        CollectionAssert.AreEquivalent(
            new[] { PostfachAnbieter.Microsoft, PostfachAnbieter.Google },
            provider.GetServices<IPostfach>().Select(postfach => postfach.Anbieter).ToArray());
        Assert.AreSame(provider.GetRequiredService<IPostfachAnmeldung>(), provider.GetRequiredService<IPostfachAnmeldung>(), "It holds sign-ins in memory.");
        Assert.IsInstanceOfType<NichtEingerichteterGeheimnisspeicher>(provider.GetRequiredService<IGeheimnisspeicher>());
        Assert.IsEmpty(provider.GetRequiredService<IPostfachAnmeldung>().Eingerichtet);
    }

    [TestMethod]
    public void Registers_TheKeyVault_WhenItIsConfigured()
    {
        using var provider = Build(new Dictionary<string, string?>
        {
            ["Postfach:Enabled"] = "true",
            ["Postfach:KeyVaultUri"] = "https://kv-beispiel.vault.azure.net/",
        });

        Assert.IsInstanceOfType<KeyVaultGeheimnisspeicher>(provider.GetRequiredService<IGeheimnisspeicher>());
    }

    [TestMethod]
    public void Everything_CanBeReplaced()
    {
        var services = Services([]);
        services.RemoveAll<IPostfach>();
        services.RemoveAll<IPostfachAnmeldung>();
        services.RemoveAll<IGeheimnisspeicher>();
        services.AddSingleton<IGeheimnisspeicher>(new SpeicherGeheimnisspeicher(TimeProvider.System));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.IsEmpty(provider.GetServices<IPostfach>());
        Assert.IsNull(provider.GetService<IPostfachAnmeldung>());
        Assert.IsInstanceOfType<SpeicherGeheimnisspeicher>(provider.GetRequiredService<IGeheimnisspeicher>());
    }

    private static ServiceProvider Build(Dictionary<string, string?> werte) =>
        Services(werte).BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    private static ServiceCollection Services(Dictionary<string, string?> werte)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(werte).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<AppOptions>();
        services.AddOptions<PostfachOptions>().Bind(configuration.GetSection(PostfachOptions.SectionName));
        services.AddPostfachAnbindungen(configuration);
        return services;
    }
}
