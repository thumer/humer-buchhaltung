using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The tables of the Fahrtenliste and the Eigenverbrauch against the real database: every record comes
/// back as stored, the Mandanten stay apart, the database refuses a second transfer and references into
/// another Mandant, the change log is written, and what is taken over stays as it was.
/// </summary>
[TestClass]
public sealed class FahrtenEigenverbrauchPersistenceTests
{
    private static ApiFactory s_factory = null!;
    private static SampleBooks s_books = null!;
    private static SampleFahrten s_first = null!;
    private static SampleStammdaten s_second = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
        var now = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);
        var first = Mandant.Create(Guid.CreateVersion7(), "Erste Fahrten-GesbR", MandantType.Personengemeinschaft, now);
        var second = Mandant.Create(Guid.CreateVersion7(), "Zweites Fahrten-Unternehmen", MandantType.Einzelunternehmen, now);
        await using (var setup = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            setup.AddRange(first, second);
            await setup.SaveChangesAsync();
        }

        var stammdaten = await InMandantAsync(first.Id, books => BuchhaltungSamples.AddStammdatenAsync(books, first.Id));
        s_books = await InMandantAsync(first.Id, books => BuchhaltungSamples.AddBooksAsync(books, stammdaten));
        s_first = await InMandantAsync(first.Id, books => FahrtenSamples.AddAsync(books, s_books));
        s_second = await InMandantAsync(second.Id, books => BuchhaltungSamples.AddStammdatenAsync(books, second.Id));
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static Guid First => s_books.Stammdaten.MandantId;

    private static async Task<T> InMandantAsync<T>(Guid mandantId, Func<AppDbContext, Task<T>> work)
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static Task InMandantAsync(Guid mandantId, Func<AppDbContext, Task> work) =>
        InMandantAsync(mandantId, async context =>
        {
            await work(context);
            return true;
        });

    private static async Task<List<AuditEntry>> AuditOfAsync(string entityType, string entityId) =>
        await InMandantAsync(First, context => context.AuditEntries.Where(entry => entry.EntityType == entityType && entry.EntityId == entityId).OrderBy(entry => entry.Id).ToListAsync());

    private static int SqlNumber(Exception exception) => ((SqlException)exception.InnerException!).Number;

    [TestMethod]
    public async Task RouteTripAndTransfer_ComeBackWithEveryField()
    {
        var (strecke, fahrt, uebernahme) = await InMandantAsync(First, async context => (
            await context.Set<Strecke>().SingleAsync(entry => entry.Id == s_first.Strecke.Id),
            await context.Set<Fahrt>().SingleAsync(entry => entry.Id == s_first.Offen.Id),
            await context.Set<FahrtenJahresuebernahme>().SingleAsync(entry => entry.Id == s_first.Uebernahme.Id)));

        Assert.AreEqual(s_first.Strecke.ToData(), strecke.ToData());
        Assert.AreEqual(s_first.Offen.ToData(), fahrt.ToData());
        Assert.AreEqual((16.8m, 0, BuchhaltungSamples.ByTester.At), (fahrt.KmGefahren, fahrt.Version, fahrt.CreatedAt));
        Assert.AreEqual(s_first.Uebernahme.Summe, uebernahme.Summe);
        Assert.AreEqual((2025, 0.50m, 0.15m, 30_000), (uebernahme.Jahr, uebernahme.RatePerKm, uebernahme.MitfahrerSurchargePerKm, uebernahme.MaxKmPerJahr));
        Assert.AreEqual(6.30m, uebernahme.Betrag, "12,6 km at 0,50 €.");
    }

    [TestMethod]
    public async Task Eigenverbrauch_ComesBackWithSourcesInvoicesChoiceAndSnapshot()
    {
        var stored = s_first.Eigenverbrauch;

        var loaded = await InMandantAsync(First, context => context.Set<EigenverbrauchJahr>().SingleAsync(entry => entry.Id == stored.Id));

        Assert.AreEqual(stored.ToData(), loaded.ToData());
        Assert.AreEqual(Preisbestandteile.Energiepreis, loaded.Preisbestandteile);
        Assert.HasCount(4, loaded.Quellen);
        Assert.HasCount(2, loaded.Rechnungszeilen);
        Assert.AreEqual(3_180m, loaded.MengeKwh(EigenverbrauchMenge.Zukauf), "The chosen source counts.");
        Assert.AreEqual(5_380m, loaded.Standortverbrauch);
        CollectionAssert.AreEquivalent(stored.Quellen.Select(quelle => quelle.ToSnapshot()).ToArray(), loaded.Quellen.Select(quelle => quelle.ToSnapshot()).ToArray());
        CollectionAssert.AreEquivalent(stored.Rechnungszeilen.Select(zeile => zeile.ToData()).ToArray(), loaded.Rechnungszeilen.Select(zeile => zeile.ToData()).ToArray());
        Assert.AreEqual(stored.Ergebnis, loaded.Ergebnis);
        Assert.AreEqual((stored.BuchungId, stored.UebernommenAm, "eigenverbrauch-2026-anhang.pdf"), (loaded.BuchungId, loaded.UebernommenAm, loaded.AnhangDocumentId));
        var snapshot = loaded.Snapshot!;
        Assert.AreEqual(stored.Snapshot!.Ergebnis, snapshot.Ergebnis);
        CollectionAssert.AreEqual(stored.Snapshot.Quellen.ToArray(), snapshot.Quellen.ToArray());
        CollectionAssert.AreEqual(stored.Snapshot.Rechnungszeilen.ToArray(), snapshot.Rechnungszeilen.ToArray());
        Assert.AreEqual(("Musterwiese", EigenverbrauchJahr.StandardBegruendungUmsatzsteuer), (snapshot.StandortName, snapshot.UmsatzsteuerBegruendung));
    }

    [TestMethod]
    public async Task SecondTransferOfAYear_AndSecondEigenverbrauchOfAYearAndSite_AreRefusedByTheDatabase()
    {
        var secondTransfer = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(s_books.Stammdaten, "FL-2025-B"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            var auswertung = Fahrtenliste.Auswerten(2025, Regelwerke.ForJahr(2025).Kilometergeld, [FahrtPosten.Of(s_first.Uebernommen)]);
            context.Add(FahrtenJahresuebernahme.Create(Guid.CreateVersion7(), First, auswertung, buchung.Id, BuchhaltungSamples.ByTester));
            await context.SaveChangesAsync();
        }));
        var secondYear = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, context =>
        {
            context.Add(EigenverbrauchJahr.Create(Guid.CreateVersion7(), First, 2026, s_books.Stammdaten.Anlage.StandortId, EigenverbrauchJahrData.Standard));
            return context.SaveChangesAsync();
        }));

        Assert.AreEqual(2601, SqlNumber(secondTransfer));
        Assert.AreEqual(2601, SqlNumber(secondYear));
    }

    [TestMethod]
    public async Task SecondMandant_SeesNothingOfTheFirst()
    {
        var seen = await InMandantAsync(s_second.MandantId, async context => new[]
        {
            await context.Set<Strecke>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Fahrt>().CountAsync(entry => entry.MandantId == First),
            await context.Set<FahrtenJahresuebernahme>().CountAsync(entry => entry.MandantId == First),
            await context.Set<EigenverbrauchJahr>().CountAsync(entry => entry.MandantId == First),
            await context.Set<EigenverbrauchQuelle>().CountAsync(entry => entry.MandantId == First),
            await context.Set<EigenverbrauchRechnungszeile>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Fahrt>().CountAsync(entry => entry.Id == s_first.Offen.Id),
        });

        CollectionAssert.AreEqual(new int[7], seen);
    }

    [TestMethod]
    public async Task ReferencesIntoAnotherMandant_AreRefusedByTheDatabase()
    {
        // A service that forgot to check: the second Mandant's trip names the first one's driver and route,
        // its Eigenverbrauch the first one's site, its invoice line the first one's supplier.
        var trip = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(s_second.MandantId, context =>
        {
            context.Add(Fahrt.Create(Guid.CreateVersion7(), s_second.MandantId, s_first.Offen.ToData(), BuchhaltungSamples.ByTester.At));
            return context.SaveChangesAsync();
        }));
        var site = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(s_second.MandantId, context =>
        {
            context.Add(EigenverbrauchJahr.Create(Guid.CreateVersion7(), s_second.MandantId, 2026, s_books.Stammdaten.Anlage.StandortId, EigenverbrauchJahrData.Standard));
            return context.SaveChangesAsync();
        }));
        var supplier = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(s_second.MandantId, context =>
        {
            var jahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), s_second.MandantId, 2026, s_second.Anlage.StandortId, EigenverbrauchJahrData.Standard);
            jahr.AddRechnungszeile(Guid.CreateVersion7(), new EigenverbrauchRechnungszeileData(new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), s_books.Stammdaten.Partner.Id, 100m, 15m, null, null, null));
            context.Add(jahr);
            return context.SaveChangesAsync();
        }));

        Assert.AreEqual(547, SqlNumber(trip));
        Assert.AreEqual(547, SqlNumber(site));
        Assert.AreEqual(547, SqlNumber(supplier));
    }

    [TestMethod]
    public async Task ReferencedRecords_CannotBeDeleted()
    {
        var strecke = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            context.Remove(await context.Set<Strecke>().SingleAsync(entry => entry.Id == s_first.Strecke.Id));
            await context.SaveChangesAsync();
        }));
        var fahrer = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            context.Remove(await context.Set<Person>().SingleAsync(entry => entry.Id == s_first.Fahrer.Id));
            await context.SaveChangesAsync();
        }));
        var buchung = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            context.Remove(await context.Set<Buchung>().SingleAsync(entry => entry.Id == s_first.Uebernahme.BuchungId));
            await context.SaveChangesAsync();
        }));

        Assert.AreEqual(547, SqlNumber(strecke));
        Assert.AreEqual(547, SqlNumber(fahrer));
        Assert.AreEqual(547, SqlNumber(buchung));
    }

    [TestMethod]
    public async Task TakenOverYear_StaysAsItIs_EvenForCodeThatGoesAroundTheServices()
    {
        var changeTrip = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            var fahrt = await context.Set<Fahrt>().SingleAsync(entry => entry.Id == s_first.Uebernommen.Id);
            fahrt.Change(fahrt.ToData() with { Zweck = "nachträglich geändert" });
            await context.SaveChangesAsync();
        }));
        var moveIntoTakenYear = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            var fahrt = await context.Set<Fahrt>().SingleAsync(entry => entry.Id == s_first.Offen.Id);
            fahrt.Change(fahrt.ToData() with { Datum = new DateOnly(2025, 6, 12) });
            await context.SaveChangesAsync();
        }));
        var addTrip = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, context =>
        {
            context.Add(Fahrt.Create(Guid.CreateVersion7(), First, s_first.Uebernommen.ToData(), BuchhaltungSamples.ByTester.At));
            return context.SaveChangesAsync();
        }));
        var changeSource = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            var quelle = await context.Set<EigenverbrauchQuelle>().FirstAsync(entry => entry.EigenverbrauchJahrId == s_first.Eigenverbrauch.Id);
            context.Entry(quelle).Property(nameof(EigenverbrauchQuelle.Kwh)).CurrentValue = 1m;
            await context.SaveChangesAsync();
        }));
        var changeResult = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            var jahr = await context.Set<EigenverbrauchJahr>().SingleAsync(entry => entry.Id == s_first.Eigenverbrauch.Id);
            context.Entry(jahr).Property(nameof(EigenverbrauchJahr.ErgebnisNetto)).CurrentValue = 1m;
            await context.SaveChangesAsync();
        }));
        var unchanged = await InMandantAsync(First, context => context.Set<Fahrt>().AsNoTracking().SingleAsync(entry => entry.Id == s_first.Uebernommen.Id));

        foreach (var refused in new[] { changeTrip, moveIntoTakenYear, addTrip })
        {
            StringAssert.Contains(refused.Message, "taken over");
        }

        StringAssert.Contains(changeSource.Message, "take the transfer back");
        StringAssert.Contains(changeResult.Message, "take the transfer back");
        Assert.AreEqual("Schrauben gekauft", unchanged.Zweck);
    }

    [TestMethod]
    public async Task TakenOverEigenverbrauch_CanBeOpenedAgain_ThenChangedAndDeletedWithItsParts()
    {
        var mandantId = s_second.MandantId;
        var id = await InMandantAsync(mandantId, async context =>
        {
            var jahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), mandantId, 2025, s_second.Anlage.StandortId, EigenverbrauchJahrData.Standard);
            jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Netzbetreiber, 2_000m, null, null, null, null, null));
            jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Netzbetreiber, 1_000m, null, null, null, null, null));
            jahr.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 400m, null, null, null, null, null));
            var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, BuchhaltungSamples.Wartung(s_second, "EV-2025"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.AddRange(jahr, buchung);
            await context.SaveChangesAsync();
            jahr.Uebernehmen(new EigenverbrauchErgebnis(600m, 0.2m, 120.00m, 0m, 120.00m), buchung.Id, BuchhaltungSamples.ByTester, null, _ => null);
            await context.SaveChangesAsync();
            return jahr.Id;
        });

        await InMandantAsync(mandantId, async context =>
        {
            var jahr = await context.Set<EigenverbrauchJahr>().SingleAsync(entry => entry.Id == id);
            jahr.UebernahmeZuruecknehmen();
            await context.SaveChangesAsync();
            jahr.ChangeQuelle(jahr.Quellen[0].Id, jahr.Quellen[0].ToData() with { Kwh = 2_050m });
            await context.SaveChangesAsync();
            jahr.EnsureDeletable();
            context.Remove(jahr);
            await context.SaveChangesAsync();
        });

        var left = await InMandantAsync(mandantId, async context => (
            await context.Set<EigenverbrauchJahr>().CountAsync(entry => entry.Id == id),
            await context.Set<EigenverbrauchQuelle>().CountAsync(entry => entry.EigenverbrauchJahrId == id)));
        Assert.AreEqual((0, 0), left);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsEveryKind_WithReadableLabels_ButNotTheSnapshot()
    {
        var entries = await InMandantAsync(First, context => context.AuditEntries
            .Where(entry => entry.Action == AuditAction.Created)
            .Select(entry => new { entry.EntityType, entry.EntityLabel })
            .ToListAsync());
        var fahrt = await AuditOfAsync(nameof(Fahrt), s_first.Offen.Id.ToString());
        var jahr = await AuditOfAsync(nameof(EigenverbrauchJahr), s_first.Eigenverbrauch.Id.ToString());

        CollectionAssert.IsSubsetOf(
            new[]
            {
                ("Strecke", "Wohnhaus – Musterwiese"),
                ("Fahrt", "Fahrt am 12.06.2026, Überspannungsableiter eingebaut"),
                ("FahrtenJahresuebernahme", "Fahrtenliste 2025"),
                ("EigenverbrauchJahr", "Eigenverbrauch 2026, Musterwiese"),
                ("EigenverbrauchQuelle", "Eigenverbrauch 2026, Musterwiese, Quelle für Zukauf"),
                ("EigenverbrauchRechnungszeile", "Eigenverbrauch 2026, Musterwiese, Rechnung 01.11.2025 bis 31.05.2026"),
            },
            entries.Select(entry => (entry.EntityType, entry.EntityLabel)).ToList());
        var created = fahrt.Single().Changes.ToDictionary(change => change.Field);
        Assert.AreEqual("Anna Probe", created["Fahrer"].After);
        Assert.AreEqual("Wohnhaus – Musterwiese", created["Strecke"].After);
        Assert.AreEqual("8.40", created["KmEinfach"].After);
        Assert.IsFalse(created.ContainsKey("Version"));
        var takenOver = jahr.Single(entry => entry.Action == AuditAction.Changed && entry.Changes.Any(change => change.Field == nameof(EigenverbrauchJahr.UebernommenAm))).Changes.ToDictionary(change => change.Field);
        Assert.AreEqual("330.00", takenOver[nameof(EigenverbrauchJahr.ErgebnisNetto)].After);
        Assert.IsTrue(takenOver.ContainsKey("Buchung"));
        Assert.IsFalse(jahr.SelectMany(entry => entry.Changes).Any(change => change.Field == nameof(EigenverbrauchJahr.Snapshot)));
    }

    [TestMethod]
    public async Task TwoPeopleChangingTheSameTrip_TheLaterSaveIsRefused()
    {
        await using var anna = s_factory.Services.CreateAsyncScope();
        await using var bernd = s_factory.Services.CreateAsyncScope();
        anna.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
        bernd.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
        var annasContext = anna.ServiceProvider.GetRequiredService<AppDbContext>();
        var berndsContext = bernd.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await InMandantAsync(First, async context =>
        {
            var fahrt = Fahrt.Create(Guid.CreateVersion7(), First, s_first.Offen.ToData() with { Datum = new DateOnly(2026, 7, 1) }, BuchhaltungSamples.ByTester.At);
            context.Add(fahrt);
            await context.SaveChangesAsync();
            return fahrt.Id;
        });
        var annasCopy = await annasContext.Set<Fahrt>().SingleAsync(entry => entry.Id == id);
        var berndsCopy = await berndsContext.Set<Fahrt>().SingleAsync(entry => entry.Id == id);

        annasCopy.Change(annasCopy.ToData() with { Note = "Anna" });
        await annasContext.SaveChangesAsync();
        berndsCopy.Change(berndsCopy.ToData() with { Note = "Bernd" });

        await Assert.ThrowsExactlyAsync<DbUpdateConcurrencyException>(() => berndsContext.SaveChangesAsync());
    }
}
