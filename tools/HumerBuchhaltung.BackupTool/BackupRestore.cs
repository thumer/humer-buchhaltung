using System.Data.Common;
using System.IO.Pipelines;
using System.Security.Cryptography;
using HumerBuchhaltung.Backup;

namespace HumerBuchhaltung.BackupTool;

/// <summary>One problem found while checking a backup set.</summary>
public sealed record VerifyProblem(string File, string Problem);

/// <summary>What a restore brought back.</summary>
public sealed record RestoreResult(long Rows, int Tables, IReadOnlyDictionary<string, string> FileHashes);

public static class BackupRestore
{
    /// <summary>
    /// Checks a set without any key: every part is present, has the recorded checksum and is
    /// a complete encrypted file. This is what can be checked on the NAS at any time.
    /// </summary>
    public static async Task<IReadOnlyList<VerifyProblem>> VerifyAsync(BackupStore store, string setName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var problems = new List<VerifyProblem>();
        var setPath = store.SetPath(setName);
        Manifest manifest;
        try
        {
            manifest = await BackupStore.ReadManifestAsync(setPath, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or BackupFormatException or System.Text.Json.JsonException)
        {
            return [new VerifyProblem(BackupStore.ManifestName, $"cannot be read: {exception.Message}")];
        }

        await CheckAsync(Path.Combine(setPath, BackupStore.DatabaseFile), manifest.Database, manifest.KeyId, problems, cancellationToken);
        foreach (var file in manifest.Files)
        {
            await CheckAsync(store.StoredFilePath(file.Name), file, manifest.KeyId, problems, cancellationToken);
        }

        return problems;
    }

    /// <summary>
    /// Brings a set back: the database into an empty database of the same schema, the stored
    /// files into a folder. Needs the private key. Checks the set first and stops at any doubt.
    /// </summary>
    public static async Task<RestoreResult> RestoreAsync(
        BackupStore store,
        string setName,
        RSA privateKey,
        DbConnection database,
        string filesTarget,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(database);

        var problems = await VerifyAsync(store, setName, cancellationToken);
        if (problems.Count > 0)
        {
            throw new BackupFormatException(
                "The backup set is damaged; nothing was restored. " + string.Join("; ", problems.Select(problem => $"{problem.File} {problem.Problem}")));
        }

        var setPath = store.SetPath(setName);
        var manifest = await BackupStore.ReadManifestAsync(setPath, cancellationToken);

        // Decrypted straight into the database; the clear text never lies on disk.
        var pipe = new Pipe();
        var decrypt = Task.Run(
            async () =>
            {
                Exception? failure = null;
                try
                {
                    await using var encrypted = File.OpenRead(Path.Combine(setPath, BackupStore.DatabaseFile));
                    await using var clear = pipe.Writer.AsStream(leaveOpen: true);
                    await BackupEncryption.DecryptAsync(encrypted, clear, privateKey, cancellationToken);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                await pipe.Writer.CompleteAsync(failure);
            },
            cancellationToken);

        DumpSummary summary;
        try
        {
            // A damaged file ends this read with the error of the decryption, before anything is committed.
            await using var clear = pipe.Reader.AsStream();
            summary = await DatabaseDump.RestoreAsync(clear, database, cancellationToken);
        }
        finally
        {
            await decrypt;
        }

        Directory.CreateDirectory(filesTarget);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            var target = Path.Combine(filesTarget, file.Name);
            await using (var encrypted = File.OpenRead(store.StoredFilePath(file.Name)))
            await using (var clear = File.Create(target))
            {
                await BackupEncryption.DecryptAsync(encrypted, clear, privateKey, cancellationToken);
            }

            hashes[file.Name] = await BackupStore.HashAsync(target, cancellationToken);
        }

        return new RestoreResult(summary.TotalRows, summary.RowsByTable.Count, hashes);
    }

    private static async Task CheckAsync(string path, ManifestFile expected, string keyId, List<VerifyProblem> problems, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            problems.Add(new VerifyProblem(name, "is missing"));
            return;
        }

        if (await BackupStore.HashAsync(path, cancellationToken) != expected.Sha256)
        {
            problems.Add(new VerifyProblem(name, "has changed since it was stored (checksum differs)"));
            return;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var info = await BackupEncryption.ScanAsync(stream, cancellationToken);
            if (info.KeyId != keyId)
            {
                problems.Add(new VerifyProblem(name, "is encrypted for another key than the manifest says"));
            }
        }
        catch (BackupFormatException exception)
        {
            problems.Add(new VerifyProblem(name, exception.Message));
        }
    }
}
