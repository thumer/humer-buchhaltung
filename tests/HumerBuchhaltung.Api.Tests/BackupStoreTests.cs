using System.Security.Cryptography;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.BackupTool;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>How the tool on the NAS keeps backups: which ones stay, and when it fetches the next.</summary>
[TestClass]
public sealed class BackupStoreTests
{
    private static readonly DateTimeOffset Newest = new(2026, 11, 29, 2, 30, 0, TimeSpan.Zero);

    private static (string Name, DateTimeOffset Time) Set(DateTimeOffset time) => (BackupStore.SetName(time), time);

    [TestMethod]
    public void Retention_KeepsThirtyDays_TwelveMonths_AndEveryYear()
    {
        // One backup every night for almost three years, and a second one on the newest day.
        var sets = Enumerable.Range(0, 1064).Select(day => Set(Newest.AddDays(-day))).ToList();
        sets.Add(Set(Newest.AddHours(-1)));

        var keep = BackupStore.SetsToKeep(sets);

        Assert.Contains("2026-11-29T02-30-00Z", keep);
        Assert.DoesNotContain("2026-11-29T01-30-00Z", keep, "Of one day the newest backup stays.");
        Assert.Contains("2026-11-01T02-30-00Z", keep);
        Assert.Contains("2026-10-31T02-30-00Z", keep, "The thirtieth day.");
        Assert.DoesNotContain("2026-10-30T02-30-00Z", keep, "Older than thirty days and not the last of its month.");
        foreach (var monthEnd in new[] { "2026-09-30", "2026-06-30", "2026-02-28", "2026-01-31", "2025-12-31" })
        {
            Assert.Contains($"{monthEnd}T02-30-00Z", keep, "The last backup of each of the last twelve months stays.");
        }

        Assert.DoesNotContain("2025-11-30T02-30-00Z", keep, "The thirteenth month back.");
        Assert.Contains("2024-12-31T02-30-00Z", keep, "The last backup of every year stays for good.");
        Assert.DoesNotContain("2024-06-30T02-30-00Z", keep);
        Assert.HasCount(41, keep);
    }

    [TestMethod]
    public void Retention_NeverRemovesTheOnlyBackup()
    {
        var old = Set(new DateTimeOffset(2019, 3, 4, 2, 30, 0, TimeSpan.Zero));

        var keep = BackupStore.SetsToKeep([old]);

        Assert.Contains(old.Name, keep);
    }

