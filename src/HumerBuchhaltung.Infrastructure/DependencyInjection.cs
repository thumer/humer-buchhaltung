using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers everything that talks to the outside world. The database is optional so that
    /// the application can start without one (tests, first start of the demo mode).
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(AppDbContext.ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddDbContext<AppDbContext>(options => options.UseAppSqlServer(connectionString));
        }

        services.AddScoped<IDatabaseStatus, DatabaseStatus>();
        return services;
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
