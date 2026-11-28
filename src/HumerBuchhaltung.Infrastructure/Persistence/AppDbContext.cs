using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Database context of the application. Domain tables are added with work packages S0-5 to S0-7.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const string ConnectionStringName = "Database";

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Monetary amounts have the same precision everywhere.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}
