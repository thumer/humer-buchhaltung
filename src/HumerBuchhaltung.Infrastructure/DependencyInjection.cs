using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Infrastructure.Audit;
using HumerBuchhaltung.Infrastructure.Backup;
using HumerBuchhaltung.Infrastructure.Email;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Mandanten;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Stammdaten;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers everything that talks to the outside world. Returns whether a database is
    /// configured; sign-in needs one, the demo mode can run without.
    /// </summary>
    public static bool AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool requireSecureCookies)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IDatabaseStatus, DatabaseStatus>();
        var emailSection = configuration.GetSection(EmailOptions.SectionName);
        services.Configure<EmailOptions>(emailSection);
        if (emailSection.Get<EmailOptions>() is { IsConfigured: true })
        {
            services.AddSingleton<IEmailSender, AcsEmailSender>();
        }
        else
        {
            services.AddSingleton<IEmailSender, LoggingEmailSender>();
        }

        var connectionString = configuration.GetConnectionString(AppDbContext.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        // Each request gets its own scope with no Mandant open; the access check opens one.
        services.AddScoped<MandantScope>();
        services.TryAddScoped<IActorProvider, SystemActorProvider>();
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((provider, options) => options
            .UseAppSqlServer(connectionString)
            .AddInterceptors(provider.GetRequiredService<AuditInterceptor>()));
        services.AddScoped<IMandantDirectory, MandantDirectory>();
        services.AddScoped<IMandantAdministration, MandantAdministration>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IStammdatenStore, StammdatenStore>();
        services.AddScoped<IStammdatenImport, StammdatenImport>();

        // Files live in the storage account when one is configured (Azure), otherwise in a folder.
        var storageSection = configuration.GetSection(StorageOptions.SectionName);
        services.Configure<StorageOptions>(storageSection);
        if (string.IsNullOrWhiteSpace(storageSection.Get<StorageOptions>()?.BlobEndpoint))
        {
            services.AddSingleton<IDocumentStore, FileSystemDocumentStore>();
        }
        else
        {
            services.AddSingleton<IDocumentStore, BlobDocumentStore>();
        }

        services.AddSingleton(new DatabaseConnectionString(LocalDbConnection.Resolve(connectionString)));
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IBackupAdministration, BackupAdministration>();
        services.AddAppIdentity(requireSecureCookies);
        services.AddHostedService<InitialAdminSeeder>();
        return true;
    }

    /// <summary>
    /// The one place that configures SQL Server access, shared by the application,
    /// the migrator and the design-time tools.
    /// </summary>
    public static DbContextOptionsBuilder UseAppSqlServer(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(
            LocalDbConnection.Resolve(connectionString),
            sql => sql.EnableRetryOnFailure());
}
