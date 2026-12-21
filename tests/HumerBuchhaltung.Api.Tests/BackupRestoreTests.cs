using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.BackupTool;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Acceptance example T10, the restore rehearsal: an application with data and stored files is
/// backed up by the tool that runs on the NAS, and the backup is restored into an empty
/// database and an empty folder. Afterwards everything is there again, unchanged.
/// </summary>
[TestClass]
public sealed class BackupRestoreTests
{
    private const string Marker = "Eingangsrechnung der Musterfirma Sonnendach";

    private static ApiFactory s_factory = null!;
    // Kept as text: a key object must not be shared by tests that run at the same time.
    private static string s_privateKey = null!;
    private static string s_keyId = null!;
    private static string s_token = null!;
    private static string s_root = null!;
    private static BackupStore s_store = null!;
    private static BackupRunResult s_run = null!;

    /// <summary>The database of the application right after the backup was fetched.</summary>
    private static Dictionary<string, string[]> s_before = null!;
    private static readonly AdjustableTime s_time = new(new DateTimeOffset(2026, 11, 29, 2, 30, 0, TimeSpan.Zero));
    private static readonly Dictionary<string, byte[]> s_documents = new(StringComparer.Ordinal)
    {
        ["beleg-2026-0001.pdf"] = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(Marker + "; ", 200))),

        // Larger than one frame of the encryption, and not a round number.
        ["beleg-2026-0002.jpg"] = RandomNumberGenerator.GetBytes(700_123),
        ["leer.txt"] = [],
    };

    /// <summary>Every stored file when the backup ran, by name.</summary>
    private static Dictionary<string, byte[]> s_files = null!;
    private static BelegeTests.BelegBody s_uploaded = null!;

    [ClassInitialize]
    public static async Task BackUpAsync(TestContext context)
    {
        // The demo application: fictitious people, Mandanten, master data and a change log.
        s_factory = ApiFactory.Demo();
        await s_factory.InitializeAsync();

        // The books: one record of every kind in a demo Mandant, in the states that matter
        // (reported, cancelled, corrected, taken over, disposed), so that every table has rows.
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var mandantId = await books.Mandanten.OrderBy(mandant => mandant.Name).Select(mandant => mandant.Id).FirstAsync();
            var stammdaten = await BuchhaltungSamples.AddStammdatenAsync(books, mandantId);
            var sampleBooks = await BuchhaltungSamples.AddBooksAsync(books, stammdaten);

            // The Fahrtenliste and the Eigenverbrauch: routes, trips, a transfer, a year with sources, invoices and snapshot.
            await FahrtenSamples.AddAsync(books, sampleBooks);

            // A takeover of the workbooks: its record, a total and a row sum, a row with its Vorschlag and a row whose was rejected.
            var uebernahme = Uebernahme.Create(Guid.CreateVersion7(), mandantId, 2026, new string('a', 63) + "1", "hb-uebernahme 0.1.0", BuchhaltungSamples.ByTester, 1, 0);
            books.AddRange(
                uebernahme,
                UebernahmeKontrollsumme.Create(Guid.CreateVersion7(), mandantId, uebernahme.Id, 1, UebernahmeBedeutung.EinnahmenNetto, "Tabelle1!D18", 680.60m),
                UebernahmeKontrollsumme.Create(Guid.CreateVersion7(), mandantId, uebernahme.Id, 1, UebernahmeBedeutung.Vorsteuer, null, -2.68m),
                UebernahmeZeile.Create(Guid.CreateVersion7(), mandantId, 2026, "2026-Q1/Tabelle1/7", 1, "Tabelle1!7", sampleBooks.Open.Id, uebernahme.Id, BuchungArt.Ausgabe, 280.00m, 56.00m, new string('b', 64), ["Das Datum liegt nicht im Quartal der Mappe.", "Storniert den Beleg Übernahme 1/2026 Z8."]),
                UebernahmeZeile.Create(Guid.CreateVersion7(), mandantId, 2026, "2026-Q1/Tabelle1/8", 1, "Tabelle1!8", Guid.CreateVersion7(), uebernahme.Id, BuchungArt.Einnahme, -120.40m, 0m, new string('c', 64), []));

            // A closed year with its note (S1-14); a year long past, so that nothing else of the rehearsal falls into it.
            books.Add(Domain.Jahresabschluss.AbgeschlossenesJahr.Create(Guid.CreateVersion7(), mandantId, 2020, "Erklärungen 2020 abgegeben", 0, BuchhaltungSamples.ByTester, new DateOnly(2021, 3, 1)));

            // A pair a person called „ist nicht doppelt“ (docs/DOPPELTE.md); the other Buchung need not exist any more.
            books.Add(NichtDoppelt.Create(Guid.CreateVersion7(), mandantId, sampleBooks.Open.Id, Guid.CreateVersion7(), BuchhaltungSamples.ByTester));
            await books.SaveChangesAsync();

            // The Arbeitnehmerveranlagung: a Lohnzettel with its PDF (a Beleg it points to) and one without, the settings of a
            // year, an Einreichung and a correction of it that was taken back.
            await VeranlagungSamples.AddAsync(books, mandantId);

            // The Postfachimport: an invented mailbox, a folder of the Mandant, a fetched mail and an attachment held back.
            var jetzt = new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);
            var verbindung = PostfachVerbindung.Create(Guid.CreateVersion7(), PostfachAnbieter.Microsoft, "t10-konto", "belege@example.invalid", jetzt, BuchhaltungSamples.ByTester.UserId);
            var ordner = PostfachOrdner.Create(Guid.CreateVersion7(), mandantId, verbindung.Id, "t10-ordner", "Posteingang/Belege Muster", new DateOnly(2026, 12, 1), jetzt, BuchhaltungSamples.ByTester.UserId);
            var nachricht = PostfachNachricht.Create(Guid.CreateVersion7(), mandantId, ordner.Id, "t10-nachricht", jetzt, "rechnung@lieferant.example.invalid", "Ihre Rechnung Dezember", jetzt);
            books.AddRange(
                verbindung,
                ordner,
                nachricht,
                PostfachAnhang.Create(Guid.CreateVersion7(), mandantId, nachricht.Id, 1, "t10-anhang", "agb.pdf", 4096, PostfachAnhangErgebnis.KeinBeleg, PostfachBelegArt.Agb, null));
            await books.SaveChangesAsync();

            // A folder shared by the Mandant, a mail looked at in it and an attachment that waits for a person.
            var sammelordner = PostfachSammelordner.Create(Guid.CreateVersion7(), verbindung.Id, "t10-sammelordner", "Posteingang", new DateOnly(2026, 12, 1), [mandantId], jetzt, BuchhaltungSamples.ByTester.UserId);
            books.AddRange(
                sammelordner,
                PostfachSichtung.Create(Guid.CreateVersion7(), sammelordner.Id, "t10-gesichtet", jetzt, PostfachSichtungErgebnis.ZuKlaeren),
                PostfachZuordnung.Create(Guid.CreateVersion7(), sammelordner.Id, "t10-gesichtet", "t10-wartet", jetzt, "kasse@markt.example.invalid", "Ihr Einkauf", "bon.jpg", 2048, PostfachBelegArt.Kassenbon, null, jetzt));
            await books.SaveChangesAsync();
        }

        var documents = s_factory.Services.GetRequiredService<IDocumentStore>();
        foreach (var (name, content) in s_documents)
        {
            await documents.WriteAsync(name, new MemoryStream(content), CancellationToken.None);
        }

        // A Beleg uploaded the way a person does it; the demo Belege are there already.
        using (var person = s_factory.CreateWebClient())
        {
            var mandant = (await person.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/mandanten"))![0].GetProperty("id").GetGuid();
            using var upload = await BelegeTests.UploadAsync(person, $"/api/mandanten/{mandant}", TestFiles.Pdf(Marker), "Eingangsrechnung.pdf");
            Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode, await upload.Content.ReadAsStringAsync());
            s_uploaded = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg;

            // A recognition of a demo Beleg (by the stand-in of the demo mode): a kept result and its Vorschlag.
            var sonnenstrom = (await person.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/mandanten"))!
                .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
            var offen = await person.GetFromJsonAsync<BelegeTests.BelegBody[]>($"/api/mandanten/{sonnenstrom}/belege");
            var gutschrift = offen!.Single(beleg => beleg.FileName == "Gutschrift-Einspeisung-November.pdf");
            using var erkannt = await person.PostAsJsonAsync($"/api/mandanten/{sonnenstrom}/belege/{gutschrift.Id}/erkennung", new { });
            Assert.AreEqual(HttpStatusCode.OK, erkannt.StatusCode, await erkannt.Content.ReadAsStringAsync());

            // A Prüflauf of the year (its last run is kept) and a decision „bewusst so“ on one of its hints.
            using var lauf = await person.PostAsJsonAsync($"/api/mandanten/{sonnenstrom}/pruefung/laeufe", new { jahr = 2026 });
            Assert.AreEqual(HttpStatusCode.OK, lauf.StatusCode, await lauf.Content.ReadAsStringAsync());
            var schluessel = (await lauf.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("offen")[0].GetProperty("schluessel").GetString();
            using var entschieden = await person.PostAsJsonAsync($"/api/mandanten/{sonnenstrom}/pruefung/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Für die Probe der Sicherung bewusst so." });
            Assert.AreEqual(HttpStatusCode.OK, entschieden.StatusCode, await entschieden.Content.ReadAsStringAsync());

            // A review of the year by the stand-in of the language model, with its conjectures.
            using var durchsicht = await person.PostAsJsonAsync($"/api/mandanten/{sonnenstrom}/pruefung/durchsichten", new { jahr = 2026 });
            Assert.AreEqual(HttpStatusCode.OK, durchsicht.StatusCode, await durchsicht.Content.ReadAsStringAsync());
        }

        // Every file in the store when the backup runs: the ones written above, the uploaded and the demo Belege.
        s_files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        await foreach (var stored in documents.ListAsync(CancellationToken.None))
        {
            await using var stream = (await documents.OpenReadAsync(stored.Name, CancellationToken.None))!;
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            s_files[stored.Name] = copy.ToArray();
        }

        using var key = RSA.Create(3072);
        s_privateKey = key.ExportPkcs8PrivateKeyPem();
        s_keyId = BackupEncryption.KeyId(key);
        using var admin = s_factory.CreateWebClient();
        await BackupTests.RegisterKeyAsync(admin, key);
        s_token = (await BackupTests.CreateTokenAsync(admin)).Token;

        s_root = NewFolder();
        s_store = new BackupStore(s_root);
        using var device = BackupTests.DeviceClient(s_factory, s_token);
        s_run = await new BackupClient(device, s_store, s_time).RunAsync(CancellationToken.None);
        s_before = await ReadAllTablesAsync(s_factory.ConnectionString);
    }

    [ClassCleanup]
    public static async Task StopAsync()
    {
        await s_factory.DisposeAsync();
        Directory.Delete(s_root, recursive: true);
    }

    [TestMethod]
    public async Task T10_Backup_RestoredIntoAnEmptySystem_BringsEverythingBackUnchanged()
    {
        using var key = PrivateKey();
        var target = TestDatabase.NewConnectionString();
        var files = NewFolder();
        try
        {
            await TestDatabase.MigrateAsync(target);
            await using var connection = new SqlConnection(target);
            await connection.OpenAsync();

            var restored = await BackupRestore.RestoreAsync(s_store, s_run.SetName, key, connection, files, CancellationToken.None);

            var before = s_before;
            var after = await ReadAllTablesAsync(target);
            CollectionAssert.AreEquivalent(before.Keys, after.Keys);
            foreach (var (table, rows) in before)
            {
                // The report of this very backup arrived after the database was read; it is the one row that cannot be in it.
                var expected = table == "[ops].[BackupRuns]"
                    ? [.. rows.Where(row => !row.Contains(s_run.SetName, StringComparison.Ordinal))]
                    : rows;
                CollectionAssert.AreEqual(expected, after[table], $"{table} differs after the restore.");
            }

            Assert.IsGreaterThan(50, before.Values.Sum(rows => rows.Length), "The rehearsal must run with real amounts of data.");
            Assert.IsNotEmpty(before["[core].[Mandanten]"]);
            Assert.IsNotEmpty(before["[audit].[Entries]"]);
            foreach (var table in new[]
                     {
                         "Buchungen", "BuchungPositionen", "Belege", "BelegErkennungen", "Wirtschaftsgueter", "UvaMeldungen", "Vorlagen",
                         "Strecken", "Fahrten", "FahrtenJahresuebernahmen", "EigenverbrauchJahre", "EigenverbrauchQuellen", "EigenverbrauchRechnungszeilen",
                         "Uebernahmen", "UebernahmeKontrollsummen", "UebernahmeZeilen",

                         // The invoices and cases of the demo mode: taken over, issued, paid, a draft, every state of a case.
                         "Rechnungen", "RechnungPositionen", "Vermittlungsfaelle", "Rechnungseinstellungen",

                         // A closed year, and a pair that is not double.
                         "AbgeschlosseneJahre", "NichtDoppelt",

                         // The invented threads of the Assistent with their answers and a card.
                         "AssistentThreads", "AssistentNachrichten", "AssistentKarten",

                         // The demo statement of the bank: its import, lines, two assignments and a learned rule.
                         "Bankimporte", "Bankbewegungen", "Bankzuordnungen", "Bankregeln",

                         // The Prüflauf: a decision „bewusst so“, the last run of a year and its review by the language model.
                         "Pruefentscheidungen", "Prueflaeufe", "PruefDurchsichten",

                         // The invented Unterlagen with their sections and embeddings, and the use of the general ones.
                         "Unterlagen", "UnterlageAbschnitte", "MandantUnterlagen", "MandantUnterlageAbschnitte", "AllgemeinerVerbrauch",

                         // The Lohnzettel of the Arbeitnehmerveranlagung, one with its PDF; the settings of a year, and an
                         // Einreichung with a correction taken back.
                         "Lohnzettel", "VeranlagungJahre", "VeranlagungEinreichungen",

                         // The Postfachimport: a folder of the Mandant, a fetched mail and an attachment held back.
                         "PostfachOrdner", "PostfachNachrichten", "PostfachAnhaenge",
                     })
            {
                Assert.IsNotEmpty(before[$"[core].[{table}]"], $"The rehearsal must cover the table {table}.");
            }

            Assert.IsNotEmpty(before["[ops].[PostfachVerbindungen]"], "The rehearsal must cover the connections to the mailboxes.");
            foreach (var table in new[] { "PostfachSammelordner", "PostfachSammelordnerMandanten", "PostfachSichtungen", "PostfachZuordnungen" })
            {
                Assert.IsNotEmpty(before[$"[ops].[{table}]"], $"The rehearsal must cover the shared folders: {table}.");
            }

            Assert.AreEqual(before.Sum(entry => (long)entry.Value.Length) - 1, restored.Rows);

            // The fixed-length checksums of the takeover come back exactly, without padding or trimming.
            StringAssert.Contains(string.Join("\n", after["[core].[Uebernahmen]"]), new string('a', 63) + "1");
            StringAssert.Contains(string.Join("\n", after["[core].[UebernahmeZeilen]"]), new string('b', 64));

            CollectionAssert.AreEquivalent(s_files.Keys, restored.FileHashes.Keys.ToArray());
            CollectionAssert.IsSubsetOf(s_documents.Keys, s_files.Keys);
            foreach (var (name, content) in s_files)
            {
                CollectionAssert.AreEqual(content, await File.ReadAllBytesAsync(Path.Combine(files, name)), $"{name} differs after the restore.");
                Assert.AreEqual(Convert.ToHexStringLower(SHA256.HashData(content)), restored.FileHashes[name]);
            }

            // Every Beleg that had its file has it again, and the file is the one its fingerprint names.
            var belege = after["[core].[Belege]"].Select(row => System.Text.Json.JsonDocument.Parse(row).RootElement)
                .Select(row => (Id: row.GetProperty("Id").GetGuid(), DocumentId: row.GetProperty("DocumentId").GetString()!, Sha256: row.GetProperty("Sha256").GetString()!))
                .Where(beleg => s_files.ContainsKey(beleg.DocumentId))
                .ToList();
            Assert.IsGreaterThanOrEqualTo(2, belege.Count, "The uploaded Beleg and the demo Belege.");
            Assert.IsTrue(belege.Any(beleg => beleg.Id == s_uploaded.Id), "The uploaded Beleg must be in the rehearsal.");
            foreach (var beleg in belege)
            {
                var restoredFile = await File.ReadAllBytesAsync(Path.Combine(files, beleg.DocumentId));
                Assert.AreEqual(beleg.Sha256, Convert.ToHexStringLower(SHA256.HashData(restoredFile)), $"The file of Beleg {beleg.Id} differs after the restore.");
            }

            Assert.AreEqual(s_uploaded.Sha256, Convert.ToHexStringLower(SHA256.HashData(TestFiles.Pdf(Marker))));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task T10_RestoredApplication_Works_AndShowsTheSameData()
    {
        using var key = PrivateKey();
        var target = TestDatabase.NewConnectionString();
        var files = NewFolder();
        try
        {
            await TestDatabase.MigrateAsync(target);
            await using (var connection = new SqlConnection(target))
            {
                await connection.OpenAsync();
                await BackupRestore.RestoreAsync(s_store, s_run.SetName, key, connection, files, CancellationToken.None);
            }

            // A second application on the restored database: what people see must be the same.
            await using var restoredApp = new RestoredApplication(target);
            using var original = s_factory.CreateWebClient();
            using var restored = restoredApp.CreateClient();

            var mandantenBefore = await original.GetStringAsync("/api/mandanten");
            var mandantenAfter = await restored.GetStringAsync("/api/mandanten");
            var usersBefore = await original.GetStringAsync("/api/users");
            var usersAfter = await restored.GetStringAsync("/api/users");

            Assert.AreEqual(mandantenBefore, mandantenAfter);
            Assert.AreEqual(usersBefore, usersAfter);
            Assert.Contains("\"id\"", mandantenAfter);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task WhatLiesOnTheNas_IsCompleteAndUnreadable()
    {
        var problems = await BackupRestore.VerifyAsync(s_store, s_run.SetName, CancellationToken.None);
        var manifest = await BackupStore.ReadManifestAsync(s_store.SetPath(s_run.SetName), CancellationToken.None);
        var mandantName = s_before["[core].[Mandanten]"][0];
        using var document = System.Text.Json.JsonDocument.Parse(mandantName);
        var name = document.RootElement.GetProperty("Name").GetString()!;

        Assert.IsEmpty(problems);
        Assert.AreEqual(s_keyId, manifest.KeyId);
        Assert.HasCount(s_files.Count, manifest.Files);
        Assert.IsTrue(File.Exists(Path.Combine(s_store.SetPath(s_run.SetName), BackupStore.ChecksumFile)));
        foreach (var file in Directory.EnumerateFiles(s_root, "*.hbk", SearchOption.AllDirectories))
        {
            var bytes = await File.ReadAllBytesAsync(file);
            foreach (var clear in new[] { Marker, name, "example.invalid" })
            {
                Assert.IsLessThan(0, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(clear)), $"{Path.GetFileName(file)} contains clear text.");
                Assert.IsLessThan(0, bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(clear)), $"{Path.GetFileName(file)} contains clear text.");
            }
        }
    }

    [TestMethod]
    public async Task ApplicationKnowsAboutTheBackup()
    {
        using var admin = s_factory.CreateWebClient();

        var status = await admin.GetFromJsonAsync<BackupTests.StatusBody>("/api/admin/backup");

        Assert.AreEqual("Current", status!.State);
        var run = status.RecentRuns.Single(candidate => candidate.SetName == s_run.SetName);
        Assert.AreEqual(s_run.DatabaseBytes, run.DatabaseBytes);
        Assert.AreEqual(s_files.Count, run.FileCount);
    }

    [TestMethod]
    public async Task NextBackup_FetchesOnlyWhatIsNew_AndKeepsBothBackupsComplete()
    {
        using var copy = CopyOfTheNas();
        var documents = s_factory.Services.GetRequiredService<IDocumentStore>();
        var added = $"beleg-{Guid.NewGuid():N}.pdf";
        await documents.WriteAsync(added, new MemoryStream(RandomNumberGenerator.GetBytes(3000)), CancellationToken.None);
        var requests = new RecordingHandler(s_factory.Server.CreateHandler());
        using var device = new HttpClient(requests) { BaseAddress = s_factory.Server.BaseAddress };
        device.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s_token);

        var second = await new BackupClient(device, copy.Store, new AdjustableTime(s_time.GetUtcNow().AddDays(1))).RunAsync(CancellationToken.None);

        // Other tests of this class add (and delete) files of their own at the same time; what counts is which ones travelled.
        Assert.Contains($"/api/backup/files/{added}", requests.Paths);
        foreach (var known in s_files.Keys)
        {
            Assert.DoesNotContain($"/api/backup/files/{known}", requests.Paths, "A file that is already there must not travel again.");
        }

        Assert.AreEqual(requests.Fetched.Count(path => path.StartsWith("/api/backup/files/", StringComparison.Ordinal)), second.NewFiles);
        Assert.IsGreaterThanOrEqualTo(s_files.Count + 1, second.FileCount);
        Assert.HasCount(2, copy.Store.ListSets());
        Assert.IsEmpty(await BackupRestore.VerifyAsync(copy.Store, s_run.SetName, CancellationToken.None));
        Assert.IsEmpty(await BackupRestore.VerifyAsync(copy.Store, second.SetName, CancellationToken.None));
        Assert.IsFalse(Directory.Exists(copy.Store.Incoming));
    }

    [TestMethod]
    [DataRow("/api/backup/database")]
    [DataRow("/api/backup/files/")]
    [DataRow("/api/backup/completed")]
    public async Task InterruptedBackup_LeavesTheEarlierOneUntouched(string failingPath)
    {
        using var copy = CopyOfTheNas();
        var documents = s_factory.Services.GetRequiredService<IDocumentStore>();
        await documents.WriteAsync($"beleg-{Guid.NewGuid():N}.pdf", new MemoryStream(RandomNumberGenerator.GetBytes(600_000)), CancellationToken.None);
        using var device = new HttpClient(new CutOffHandler(s_factory.Server.CreateHandler(), failingPath)) { BaseAddress = s_factory.Server.BaseAddress };
        device.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s_token);
        var client = new BackupClient(device, copy.Store, new AdjustableTime(s_time.GetUtcNow().AddDays(1)));

        if (failingPath.EndsWith("completed", StringComparison.Ordinal))
        {
            // Everything is stored; only the report did not get through. The backup exists, the application will warn.
            await Assert.ThrowsExactlyAsync<BackupFailedException>(() => client.RunAsync(CancellationToken.None));
            Assert.HasCount(2, copy.Store.ListSets());
        }
        else
        {
            await Assert.ThrowsExactlyAsync<BackupFailedException>(() => client.RunAsync(CancellationToken.None));
            Assert.HasCount(1, copy.Store.ListSets(), "A backup that was not fetched completely must not count as one.");
        }

        Assert.IsEmpty(await BackupRestore.VerifyAsync(copy.Store, s_run.SetName, CancellationToken.None), "The earlier backup was damaged.");
        Assert.IsEmpty(Directory.EnumerateFiles(copy.Store.Files, "*.part"));

        // The next run starts clean and succeeds.
        using var retryDevice = BackupTests.DeviceClient(s_factory, s_token);
        var retry = await new BackupClient(retryDevice, copy.Store, new AdjustableTime(s_time.GetUtcNow().AddDays(2))).RunAsync(CancellationToken.None);
        Assert.IsEmpty(await BackupRestore.VerifyAsync(copy.Store, retry.SetName, CancellationToken.None));
    }

    [TestMethod]
    public async Task FileDeletedBetweenPlanAndFetch_StartsAgainOnceWithAFreshPlan_AndTheSetIsWhole()
    {
        using var copy = CopyOfTheNas();
        var documents = s_factory.Services.GetRequiredService<IDocumentStore>();
        var gone = $"beleg-{Guid.NewGuid():N}.pdf";
        var stays = $"beleg-{Guid.NewGuid():N}.pdf";
        await documents.WriteAsync(gone, new MemoryStream(RandomNumberGenerator.GetBytes(2000)), CancellationToken.None);
        await documents.WriteAsync(stays, new MemoryStream(RandomNumberGenerator.GetBytes(2000)), CancellationToken.None);

        // The file goes while the first database is fetched, after the plan named it: like a Beleg deleted for good just then.
        var requests = new RecordingHandler(new DeleteDuringDatabaseHandler(s_factory.Server.CreateHandler(), documents, gone));
        using var device = new HttpClient(requests) { BaseAddress = s_factory.Server.BaseAddress };
        device.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s_token);
        var messages = new List<string>();

        var run = await new BackupClient(device, copy.Store, new AdjustableTime(s_time.GetUtcNow().AddDays(1)), messages.Add).RunAsync(CancellationToken.None);

        Assert.AreEqual(2, requests.Paths.Count(path => path == "/api/backup/plan"), "Started again once with a fresh plan.");
        Assert.AreEqual(1, requests.Paths.Count(path => path == $"/api/backup/files/{stays}"), "What the first attempt fetched is not fetched again.");
        Assert.IsTrue(messages.Any(message => message.Contains(gone, StringComparison.Ordinal)), "The log says what happened.");
        var manifest = await BackupStore.ReadManifestAsync(copy.Store.SetPath(run.SetName), CancellationToken.None);
        Assert.IsFalse(manifest.Files.Any(file => file.Name == gone), "The deleted file is not part of the set.");
        Assert.IsTrue(manifest.Files.Any(file => file.Name == stays));
        Assert.IsEmpty(await BackupRestore.VerifyAsync(copy.Store, run.SetName, CancellationToken.None));
        Assert.IsFalse(Directory.Exists(copy.Store.Incoming));
    }

    [TestMethod]
    public async Task ChangedFileOnTheNas_IsFound_AndNothingIsRestoredFromIt()
    {
        using var key = PrivateKey();
        using var copy = CopyOfTheNas();
        var victim = copy.Store.StoredFilePath("beleg-2026-0002.jpg");
        var bytes = await File.ReadAllBytesAsync(victim);
        bytes[bytes.Length / 2] ^= 0x40;
        await File.WriteAllBytesAsync(victim, bytes);
        var target = TestDatabase.NewConnectionString();
        var files = NewFolder();
        try
        {
            await TestDatabase.MigrateAsync(target);
            await using var connection = new SqlConnection(target);
            await connection.OpenAsync();

            var problems = await BackupRestore.VerifyAsync(copy.Store, s_run.SetName, CancellationToken.None);
            var exception = await Assert.ThrowsExactlyAsync<BackupFormatException>(
                () => BackupRestore.RestoreAsync(copy.Store, s_run.SetName, key, connection, files, CancellationToken.None));

            Assert.HasCount(1, problems);
            Assert.Contains("beleg-2026-0002.jpg", problems[0].File);
            Assert.Contains("nothing was restored", exception.Message);
            Assert.AreEqual(0, (await ReadAllTablesAsync(target)).Where(entry => entry.Key != "[dbo].[__EFMigrationsHistory]").Sum(entry => entry.Value.Length));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task Restore_IntoADatabaseThatHasData_IsRefused()
    {
        using var key = PrivateKey();
        var files = NewFolder();
        try
        {
            await using var connection = new SqlConnection(s_factory.ConnectionString);
            await connection.OpenAsync();

            var exception = await Assert.ThrowsExactlyAsync<BackupFormatException>(
                () => BackupRestore.RestoreAsync(s_store, s_run.SetName, key, connection, files, CancellationToken.None));

            Assert.Contains("not empty", exception.Message);
            CollectionAssert.AreEqual(s_before["[core].[Mandanten]"], (await ReadAllTablesAsync(s_factory.ConnectionString))["[core].[Mandanten]"]);
        }
        finally
        {
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task Restore_IntoADatabaseOfAnotherVersion_IsRefused_AndSaysWhichVersionIsNeeded()
    {
        using var key = PrivateKey();
        var target = TestDatabase.NewConnectionString();
        var files = NewFolder();
        try
        {
            string newest;
            await using (var context = StandaloneAppDbContext.Create(target))
            {
                var migrations = context.Database.GetMigrations().ToList();
                newest = migrations[^1];
                await context.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(migrations[^2]);
            }

            await using var connection = new SqlConnection(target);
            await connection.OpenAsync();

            var exception = await Assert.ThrowsExactlyAsync<BackupFormatException>(
                () => BackupRestore.RestoreAsync(s_store, s_run.SetName, key, connection, files, CancellationToken.None));

            Assert.Contains(newest, exception.Message);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task Restore_WithAnotherPrivateKey_Fails_AndLeavesTheDatabaseEmpty()
    {
        using var otherKey = RSA.Create(3072);
        var target = TestDatabase.NewConnectionString();
        var files = NewFolder();
        try
        {
            await TestDatabase.MigrateAsync(target);
            await using var connection = new SqlConnection(target);
            await connection.OpenAsync();

            await Assert.ThrowsExactlyAsync<BackupFormatException>(
                () => BackupRestore.RestoreAsync(s_store, s_run.SetName, otherKey, connection, files, CancellationToken.None));

            Assert.AreEqual(0, (await ReadAllTablesAsync(target)).Where(entry => entry.Key != "[dbo].[__EFMigrationsHistory]").Sum(entry => entry.Value.Length));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(files, recursive: true);
        }
    }

    [TestMethod]
    public async Task CommandLine_ListsAndVerifies_AndReportsDamageByItsExitCode()
    {
        using var copy = CopyOfTheNas();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var list = await Cli.RunAsync(["list", "--dir", copy.Root], output, error, CancellationToken.None);
        var verify = await Cli.RunAsync(["verify", "--dir", copy.Root], output, error, CancellationToken.None);
        File.Delete(copy.Store.StoredFilePath("leer.txt"));
        var verifyDamaged = await Cli.RunAsync(["verify", "--dir", copy.Root], output, error, CancellationToken.None);
        var unknownSet = await Cli.RunAsync(["verify", "--dir", copy.Root, "--set", "2020-01-01T00-00-00Z"], output, error, CancellationToken.None);
        var unknownCommand = await Cli.RunAsync(["delete-everything"], output, error, CancellationToken.None);

        Assert.AreEqual(0, list);
        Assert.AreEqual(0, verify);
        Assert.AreEqual(1, verifyDamaged);
        Assert.AreEqual(2, unknownSet);
        Assert.AreEqual(2, unknownCommand);
        Assert.Contains(s_run.SetName, output.ToString());
        Assert.Contains("leer.txt.hbk is missing", output.ToString());
    }

    [TestMethod]
    public async Task BuiltTool_RestoresABackup_WhenStartedAsItsOwnProgram()
    {
        // The other tests call the tool's code inside the test process. This one starts the tool as
        // it is shipped, with its own settings: a setting that keeps it from reaching a database shows only here.
        var target = TestDatabase.NewConnectionString();
        var folder = NewFolder();
        try
        {
            await TestDatabase.MigrateAsync(target);
            var keyFile = Path.Combine(folder, "key.pem");
            await File.WriteAllTextAsync(keyFile, s_privateKey);
            var start = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var argument in new[]
                     {
                         Path.Combine(AppContext.BaseDirectory, "hb-backup.dll"), "restore", "--dir", s_root, "--set", s_run.SetName,
                         "--key", keyFile, "--database", target, "--files", Path.Combine(folder, "files"),
                     })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = System.Diagnostics.Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            Assert.AreEqual(0, process.ExitCode, $"{output}{error}");
            Assert.Contains("Restored:", output);
            CollectionAssert.AreEqual(s_before["[core].[Mandanten]"], (await ReadAllTablesAsync(target))["[core].[Mandanten]"]);
            Assert.IsTrue(File.Exists(Path.Combine(folder, "files", "beleg-2026-0001.pdf")));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await TestDatabase.DropAsync(target);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Every table with every row as text, read by the database itself and independent of the backup code.</summary>
    private static async Task<Dictionary<string, string[]>> ReadAllTablesAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT QUOTENAME(s.name) + '.' + QUOTENAME(t.name) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.is_ms_shipped = 0";
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            var rows = new List<string>();
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT (SELECT t.* FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER) FROM {table} t";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add(reader.GetString(0));
            }

            rows.Sort(StringComparer.Ordinal);
            result[table] = [.. rows];
        }

        return result;
    }

    private static RSA PrivateKey()
    {
        var key = RSA.Create();
        key.ImportFromPem(s_privateKey);
        return key;
    }

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hb-nas-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static NasCopy CopyOfTheNas()
    {
        var root = NewFolder();
        foreach (var file in Directory.EnumerateFiles(s_root, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(s_root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return new NasCopy(root);
    }

    /// <summary>A copy of the backup folder for tests that change it.</summary>
    private sealed class NasCopy(string root) : IDisposable
    {
        public string Root { get; } = root;

        public BackupStore Store { get; } = new(root);

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private sealed class AdjustableTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Notes which paths the device asked for.</summary>
    private sealed class RecordingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Paths { get; } = new();

        /// <summary>The paths that were answered with success.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Fetched { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Enqueue(request.RequestUri!.AbsolutePath);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                Fetched.Enqueue(request.RequestUri!.AbsolutePath);
            }

            return response;
        }
    }

    /// <summary>Deletes one stored file in the application the first time the database is fetched.</summary>
    private sealed class DeleteDuringDatabaseHandler(HttpMessageHandler inner, IDocumentStore documents, string name) : DelegatingHandler(inner)
    {
        private int _done;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/backup/database" && Interlocked.Exchange(ref _done, 1) == 0)
            {
                await documents.DeleteAsync(name, cancellationToken);
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Lets the connection break in the middle of one kind of request, like a line that drops.</summary>
    private sealed class CutOffHandler(HttpMessageHandler inner, string failingPath) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (!path.StartsWith(failingPath, StringComparison.Ordinal))
            {
                return await base.SendAsync(request, cancellationToken);
            }

            if (request.Method == HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }

            // The answer starts well and then simply ends: half of the file arrives.
            using var complete = await base.SendAsync(request, cancellationToken);
            var bytes = await complete.Content.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes[..(bytes.Length / 2)]) };
        }
    }

    /// <summary>The application started on a restored database.</summary>
    private sealed class RestoredApplication(string connectionString) : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Database", connectionString);
            builder.UseSetting("App:Mode", "Demo");
        }
    }
}
