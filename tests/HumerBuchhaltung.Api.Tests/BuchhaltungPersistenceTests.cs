using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The tables of the books against the real database, through the context the application uses:
/// every kind of record comes back as it was stored, the Mandanten stay apart, references keep
/// what they refer to, the change log is written, and what is reported stays as it is.
/// </summary>
[TestClass]
public sealed class BuchhaltungPersistenceTests
{
    private static ApiFactory s_factory = null!;
    private static SampleBooks s_first = null!;
    private static SampleStammdaten s_second = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
        var now = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var first = Mandant.Create(Guid.CreateVersion7(), "Erste Muster-GesbR", MandantType.Personengemeinschaft, now);
        var second = Mandant.Create(Guid.CreateVersion7(), "Zweites Muster-Unternehmen", MandantType.Einzelunternehmen, now);
        await using (var setup = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            setup.AddRange(first, second);
            await setup.SaveChangesAsync();
        }

        var firstStammdaten = await InMandantAsync(first.Id, books => BuchhaltungSamples.AddStammdatenAsync(books, first.Id));
        s_first = await InMandantAsync(first.Id, books => BuchhaltungSamples.AddBooksAsync(books, firstStammdaten));
        s_second = await InMandantAsync(second.Id, books => BuchhaltungSamples.AddStammdatenAsync(books, second.Id));
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static Guid First => s_first.Stammdaten.MandantId;

    /// <summary>Runs <paramref name="work"/> as a request of the application would: in its own scope, with exactly one Mandant open.</summary>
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

    private static async Task<List<AuditEntry>> AuditOfAsync(Guid mandantId, string entityType, string entityId) =>
        await InMandantAsync(mandantId, context => context.AuditEntries.Where(entry => entry.EntityType == entityType && entry.EntityId == entityId).OrderBy(entry => entry.Id).ToListAsync());

    private static int SqlNumber(Exception exception) => ((SqlException)exception.InnerException!).Number;

