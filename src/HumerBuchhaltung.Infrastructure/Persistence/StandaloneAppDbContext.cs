using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Creates an <see cref="AppDbContext"/> outside the web application: for the migrator,
/// the EF Core command line tools and tests. It supplies the same Identity options as the
/// application, so that every one of them builds the identical model. Such a context sees
/// the data of all Mandanten and writes no change log; never use it to serve a request.
/// </summary>
public static class StandaloneAppDbContext
{
    private static readonly Lazy<ServiceProvider> ModelServices = new(() =>
        new ServiceCollection()
            .Configure<IdentityOptions>(IdentitySetup.ConfigureIdentity)
            .BuildServiceProvider());

    public static AppDbContext Create(string connectionString) => Create(connectionString, MandantScope.Unrestricted);

    /// <summary>For tests of the Mandantentrennung: a context that sees what the given scope allows.</summary>
    public static AppDbContext Create(string connectionString, MandantScope scope)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        options.UseAppSqlServer(connectionString);
        options.UseApplicationServiceProvider(ModelServices.Value);
        return new AppDbContext(options.Options, scope);
    }
}
