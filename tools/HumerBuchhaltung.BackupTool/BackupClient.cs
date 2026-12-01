using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using HumerBuchhaltung.Backup;

namespace HumerBuchhaltung.BackupTool;

/// <summary>What one run fetched.</summary>
public sealed record BackupRunResult(string SetName, long DatabaseBytes, int FileCount, long FileBytes, int NewFiles, int RemovedSets);

/// <summary>The backup could not be fetched; says in plain words why.</summary>
public sealed class BackupFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Fetches one backup from the application: the database as of now and every stored file
/// that is not here yet. Everything arrives encrypted and is stored as it arrives.
/// </summary>
/// <param name="http">Client with the application's address as base address and the backup token as bearer authorization.</param>
public sealed class BackupClient(HttpClient http, BackupStore store, TimeProvider time, Action<string>? log = null)
{
    private sealed record PlanFile(string Name, long Length);

    private sealed record Plan(string AppVersion, DateTimeOffset ServerTime, string KeyId, PlanFile[] Files);

    public static string Version { get; } =
        typeof(BackupClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    public async Task<BackupRunResult> RunAsync(CancellationToken cancellationToken)
    {
        // Whatever an interrupted run left behind is of no use; complete sets are untouched.
        if (Directory.Exists(store.Incoming))
        {
            Directory.Delete(store.Incoming, recursive: true);
        }

        foreach (var leftover in Directory.EnumerateFiles(store.Files, "*.part"))
        {
            File.Delete(leftover);
        }

        // Files fetched in this run, so that starting again does not fetch them twice.
        var fetched = new Dictionary<string, ManifestFile>(StringComparer.Ordinal);
        try
        {
            return await RunOnceAsync(fetched, cancellationToken);
        }
        catch (StoredFileGoneException gone)
        {
            // A Beleg deleted for good between plan and fetch: the application removes its row before its file, so a
            // fresh plan and database no longer name it. Starting again once keeps the set whole; a second time is an error.
            Say($"Stored file {gone.Name} was deleted in the application meanwhile; starting again with a fresh plan.");
            if (Directory.Exists(store.Incoming))
            {
                Directory.Delete(store.Incoming, recursive: true);
            }

            try
            {
                return await RunOnceAsync(fetched, cancellationToken);
            }
            catch (StoredFileGoneException again)
            {
                throw new BackupFailedException($"Stored file '{again.Name}' disappeared while it was fetched, also after starting again with a fresh plan.", again);
            }
        }
    }

    private async Task<BackupRunResult> RunOnceAsync(Dictionary<string, ManifestFile> fetched, CancellationToken cancellationToken)
    {
        var plan = await GetPlanAsync(cancellationToken);
        var setName = BackupStore.SetName(time.GetUtcNow());
        if (Directory.Exists(store.SetPath(setName)))
        {
            throw new BackupFailedException($"There already is a backup named {setName}; a backup is never overwritten.");
        }

        var working = Path.Combine(store.Incoming, setName);
        Directory.CreateDirectory(working);
        Say($"Fetching backup {setName} (application {plan.AppVersion}, {plan.Files.Length} stored files).");

        var databasePath = Path.Combine(working, BackupStore.DatabaseFile);
        var database = await DownloadAsync("api/backup/database", databasePath, plan.KeyId, cancellationToken);

        var previous = await PreviousFilesAsync(cancellationToken);
        var files = new List<ManifestFile>();
        var newFiles = 0;
        foreach (var file in plan.Files)
        {
            var path = store.StoredFilePath(file.Name);
            if (fetched.TryGetValue(file.Name, out var earlier) && File.Exists(path))
            {
                // Fetched by the attempt before this one: new to this set all the same.
                files.Add(earlier);
                newFiles++;
                continue;
            }

            if (File.Exists(path) && previous.TryGetValue(file.Name, out var known) && known.Bytes == new FileInfo(path).Length)
            {
                // A stored file never changes; what is here already is not fetched again.
                files.Add(known);
                continue;
            }

            var stored = await DownloadAsync($"api/backup/files/{Uri.EscapeDataString(file.Name)}", path, plan.KeyId, cancellationToken, file.Name) with { Name = file.Name };
            fetched[file.Name] = stored;
            files.Add(stored);
            newFiles++;
        }

        var manifest = new Manifest(1, time.GetUtcNow(), plan.AppVersion, plan.KeyId, database with { Name = BackupStore.DatabaseFile }, files);
        await BackupStore.WriteManifestAsync(working, manifest, cancellationToken);

        // The one step that makes the set exist: until here an interruption leaves everything as it was.
        Directory.Move(working, store.SetPath(setName));
        Directory.Delete(store.Incoming, recursive: true);

        var (removedSets, removedFiles) = await store.ThinOutAsync(cancellationToken);
        var result = new BackupRunResult(setName, database.Bytes, files.Count, files.Sum(file => file.Bytes), newFiles, removedSets);
        Say($"Stored: database {database.Bytes} bytes, {files.Count} files ({newFiles} new). Thinned out: {removedSets} sets, {removedFiles} files.");

        await ReportAsync(result, cancellationToken);
        return result;
    }
    private async Task<Plan> GetPlanAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => http.GetAsync("api/backup/plan", cancellationToken));
        return await response.Content.ReadFromJsonAsync<Plan>(cancellationToken)
            ?? throw new BackupFailedException("The application answered with an empty plan.");
    }

    /// <summary>Downloads one encrypted file and checks that it arrived completely and for the expected key.</summary>
    /// <param name="storedFile">The name of a stored file: then a 404 means it was deleted meanwhile, not a failure of the run.</param>
    private async Task<ManifestFile> DownloadAsync(string path, string target, string keyId, CancellationToken cancellationToken, string? storedFile = null)
    {
        var temporary = target + ".part";
        try
        {
            using (var response = await SendAsync(() => http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, cancellationToken), storedFile))
            {
                await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var file = File.Create(temporary);
                await content.CopyToAsync(file, cancellationToken);
            }

            await using var check = File.OpenRead(temporary);
            var info = await BackupEncryption.ScanAsync(check, cancellationToken);
            if (info.KeyId != keyId)
            {
                throw new BackupFormatException("The file was encrypted for another key than the application announced.");
            }
        }
        catch (Exception exception) when (exception is BackupFormatException or HttpRequestException or IOException)
        {
            File.Delete(temporary);
            throw new BackupFailedException($"'{path}' did not arrive completely: {exception.Message}", exception);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        File.Move(temporary, target, overwrite: true);
        return new ManifestFile(Path.GetFileName(target), new FileInfo(target).Length, await BackupStore.HashAsync(target, cancellationToken));
    }

    /// <summary>Checksums of the files the newest set already lists, so that they need not be computed again.</summary>
    private async Task<Dictionary<string, ManifestFile>> PreviousFilesAsync(CancellationToken cancellationToken)
    {
        var newest = store.ListSets().FirstOrDefault();
        if (newest.Name is null)
        {
            return [];
        }

        var manifest = await BackupStore.ReadManifestAsync(store.SetPath(newest.Name), cancellationToken);
        return manifest.Files.ToDictionary(file => file.Name, StringComparer.Ordinal);
    }

    private async Task ReportAsync(BackupRunResult result, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/backup/completed")
        {
            Content = JsonContent.Create(new
            {
                setName = result.SetName,
                databaseBytes = result.DatabaseBytes,
                fileCount = result.FileCount,
                fileBytes = result.FileBytes,
                clientVersion = Version,
            }),
        };

        // Required by the application for every changing request.
        request.Headers.Add("X-HB-Client", "backup");
        using var response = await SendAsync(() => http.SendAsync(request, cancellationToken));
    }

    private static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, string? storedFile = null)
    {
        HttpResponseMessage response;
        try
        {
            response = await send();
        }
        catch (HttpRequestException exception)
        {
            throw new BackupFailedException($"The application could not be reached: {exception.Message}", exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var status = response.StatusCode;
        response.Dispose();
        if (status == HttpStatusCode.NotFound && storedFile is not null)
        {
            throw new StoredFileGoneException(storedFile);
        }

        throw new BackupFailedException(status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The application refused the backup token. It may have been revoked or mistyped.",
            HttpStatusCode.Conflict => "No key for the backup is registered in the application yet (Verwaltung → Sicherung).",
            _ => $"The application answered with status {(int)status}.",
        });
    }

    private void Say(string message) => log?.Invoke(message);

    /// <summary>A stored file of the plan is not there any more; the run starts again with a fresh plan.</summary>
    private sealed class StoredFileGoneException(string name) : Exception($"Stored file {name} is gone.")
    {
        public string Name { get; } = name;
    }
}
