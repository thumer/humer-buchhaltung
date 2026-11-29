using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using HumerBuchhaltung.Backup;

namespace HumerBuchhaltung.BackupTool;

/// <summary>One encrypted file of a backup set as the manifest lists it.</summary>
public sealed record ManifestFile(string Name, long Bytes, string Sha256);

/// <summary>
/// Describes one backup set: what it consists of and the checksum of every part. The files
/// themselves lie once in the shared store, because a stored file never changes.
/// </summary>
public sealed record Manifest(
    int Format,
    DateTimeOffset CreatedAt,
    string AppVersion,
    string KeyId,
    ManifestFile Database,
    IReadOnlyList<ManifestFile> Files);

/// <summary>
/// The folder backups are kept in:
/// <code>
/// sets/2026-11-29T02-30-00Z/   one folder per complete backup: database.hbk, manifest.json, SHA256SUMS
/// store/                       the encrypted files (Belege), shared by all sets
/// incoming/                    a backup while it is being fetched
/// </code>
/// A set appears under <c>sets</c> only when it is complete, by renaming its folder. An
/// interrupted run therefore never damages or replaces an earlier backup.
/// </summary>
public sealed class BackupStore
{
    public const string DatabaseFile = "database.hbk";
    public const string ManifestName = "manifest.json";
    public const string ChecksumFile = "SHA256SUMS";
    public const string Extension = ".hbk";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public BackupStore(string root)
    {
        Root = Path.GetFullPath(root);
        Sets = Path.Combine(Root, "sets");
        Files = Path.Combine(Root, "store");
        Incoming = Path.Combine(Root, "incoming");
        Directory.CreateDirectory(Sets);
        Directory.CreateDirectory(Files);
    }

    public string Root { get; }

    public string Sets { get; }

    public string Files { get; }

    public string Incoming { get; }

    public static string SetName(DateTimeOffset moment) =>
        moment.UtcDateTime.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'", CultureInfo.InvariantCulture);

    public static DateTimeOffset? SetTime(string name) =>
        DateTimeOffset.TryParseExact(name, "yyyy-MM-dd'T'HH-mm-ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var moment)
            ? moment
            : null;

    /// <summary>The complete sets, newest first.</summary>
    public IReadOnlyList<(string Name, DateTimeOffset Time)> ListSets() =>
    [
        .. new DirectoryInfo(Sets).EnumerateDirectories()
            .Select(directory => (directory.Name, Time: SetTime(directory.Name)))
            .Where(entry => entry.Time is not null)
            .Select(entry => (entry.Name, entry.Time!.Value))
            .OrderByDescending(entry => entry.Value),
    ];

    public string SetPath(string name) => Path.Combine(Sets, name);

    public string StoredFilePath(string name) => Path.Combine(Files, name + Extension);

    public static async Task<Manifest> ReadManifestAsync(string setPath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(Path.Combine(setPath, ManifestName));
        return await JsonSerializer.DeserializeAsync<Manifest>(stream, Json, cancellationToken)
            ?? throw new BackupFormatException("The manifest of the backup set is empty.");
    }

    public static async Task WriteManifestAsync(string setPath, Manifest manifest, CancellationToken cancellationToken)
    {
        await using (var stream = File.Create(Path.Combine(setPath, ManifestName)))
        {
            await JsonSerializer.SerializeAsync(stream, manifest, Json, cancellationToken);
        }

        // In the format of "sha256sum", so that the set can be checked with ordinary tools too.
        var manifestHash = await HashAsync(Path.Combine(setPath, ManifestName), cancellationToken);
        await File.WriteAllLinesAsync(
            Path.Combine(setPath, ChecksumFile),
            [$"{manifest.Database.Sha256}  {DatabaseFile}", $"{manifestHash}  {ManifestName}"],
            cancellationToken);
    }

    public static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    /// <summary>
    /// Which sets stay: the newest of each of the last 30 days, the newest of each of the last
    /// 12 months, and the newest of every year for good. Only days, months and years that have
    /// a backup count: after a pause the 30 most recent days with a backup stay, not fewer.
    /// </summary>
    public static IReadOnlySet<string> SetsToKeep(IEnumerable<(string Name, DateTimeOffset Time)> sets)
    {
        var ordered = sets.OrderByDescending(set => set.Time).ToList();
        var keep = new HashSet<string>(StringComparer.Ordinal);

        void KeepNewestOfEach<TKey>(Func<DateTimeOffset, TKey> period, int periods)
            where TKey : notnull
        {
            foreach (var group in ordered.GroupBy(set => period(set.Time)).Take(periods))
            {
                keep.Add(group.First().Name);
            }
        }

        KeepNewestOfEach(time => time.UtcDateTime.Date, 30);
        KeepNewestOfEach(time => (time.UtcDateTime.Year, time.UtcDateTime.Month), 12);
        KeepNewestOfEach(time => time.UtcDateTime.Year, int.MaxValue);
        return keep;
    }

    /// <summary>
    /// Removes the sets that are no longer kept, then every stored file no remaining set
    /// refers to. Returns how many sets and files were removed.
    /// </summary>
    public async Task<(int Sets, int Files)> ThinOutAsync(CancellationToken cancellationToken)
    {
        var all = ListSets();
        var keep = SetsToKeep(all);
        var removedSets = 0;
        foreach (var (name, _) in all.Where(set => !keep.Contains(set.Name)))
        {
            Directory.Delete(SetPath(name), recursive: true);
            removedSets++;
        }

        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in keep)
        {
            var manifest = await ReadManifestAsync(SetPath(name), cancellationToken);
            referenced.UnionWith(manifest.Files.Select(file => file.Name + Extension));
        }

        var removedFiles = 0;
        foreach (var file in new DirectoryInfo(Files).EnumerateFiles($"*{Extension}").Where(file => !referenced.Contains(file.Name)))
        {
            file.Delete();
            removedFiles++;
        }

        return (removedSets, removedFiles);
    }
}
