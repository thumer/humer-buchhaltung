using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Tests.Persistence;

[TestClass]
public sealed class MigrationTests
{
    [TestMethod]
    public async Task Migrations_ApplyToAnEmptyDatabase()
    {
        await using var context = NewContext();
        try
        {
            await context.Database.MigrateAsync();

            var applied = await context.Database.GetAppliedMigrationsAsync();
            var pending = await context.Database.GetPendingMigrationsAsync();
            Assert.IsTrue(applied.Any(), "No migration was applied.");
            Assert.IsFalse(pending.Any(), "Migrations are still pending after MigrateAsync.");
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    [TestMethod]
    public void Model_HasNoChangesWithoutAMigration()
    {
        using var context = NewContext();

        // Fails when an entity was changed but 'dotnet ef migrations add' was forgotten.
        Assert.IsFalse(
            context.Database.HasPendingModelChanges(),
            "The model differs from the last migration. Add a migration.");
    }

    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        options.UseAppSqlServer(TestDatabase.NewConnectionString());
        return new AppDbContext((DbContextOptions<AppDbContext>)options.Options);
    }
}
