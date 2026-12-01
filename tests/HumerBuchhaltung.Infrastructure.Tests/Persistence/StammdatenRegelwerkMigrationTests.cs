using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Tests.Persistence;

/// <summary>
/// The migration AddStammdatenRegelwerk only adds columns: rows written before it, also by the
/// version still running while it is applied, get what the family does today.
/// </summary>
[TestClass]
public sealed class StammdatenRegelwerkMigrationTests
{
    private const string Before = "20261129194352_AddBuchhaltung";

    [TestMethod]
    public async Task ExistingRows_GetIstbesteuerung_NoLine_AndNoShift()
    {
        var connectionString = TestDatabase.NewConnectionString();
        await using var context = StandaloneAppDbContext.Create(connectionString);
        try
        {
            var migrator = context.GetInfrastructure().GetRequiredService<IMigrator>();
            await migrator.MigrateAsync(Before);
            var mandantId = Guid.NewGuid();
            var kategorieId = Guid.NewGuid();
            var profilId = Guid.NewGuid();

            // Written as the previous version writes, without the new columns.
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO core.Mandanten (Id, Name, Type, CreatedAt) VALUES ({mandantId}, N'Sonnenstrom Muster', N'Personengemeinschaft', SYSDATETIMEOFFSET());
                INSERT INTO core.Kategorien (Id, MandantId, Name, Kind, IsActive, SortOrder, Kennzahlen, Note, NichtAnsetzbar, Hinweis)
                    VALUES ({kategorieId}, {mandantId}, N'Einspeisung', N'Einnahme', 1, 10, N'[]', NULL, 0, NULL);
                INSERT INTO core.Steuerprofile (Id, MandantId, ValidFrom, Gewinnermittlung, Umsatzsteuer, VerzichtAufKleinunternehmerbefreiung, UvaZeitraum, Note)
                    VALUES ({profilId}, {mandantId}, '2012-04-01', N'EinnahmenAusgabenRechnung', N'Regelbesteuerung', 1, N'Quartal', NULL);
                """);

            await migrator.MigrateAsync();
            var kategorie = await context.Set<Kategorie>().AsNoTracking().SingleAsync(entity => entity.Id == kategorieId);
            var profil = await context.Set<Steuerprofil>().AsNoTracking().SingleAsync(entity => entity.Id == profilId);

            Assert.AreEqual(Versteuerungsart.Istbesteuerung, profil.Versteuerungsart);
            Assert.IsEmpty(kategorie.Auswertungszeilen);
            Assert.IsFalse(kategorie.RegelmaessigWiederkehrend);
            Assert.IsNull(kategorie.NichtAnsetzbareKostenart);
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }
}
