using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Tests.Persistence;

[TestClass]
public sealed class MigrationTests
{
    [TestMethod]
    public async Task Migrations_ApplyToAnEmptyDatabase()
    {
        var connectionString = TestDatabase.NewConnectionString();
        await using var context = StandaloneAppDbContext.Create(connectionString);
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
        using var context = StandaloneAppDbContext.Create(TestDatabase.NewConnectionString());

        // Fails when an entity was changed but 'dotnet ef migrations add' was forgotten.
        Assert.IsFalse(
            context.Database.HasPendingModelChanges(),
            "The model differs from the last migration. Add a migration.");
    }

    [TestMethod]
    public void Model_ContainsThePasskeyTable()
    {
        using var context = StandaloneAppDbContext.Create(TestDatabase.NewConnectionString());

        // Present only when the Identity schema version reaches the context; see AppDbContext.
        Assert.IsNotNull(context.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)));
    }
}
