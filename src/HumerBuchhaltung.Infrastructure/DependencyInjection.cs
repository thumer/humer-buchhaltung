using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Infrastructure.Email;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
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

        services.AddDbContext<AppDbContext>(options => options.UseAppSqlServer(connectionString));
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
