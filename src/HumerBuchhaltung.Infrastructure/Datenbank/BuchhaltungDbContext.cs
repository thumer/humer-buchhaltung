using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Datenbank;

/// <summary>
/// Datenbankkontext der Anwendung. Die Fachtabellen kommen mit den Arbeitspaketen S0-4 bis S0-7 dazu.
/// </summary>
public sealed class BuchhaltungDbContext(DbContextOptions<BuchhaltungDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Geldbeträge und Mengen haben überall dieselbe Genauigkeit.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}