    [TestMethod]
    public async Task ThinningOut_RemovesOldBackups_AndOnlyTheFilesNoBackupNeedsAnymore()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hb-nas-{Guid.NewGuid():N}");
        try
        {
            var store = new BackupStore(root);
            await AddSetAsync(store, Newest, "immer-da.pdf", "neu.pdf");
            foreach (var day in Enumerable.Range(1, 28))
            {
                await AddSetAsync(store, Newest.AddDays(-day), "immer-da.pdf");
            }

            // 31 October: the thirtieth day, and the last backup of its month.
            await AddSetAsync(store, Newest.AddDays(-29), "immer-da.pdf", "noch-gebraucht.pdf");
            await AddSetAsync(store, Newest.AddDays(-30), "immer-da.pdf", "nur-im-alten.pdf");
            await AddSetAsync(store, Newest.AddDays(-31), "immer-da.pdf", "nur-im-alten.pdf");
            await File.WriteAllTextAsync(store.StoredFilePath("verwaist.pdf"), "x");

            var (sets, files) = await store.ThinOutAsync(CancellationToken.None);

            Assert.AreEqual(2, sets);
            Assert.AreEqual(2, files);
            Assert.HasCount(30, store.ListSets());
            Assert.IsTrue(File.Exists(store.StoredFilePath("immer-da.pdf")), "A file a remaining backup refers to was removed.");
            Assert.IsTrue(File.Exists(store.StoredFilePath("noch-gebraucht.pdf")), "A file a remaining backup refers to was removed.");
            Assert.IsFalse(File.Exists(store.StoredFilePath("nur-im-alten.pdf")));
            Assert.IsFalse(File.Exists(store.StoredFilePath("verwaist.pdf")));
            Assert.AreEqual(BackupStore.SetName(Newest), store.ListSets()[0].Name, "Newest first.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void FolderThatIsNotABackup_IsLeftAlone()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hb-nas-{Guid.NewGuid():N}");
        try
        {
            var store = new BackupStore(root);
            Directory.CreateDirectory(Path.Combine(store.Sets, "@eaDir"));
            Directory.CreateDirectory(Path.Combine(store.Sets, "meine Notizen"));

            Assert.IsEmpty(store.ListSets());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("2026-11-29T00:10:00Z", "2026-11-29T02:30:00+01:00", DisplayName = "Before the time of day: today")]
    [DataRow("2026-11-29T02:00:00Z", "2026-11-30T02:30:00+01:00", DisplayName = "After the time of day: tomorrow")]
    [DataRow("2026-11-29T01:30:00Z", "2026-11-30T02:30:00+01:00", DisplayName = "Exactly at the time of day: tomorrow")]
    [DataRow("2027-06-15T12:00:00Z", "2027-06-16T02:30:00+02:00", DisplayName = "Summer time")]
    [DataRow("2027-03-27T12:00:00Z", "2027-03-28T03:30:00+02:00", DisplayName = "The night the clocks go forward has no 02:30")]
    public void NextBackup_IsAtTheSetTimeOfDay_InLocalTime(string now, string expected)
    {
        var vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

        var next = Cli.NextOccurrence(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), new TimeOnly(2, 30), vienna);

        Assert.AreEqual(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), next);
        Assert.AreEqual(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture).Offset, next.Offset);
    }

    [TestMethod]
    public async Task Keygen_CreatesAKeyTheApplicationAccepts_AndNeverOverwritesOne()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hb-key-{Guid.NewGuid():N}");
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();

            var first = await Cli.RunAsync(["keygen", "--out", folder], output, error, CancellationToken.None);
            var privatePem = await File.ReadAllTextAsync(Path.Combine(folder, "backup-private-key.pem"));
            var second = await Cli.RunAsync(["keygen", "--out", folder], output, error, CancellationToken.None);

            using var publicKey = BackupEncryption.ImportPublicKey(await File.ReadAllTextAsync(Path.Combine(folder, "backup-public-key.pem")));
            using var privateKey = RSA.Create();
            privateKey.ImportFromPem(privatePem);
            Assert.AreEqual(0, first);
            Assert.AreEqual(4096, publicKey.KeySize);
            Assert.AreEqual(BackupEncryption.KeyId(publicKey), BackupEncryption.KeyId(privateKey));
            Assert.Contains(BackupEncryption.KeyId(publicKey), output.ToString());
            Assert.AreEqual(2, second);
            Assert.AreEqual(privatePem, await File.ReadAllTextAsync(Path.Combine(folder, "backup-private-key.pem")), "An existing key was replaced.");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [TestMethod]
    public async Task Pull_RefusesAnAddressWithoutEncryption()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Environment.SetEnvironmentVariable("HB_URL", "http://buchhaltung.example.invalid");
        try
        {
            var result = await Cli.RunAsync(["pull", "--once", "--dir", Path.GetTempPath()], output, error, CancellationToken.None);

            Assert.AreEqual(2, result);
            Assert.Contains("https", error.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("HB_URL", null);
        }
    }

    private static async Task AddSetAsync(BackupStore store, DateTimeOffset time, params string[] files)
    {
        var path = store.SetPath(BackupStore.SetName(time));
        Directory.CreateDirectory(path);
        await File.WriteAllTextAsync(Path.Combine(path, BackupStore.DatabaseFile), "x");
        foreach (var file in files)
        {
            await File.WriteAllTextAsync(store.StoredFilePath(file), "x");
        }

        await BackupStore.WriteManifestAsync(
            path,
            new Manifest(1, time, "test", "test", new ManifestFile(BackupStore.DatabaseFile, 1, "00"), [.. files.Select(file => new ManifestFile(file, 1, "00"))]),
            CancellationToken.None);
    }
}
