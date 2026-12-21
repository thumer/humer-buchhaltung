using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Tests.Persistence;

[TestClass]
public sealed class MandantScopeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private static string s_connectionString = null!;
    private static Guid s_first;
    private static Guid s_second;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_connectionString = TestDatabase.NewConnectionString();
        await TestDatabase.MigrateAsync(s_connectionString);

        // Two Mandanten, each with one entry of their own, plus one entry that belongs to none.
        await using var setup = StandaloneAppDbContext.Create(s_connectionString);
        var first = Mandant.Create(Guid.CreateVersion7(), "Erster Mandant", MandantType.Personengemeinschaft, Now);
        var second = Mandant.Create(Guid.CreateVersion7(), "Zweiter Mandant", MandantType.Einzelunternehmen, Now);
        setup.AddRange(first, second);
        setup.AddRange(Entry(first.Id, "nur für den ersten"), Entry(second.Id, "nur für den zweiten"), Entry(null, "für keinen"));
        await setup.SaveChangesAsync();
        (s_first, s_second) = (first.Id, second.Id);
    }

    [ClassCleanup]
    public static async Task StopAsync() => await TestDatabase.DropAsync(s_connectionString);

    private static AuditEntry Entry(Guid? mandantId, string label) =>
        AuditEntry.Record(Now, mandantId, false, AuditActorKind.System, null, "Test", "Probe", Guid.NewGuid().ToString(), label, AuditAction.Created, []);

    private static async Task<List<string>> VisibleLabelsAsync(MandantScope scope)
    {
        await using var context = StandaloneAppDbContext.Create(s_connectionString, scope);
        return await context.AuditEntries.Select(entry => entry.EntityLabel).OrderBy(label => label).ToListAsync();
    }

    [TestMethod]
    public async Task ScopeWithoutAnOpenMandant_SeesNoMandantData()
    {
        var visible = await VisibleLabelsAsync(new MandantScope());

        Assert.IsEmpty(visible, "Forgetting the access check must yield nothing, not everything.");
    }

    [TestMethod]
    public async Task OpenMandant_SeesOnlyItsOwnData()
    {
        var first = new MandantScope();
        first.Open(s_first);
        var second = new MandantScope();
        second.Open(s_second);

        // Both contexts share one cached model; the limit must still follow each context's scope.
        var visibleToFirst = await VisibleLabelsAsync(first);
        var visibleToSecond = await VisibleLabelsAsync(second);

        CollectionAssert.AreEqual(new[] { "nur für den ersten" }, visibleToFirst);
        CollectionAssert.AreEqual(new[] { "nur für den zweiten" }, visibleToSecond);
    }

    [TestMethod]
    public async Task UnrestrictedScope_SeesEverything()
    {
        var visible = await VisibleLabelsAsync(MandantScope.Unrestricted);

        Assert.HasCount(3, visible);
    }

    [TestMethod]
    public void Scope_IsNeverWidenedToASecondMandant()
    {
        var scope = new MandantScope();
        scope.Open(s_first);

        scope.Open(s_first);
        Assert.Throws<InvalidOperationException>(() => scope.Open(s_second));
        Assert.Throws<InvalidOperationException>(() => MandantScope.Unrestricted.Open(s_first));
    }

    [TestMethod]
    public void EveryTableWithAMandant_IsLimitedByTheScope()
    {
        using var context = StandaloneAppDbContext.Create(s_connectionString);

        // The table of access rights is what the access check itself reads; it is queried
        // by user or by an administrator, never as "data of a Mandant".
        //
        // A folder of a mailbox shared by several Mandanten belongs to none of them (docs/POSTFACH.md): the list of
        // its Mandanten is such a table of rights, and an attachment waiting there names a Mandant only once a person
        // has chosen one. Neither is "data of a Mandant"; who may see what waits is the rule of the import service
        // (every Mandant of the folder), tested in PostfachTests.
        var unfiltered = context.Model.GetEntityTypes()
            .Where(type => type.ClrType != typeof(MandantAccess)
                && type.ClrType != typeof(PostfachSammelordnerMandant)
                && type.ClrType != typeof(PostfachZuordnung))
            .Where(type => type.FindProperty(nameof(IMandantOwned.MandantId)) is not null)
            .Where(type => type.GetDeclaredQueryFilters().Count == 0)
            .Select(type => type.ClrType.Name)
            .ToList();

        Assert.IsEmpty(unfiltered, "Implement IMandantOwned so that the table is limited to the open Mandant.");
    }

    [TestMethod]
    public async Task ChangeLog_CanBeNeitherChangedNorDeleted_InTheDatabaseItself()
    {
        await using var context = StandaloneAppDbContext.Create(s_connectionString);

        var update = await Assert.ThrowsAsync<SqlException>(() =>
            context.Database.ExecuteSqlRawAsync("UPDATE [audit].[Entries] SET [ActorName] = 'jemand anderer'"));
        var delete = await Assert.ThrowsAsync<SqlException>(() =>
            context.Database.ExecuteSqlRawAsync("DELETE FROM [audit].[Entries]"));

        Assert.AreEqual(51000, update.Number);
        Assert.AreEqual(51000, delete.Number);
        Assert.AreEqual(3, await context.AuditEntries.CountAsync());
        Assert.IsFalse(await context.AuditEntries.AnyAsync(entry => entry.ActorName == "jemand anderer"));
    }
}