    [TestMethod]
    public async Task Buchung_ComesBackWithEveryField_AndItsPositionenInOrder()
    {
        var stored = s_first.Reported;

        var loaded = await InMandantAsync(First, context => context.Set<Buchung>().SingleAsync(buchung => buchung.Id == stored.Id));

        Assert.AreEqual(BuchungStatus.Gemeldet, loaded.Status);
        Assert.AreEqual(s_first.Meldung.Id, loaded.MeldungId);
        Assert.AreEqual(BuchhaltungSamples.ByTester.UserId, loaded.ConfirmedBy);
        Assert.AreEqual(BuchhaltungSamples.ByTester.At, loaded.ConfirmedAt);
        Assert.AreEqual(Herkunft.Manuell, loaded.Herkunft);
        Assert.AreEqual(stored.Version, loaded.Version);
        var expected = stored.ToData();
        var actual = loaded.ToData();
        Assert.AreEqual(expected with { Positionen = null }, actual with { Positionen = null });
        CollectionAssert.AreEqual(expected.Positionen!.ToArray(), actual.Positionen!.ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2 }, loaded.Positionen.Select(position => position.Nr).ToArray());
    }

    [TestMethod]
    public async Task Vorschlag_ComesBackWithoutConfirmation_AndWithItsOrigin()
    {
        var loaded = await InMandantAsync(First, context => context.Set<Buchung>().SingleAsync(buchung => buchung.Id == s_first.Open.Id));

        Assert.AreEqual(BuchungStatus.Vorschlag, loaded.Status);
        Assert.IsNull(loaded.ConfirmedBy);
        Assert.AreEqual(Herkunft.Email, loaded.Herkunft);
        Assert.AreEqual("Postfach-Import", loaded.Urheber);
    }

    [TestMethod]
    public async Task Storno_RefersToItsOriginal_AndASecondStornoOfTheSameBuchung_IsRefusedByTheDatabase()
    {
        var loaded = await InMandantAsync(First, context => context.Set<Buchung>().SingleAsync(buchung => buchung.Id == s_first.Storno.Id));
        Assert.AreEqual(s_first.Reported.Id, loaded.StornoVonId);
        CollectionAssert.AreEqual(new[] { -300.00m, -44.00m }, loaded.Positionen.Select(position => position.Brutto).ToArray());

        var refused = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            var original = await context.Set<Buchung>().SingleAsync(buchung => buchung.Id == s_first.Reported.Id);
            context.Add(Buchung.Storno(Guid.CreateVersion7(), original, new DateOnly(2026, 11, 30), null, null, BuchhaltungSamples.ByTester));
            await context.SaveChangesAsync();
        }));

        Assert.AreEqual(2601, SqlNumber(refused));
    }

    [TestMethod]
    public async Task Beleg_ComesBack_AndTheSameContentTwiceInOneMandant_IsRefused_InAnotherOneNot()
    {
        var stored = s_first.Beleg;
        var loaded = await InMandantAsync(First, context => context.Set<Beleg>().SingleAsync(beleg => beleg.Id == stored.Id));
        Assert.AreEqual((stored.DocumentId, stored.FileName, stored.MediaType, stored.Size, stored.Sha256, stored.Herkunft, stored.EingegangenAm), (loaded.DocumentId, loaded.FileName, loaded.MediaType, loaded.Size, loaded.Sha256, loaded.Herkunft, loaded.EingegangenAm));
        Assert.AreEqual(s_first.Reported.Id, loaded.BuchungId);

        Beleg Again(Guid mandantId) =>
            Beleg.Create(Guid.CreateVersion7(), mandantId, Guid.NewGuid().ToString("N"), "nochmal.pdf", "application/pdf", stored.Size, stored.Sha256, Herkunft.Upload, null, BuchhaltungSamples.ByTester.At);
        var refused = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, context =>
        {
            context.Add(Again(First));
            return context.SaveChangesAsync();
        }));
        await InMandantAsync(s_second.MandantId, context =>
        {
            context.Add(Again(s_second.MandantId));
            return context.SaveChangesAsync();
        });

        Assert.AreEqual(2601, SqlNumber(refused));
    }

    [TestMethod]
    public async Task Wirtschaftsgut_ComesBack_WithTakeOverAndDisposal()
    {
        var stored = s_first.Wirtschaftsgut;

        var loaded = await InMandantAsync(First, context => context.Set<Wirtschaftsgut>().SingleAsync(gut => gut.Id == stored.Id));

        Assert.AreEqual(stored.ToData(), loaded.ToData());
        Assert.AreEqual(new DateOnly(2026, 9, 30), loaded.AbgangDatum);
        Assert.AreEqual(AbgangArt.Verkauf, loaded.AbgangArt);
        Assert.AreEqual(1_500.00m, loaded.AbgangErloes);
    }

    [TestMethod]
    public async Task UvaMeldung_KeepsItsFiguresExactlyAsReported_AndItsCorrection()
    {
        var (meldung, berichtigung) = await InMandantAsync(First, async context => (
            await context.Set<UvaMeldung>().SingleAsync(entry => entry.Id == s_first.Meldung.Id),
            await context.Set<UvaMeldung>().SingleAsync(entry => entry.Id == s_first.Berichtigung.Id)));

        CollectionAssert.AreEqual(s_first.Meldung.Kennzahlen.ToArray(), meldung.Kennzahlen.ToArray());
        Assert.AreEqual(-54.00m, meldung.Ergebnis);
        Assert.AreEqual((2026, MeldezeitraumArt.Quartal, 3), (meldung.Jahr, meldung.ZeitraumArt, meldung.Periode));
        Assert.AreEqual(s_first.Meldung.Id, berichtigung.BerichtigtMeldungId);
        Assert.AreEqual(54.01m, berichtigung.Kennzahlen.Single(kennzahl => kennzahl.Kennzahl == "060").Betrag);
    }

    [TestMethod]
    public async Task UvaMeldung_ASecondFirstReportOfThePeriod_OrASecondCorrectionOfTheSameReport_IsRefusedByTheDatabase()
    {
        var secondFirst = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, context =>
        {
            context.Add(UvaMeldung.Create(Guid.CreateVersion7(), First, 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 15), [new("095", 0m)], 0m, null, BuchhaltungSamples.ByTester));
            return context.SaveChangesAsync();
        }));
        var secondCorrection = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            var meldung = await context.Set<UvaMeldung>().SingleAsync(entry => entry.Id == s_first.Meldung.Id);
            context.Add(UvaMeldung.Berichtigung(Guid.CreateVersion7(), meldung, new DateOnly(2026, 11, 29), [new("095", 1m)], 1m, null, BuchhaltungSamples.ByTester));
            await context.SaveChangesAsync();
        }));

        Assert.AreEqual(2601, SqlNumber(secondFirst));
        Assert.AreEqual(2601, SqlNumber(secondCorrection));
    }

    [TestMethod]
    public async Task Vorlage_IsHandledLikeOtherMasterData()
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(s_second.MandantId);
        var stammdaten = scope.ServiceProvider.GetRequiredService<IStammdatenService>();
        var data = new VorlageData("Netzentgelt", BuchungArt.Ausgabe, s_second.Partner.Id, s_second.Ausgabe.Id, "VSt20", Rhythmus.Quartal, 61.20m, Zahlungsweg.Bank, null, null, new DateOnly(2026, 1, 1), true, null);

        var result = await stammdaten.CreateAsync<Vorlage, VorlageData>(data, CancellationToken.None);
        var foreign = await stammdaten.CreateAsync<Vorlage, VorlageData>(data with { KategorieId = s_first.Stammdaten.Ausgabe.Id }, CancellationToken.None);
        var listed = await stammdaten.ListAsync<Vorlage, VorlageData>(CancellationToken.None);

        Assert.IsNull(result.Failure);
        Assert.AreEqual(data, listed.Single(entry => entry.Id == result.Value!.Id).Data);
        Assert.AreEqual(StammdatenFailure.Invalid, foreign.Failure);
        Assert.AreEqual(FieldErrorCode.UnknownReference, foreign.Errors.Single().Code);
    }

    [TestMethod]
    public async Task MasterData_KeepWhatTheBooksNeed_NotEnteredKategorieAndTheUsualTaxKey()
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(s_second.MandantId);
        var stammdaten = scope.ServiceProvider.GetRequiredService<IStammdatenService>();
        var kategorie = new KategorieData("Eigene Arbeitszeit", KategorieKind.Ausgabe, true, 90, [], null, NichtAnsetzbar: true, Hinweis: "Wird nicht angesetzt.");
        var partner = s_second.Partner.ToData() with { DefaultSteuerschluessel = "VSt20" };

        var created = await stammdaten.CreateAsync<Kategorie, KategorieData>(kategorie, CancellationToken.None);
        var changed = await stammdaten.UpdateAsync<Geschaeftspartner, GeschaeftspartnerData>(s_second.Partner.Id, partner, CancellationToken.None);
        var kategorien = await stammdaten.ListAsync<Kategorie, KategorieData>(CancellationToken.None);
        var partners = await stammdaten.ListAsync<Geschaeftspartner, GeschaeftspartnerData>(CancellationToken.None);

        Assert.IsNull(created.Failure);
        Assert.IsNull(changed.Failure);
        var stored = kategorien.Single(entry => entry.Id == created.Value!.Id).Data;
        Assert.IsTrue(stored.NichtAnsetzbar);
        Assert.AreEqual("Wird nicht angesetzt.", stored.Hinweis);
        Assert.AreEqual("VSt20", partners.Single(entry => entry.Id == s_second.Partner.Id).Data.DefaultSteuerschluessel);
    }

    [TestMethod]
    public async Task SecondMandant_SeesNothingOfTheFirst()
    {
        var seen = await InMandantAsync(s_second.MandantId, async context => new[]
        {
            await context.Set<Buchung>().CountAsync(entry => entry.MandantId == First),
            await context.Set<BuchungPosition>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Beleg>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Wirtschaftsgut>().CountAsync(entry => entry.MandantId == First),
            await context.Set<UvaMeldung>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Vorlage>().CountAsync(entry => entry.MandantId == First),
            await context.Set<Buchung>().CountAsync(entry => entry.Id == s_first.Reported.Id),
        });
        var ownAreThere = await InMandantAsync(First, context => context.Set<BuchungPosition>().CountAsync());

        CollectionAssert.AreEqual(new int[7], seen);
        Assert.IsGreaterThanOrEqualTo(5, ownAreThere);
    }

    [TestMethod]
    public async Task ReferenceIntoAnotherMandant_IsRefusedByTheDatabase()
    {
        // A service that forgot to check: the second Mandant's Buchung names the first one's partner and Kategorie.
        var foreign = s_first.Stammdaten with { MandantId = s_second.MandantId, Anlage = s_second.Anlage };

        var refused = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(s_second.MandantId, context =>
        {
            context.Add(Buchung.Record(Guid.CreateVersion7(), s_second.MandantId, BuchhaltungSamples.Wartung(foreign, "FREMD-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester));
            return context.SaveChangesAsync();
        }));

        Assert.AreEqual(547, SqlNumber(refused));
    }

    [TestMethod]
    public async Task ReferencedMasterData_CannotBeDeleted()
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
        var stammdaten = scope.ServiceProvider.GetRequiredService<IStammdatenService>();

        var partner = await stammdaten.DeleteAsync<Geschaeftspartner, GeschaeftspartnerData>(s_first.Stammdaten.Partner.Id, CancellationToken.None);

        Assert.AreEqual(StammdatenFailure.InUse, partner.Failure);
        foreach (var (type, id) in new[] { ("Kategorie", s_first.Stammdaten.Ausgabe.Id), ("TechnischeAnlage", s_first.Stammdaten.Anlage.Id) })
        {
            await using var next = s_factory.Services.CreateAsyncScope();
            next.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
            var service = next.ServiceProvider.GetRequiredService<IStammdatenService>();
            var result = type == "Kategorie"
                ? (await service.DeleteAsync<Kategorie, KategorieData>(id, CancellationToken.None)).Failure
                : (await service.DeleteAsync<TechnischeAnlage, TechnischeAnlageData>(id, CancellationToken.None)).Failure;
            Assert.AreEqual(StammdatenFailure.InUse, result, type);
        }
    }

    [TestMethod]
    public async Task ReferencedBuchung_CannotBeDeleted_AnOpenOneGoesWithItsPositionen()
    {
        // A Vorschlag gets a Beleg; deleting the Vorschlag would leave the Beleg pointing nowhere.
        var stammdaten = s_first.Stammdaten;
        var proposed = await InMandantAsync(First, async context =>
        {
            var buchung = Buchung.Propose(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "MIT-BELEG-1"), Herkunft.Foto, null, BuchhaltungSamples.ByTester.At);
            var beleg = Beleg.Create(Guid.CreateVersion7(), First, Guid.NewGuid().ToString("N"), null, "image/jpeg", 1, new string('a', 64), Herkunft.Foto, null, BuchhaltungSamples.ByTester.At);
            beleg.LinkTo(buchung);
            context.AddRange(buchung, beleg);
            await context.SaveChangesAsync();
            return buchung.Id;
        });
        var withBeleg = await Assert.ThrowsExactlyAsync<DbUpdateException>(() => InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == proposed);
            buchung.EnsureDeletable();
            context.Remove(buchung);
            await context.SaveChangesAsync();
        }));

        var id = await InMandantAsync(First, async context =>
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "WEG-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });
        await InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            buchung.EnsureDeletable();
            context.Remove(buchung);
            await context.SaveChangesAsync();
        });
        var left = await InMandantAsync(First, context => context.Set<BuchungPosition>().CountAsync(position => position.BuchungId == id));
        var log = await AuditOfAsync(First, nameof(BuchungPosition), $"{id}/1");

        Assert.AreEqual(547, SqlNumber(withBeleg));
        Assert.AreEqual(0, left);
        CollectionAssert.AreEqual(new[] { AuditAction.Created, AuditAction.Deleted }, log.Select(entry => entry.Action).ToArray());
    }

    [TestMethod]
    public async Task ChangeLog_RecordsTheBuchungWithItsAmountsAndTexts_ButNotItsVersion()
    {
        var stammdaten = s_first.Stammdaten;
        var id = await InMandantAsync(First, async context =>
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "LOG-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });
        await InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            var data = buchung.ToData();
            var lines = data.Positionen!.ToList();
            lines[0] = lines[0] with { Netto = 300.00m, Umsatzsteuer = 60.00m, Brutto = 360.00m };
            buchung.Change(data with { Positionen = lines }, BuchhaltungSamples.ByTester with { At = BuchhaltungSamples.ByTester.At.AddHours(1) });
            await context.SaveChangesAsync();
        });

        var buchungLog = await AuditOfAsync(First, nameof(Buchung), id.ToString());
        var firstLine = await AuditOfAsync(First, nameof(BuchungPosition), $"{id}/1");
        var secondLine = await AuditOfAsync(First, nameof(BuchungPosition), $"{id}/2");

        var created = buchungLog[0];
        Assert.AreEqual(AuditAction.Created, created.Action);
        Assert.AreEqual("LOG-1 vom 14.08.2026", created.EntityLabel);
        Assert.IsFalse(created.IsAdministrative);
        Assert.AreEqual("Sonnendach Muster GmbH", created.Changes.Single(change => change.Field == "Geschaeftspartner").After);
        Assert.AreEqual("Jährliche Wartung", created.Changes.Single(change => change.Field == "Begruendung").After);
        Assert.IsFalse(buchungLog.SelectMany(entry => entry.Changes).Any(change => change.Field == nameof(Buchung.Version)));
        Assert.AreEqual("LOG-1 vom 14.08.2026, Position 1", firstLine[0].EntityLabel);
        Assert.AreEqual("250.00", firstLine[0].Changes.Single(change => change.Field == "Netto").After);
        Assert.AreEqual("Wartung", firstLine[0].Changes.Single(change => change.Field == "Kategorie").After);
        var changedLine = firstLine[1].Changes.ToDictionary(change => change.Field);
        CollectionAssert.AreEquivalent(new[] { "Netto", "Umsatzsteuer", "Brutto" }, changedLine.Keys.ToArray());
        Assert.AreEqual(("300.00", "360.00"), (changedLine["Brutto"].Before, changedLine["Brutto"].After));
        Assert.HasCount(1, secondLine, "An unchanged line has nothing to record.");
    }

    [TestMethod]
    public async Task ChangeLog_RecordsEveryOtherKindOfTheBooks()
    {
        var entries = await InMandantAsync(First, context => context.AuditEntries
            .Where(entry => entry.Action == AuditAction.Created)
            .Select(entry => new { entry.EntityType, entry.EntityLabel })
            .ToListAsync());

        CollectionAssert.IsSubsetOf(
            new[] { ("Beleg", "Rechnung Wartung.pdf"), ("Wirtschaftsgut", "Wechselrichter Musterwiese"), ("UvaMeldung", "UVA 3. Quartal 2026"), ("UvaMeldung", "Berichtigung UVA 3. Quartal 2026"), ("Vorlage", "Gutschrift Einspeisung") },
            entries.Select(entry => (entry.EntityType, entry.EntityLabel)).ToList());
        // The one change of the shared reported Buchung is its report; no test of this class changes it.
        var reported = await AuditOfAsync(First, nameof(Buchung), s_first.Reported.Id.ToString());
        var gemeldet = reported.Single(entry => entry.Action == AuditAction.Changed && entry.Changes.Any(change => change.Field == "Status")).Changes.ToDictionary(change => change.Field);
        Assert.AreEqual(("Geprueft", "Gemeldet"), (gemeldet["Status"].Before, gemeldet["Status"].After));
        Assert.AreEqual("UVA 3. Quartal 2026", gemeldet["Meldung"].After);
    }

    [TestMethod]
    public async Task Meldung_AndAFestgeschriebeneBuchung_StayAsTheyAre_EvenForCodeThatGoesAroundIt()
    {
        // Arrange: a festgeschriebene Buchung of a reported first quarter.
        var stammdaten = s_first.Stammdaten;
        var id = await InMandantAsync(First, async context =>
        {
            var meldung = UvaMeldung.Create(Guid.CreateVersion7(), First, 2026, MeldezeitraumArt.Quartal, 2, new DateOnly(2026, 8, 14), [new("095", 0m)], 0m, null, BuchhaltungSamples.ByTester);
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "FEST-2"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            buchung.MarkGemeldet(meldung.Id);
            buchung.Festschreiben();
            context.AddRange(meldung, buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });

        // Act
        var deleted = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            context.Remove(await context.Set<Buchung>().SingleAsync(entry => entry.Id == id));
            await context.SaveChangesAsync();
        }));
        var changed = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            context.Entry(buchung.Positionen[0]).Property(nameof(BuchungPosition.Netto)).CurrentValue = 1.00m;
            await context.SaveChangesAsync();
        }));
        var meldung = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => InMandantAsync(First, async context =>
        {
            context.Remove(await context.Set<UvaMeldung>().SingleAsync(entry => entry.Id == s_first.Berichtigung.Id));
            await context.SaveChangesAsync();
        }));
        var unchanged = await InMandantAsync(First, context => context.Set<Buchung>().SingleAsync(entry => entry.Id == id));

        // Assert
        StringAssert.Contains(deleted.Message, "festgeschriebene");
        StringAssert.Contains(changed.Message, "festgeschriebene");
        StringAssert.Contains(meldung.Message, "Berichtigung");
        Assert.AreEqual(250.00m, unchanged.Positionen[0].Netto);
    }

    [TestMethod]
    public async Task ReportedBuchung_OfAnOpenYear_MayBeChangedAndDeleted_AlsoByCodeThatGoesAroundTheBooks_TheReportStays()
    {
        // Arrange: a reported Buchung of its own, so that the shared one stays for the other tests.
        var stammdaten = s_first.Stammdaten;
        var (id, meldungId) = await InMandantAsync(First, async context =>
        {
            var meldung = UvaMeldung.Create(Guid.CreateVersion7(), First, 2026, MeldezeitraumArt.Monat, 1, new DateOnly(2026, 2, 13), [new("060", 50.00m), new("095", -50.00m)], -50.00m, "Regelwerk 2026", BuchhaltungSamples.ByTester);
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "OFFEN-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            buchung.MarkGemeldet(meldung.Id);
            context.AddRange(meldung, buchung);
            await context.SaveChangesAsync();
            return (buchung.Id, meldung.Id);
        });

        // Act
        await InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            context.Entry(buchung.Positionen[0]).Property(nameof(BuchungPosition.Netto)).CurrentValue = 1.00m;
            context.Entry(buchung).Property(nameof(Buchung.Begruendung)).CurrentValue = "Nachträglich geändert";
            await context.SaveChangesAsync();
            context.Remove(buchung);
            await context.SaveChangesAsync();
            return 0;
        });

        // Assert
        var (gone, meldung) = await InMandantAsync(First, async context => (
            !await context.Set<Buchung>().AnyAsync(entry => entry.Id == id),
            await context.Set<UvaMeldung>().AsNoTracking().SingleAsync(entry => entry.Id == meldungId)));
        Assert.IsTrue(gone);
        Assert.AreEqual((-50.00m, "060: 50.00"), (meldung.Ergebnis, meldung.Kennzahlen.Single(wert => wert.Kennzahl == "060").ToString()), "The report keeps its figures.");
    }

    [TestMethod]
    public async Task ReportedBuchung_ItsYearInTheEinnahmenAusgabenRechnung_MayChange_AlsoWithAnotherField()
    {
        // Arrange: a reported Buchung of its own, so that the shared one stays for the other tests.
        var stammdaten = s_first.Stammdaten;
        var id = await InMandantAsync(First, async context =>
        {
            var meldung = UvaMeldung.Create(Guid.CreateVersion7(), First, 2026, MeldezeitraumArt.Monat, 2, new DateOnly(2026, 4, 15), [new("095", 0m)], 0m, null, BuchhaltungSamples.ByTester);
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "JAHR-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            buchung.MarkGemeldet(meldung.Id);
            context.AddRange(meldung, buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });
        Task<Buchung> StoredAsync() => InMandantAsync(First, context => context.Set<Buchung>().AsNoTracking().SingleAsync(entry => entry.Id == id));

        // Act: into the next year together with another field, and back again.
        await InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            context.Entry(buchung).Property(nameof(Buchung.EaJahr)).CurrentValue = 2027;
            context.Entry(buchung).Property(nameof(Buchung.Begruendung)).CurrentValue = "Nachträglich geändert";
            await context.SaveChangesAsync();
        });
        var moved = await StoredAsync();
        await InMandantAsync(First, async context =>
        {
            var buchung = await context.Set<Buchung>().SingleAsync(entry => entry.Id == id);
            context.Entry(buchung).Property(nameof(Buchung.EaJahr)).CurrentValue = null;
            await context.SaveChangesAsync();
        });
        var back = await StoredAsync();

        // Assert
        Assert.AreEqual((BuchungStatus.Gemeldet, (int?)2027, "Nachträglich geändert"), (moved.Status, moved.EaJahr, moved.Begruendung), "Still reported: „Gemeldet“ is an information, no lock.");
        Assert.AreEqual((BuchungStatus.Gemeldet, (int?)null), (back.Status, back.EaJahr));
    }

    [TestMethod]
    public async Task ReportedBuchung_CanStillBeFestgeschrieben()
    {
        var stammdaten = s_first.Stammdaten;
        var id = await InMandantAsync(First, async context =>
        {
            var meldung = UvaMeldung.Create(Guid.CreateVersion7(), First, 2026, MeldezeitraumArt.Quartal, 1, new DateOnly(2026, 5, 15), [new("095", 0m)], 0m, null, BuchhaltungSamples.ByTester);
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "FEST-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            buchung.MarkGemeldet(meldung.Id);
            context.AddRange(meldung, buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });

        await InMandantAsync(First, async context =>
        {
            (await context.Set<Buchung>().SingleAsync(entry => entry.Id == id)).Festschreiben();
            await context.SaveChangesAsync();
        });

        var status = await InMandantAsync(First, context => context.Set<Buchung>().Where(entry => entry.Id == id).Select(entry => entry.Status).SingleAsync());
        Assert.AreEqual(BuchungStatus.Festgeschrieben, status);
    }

    [TestMethod]
    public async Task TwoPeopleChangingTheSameBuchung_TheLaterSaveIsRefused()
    {
        var stammdaten = s_first.Stammdaten;
        var id = await InMandantAsync(First, async context =>
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), First, BuchhaltungSamples.Wartung(stammdaten, "ZWEI-1"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });
        await using var anna = s_factory.Services.CreateAsyncScope();
        await using var bernd = s_factory.Services.CreateAsyncScope();
        anna.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
        bernd.ServiceProvider.GetRequiredService<MandantScope>().Open(First);
        var annasContext = anna.ServiceProvider.GetRequiredService<AppDbContext>();
        var berndsContext = bernd.ServiceProvider.GetRequiredService<AppDbContext>();
        var annasCopy = await annasContext.Set<Buchung>().SingleAsync(entry => entry.Id == id);
        var berndsCopy = await berndsContext.Set<Buchung>().SingleAsync(entry => entry.Id == id);

        annasCopy.Change(annasCopy.ToData() with { Begruendung = "Anna" }, BuchhaltungSamples.ByTester);
        await annasContext.SaveChangesAsync();
        berndsCopy.Change(berndsCopy.ToData() with { Begruendung = "Bernd" }, BuchhaltungSamples.ByTester);

        await Assert.ThrowsExactlyAsync<DbUpdateConcurrencyException>(() => berndsContext.SaveChangesAsync());
        var stored = await InMandantAsync(First, context => context.Set<Buchung>().Where(entry => entry.Id == id).Select(entry => entry.Begruendung).SingleAsync());
        Assert.AreEqual("Anna", stored);
    }
}
