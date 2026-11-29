using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.BackupTool;

/// <summary>The command line of the tool. Returns the exit code: 0 fine, 1 failed, 2 called wrongly.</summary>
internal static class Cli
{
    private const string Usage =
        """
        hb-backup - fetches, checks and restores backups of Humer Buchhaltung

          pull [--once]       Fetch backups. Without --once it stays running and fetches one every day.
                              HB_URL         address of the application, e.g. https://example.org
                              HB_TOKEN       the backup token (or HB_TOKEN_FILE: a file that contains it)
                              HB_DIR         folder the backups are kept in (default /backup)
                              HB_TIME        time of day for the daily backup, local time (default 02:30)
          list                Show the backups in HB_DIR.
          verify [--set <name>]
                              Check that the backups are complete and unchanged. Needs no key.
          restore --key <private key file> --database <connection string> --files <folder> [--set <name>]
                              Bring a backup back: the database into an EMPTY database with the same
                              schema, the stored files into a new folder. Default set: the newest.
          keygen --out <folder> [--protect]
                              Create a key pair. --protect asks for a password for the private key.

          --dir <folder> overrides HB_DIR for every command.
        """;

    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            await output.WriteLineAsync(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        Dictionary<string, string> options;
        try
        {
            options = ParseOptions(args.AsSpan(1));
        }
        catch (ArgumentException exception)
        {
            await error.WriteLineAsync(exception.Message);
            return 2;
        }

        try
        {
            return args[0] switch
            {
                "pull" => await PullAsync(options, output, error, cancellationToken),
                "list" => await ListAsync(options, output, cancellationToken),
                "verify" => await VerifyAsync(options, output, cancellationToken),
                "restore" => await RestoreAsync(options, output, cancellationToken),
                "keygen" => await KeygenAsync(options, output),
                _ => throw new ArgumentException($"Unknown command '{args[0]}'. Run 'hb-backup help'."),
            };
        }
        catch (ArgumentException exception)
        {
            await error.WriteLineAsync(exception.Message);
            return 2;
        }
        catch (Exception exception) when (exception is BackupFailedException or BackupFormatException or IOException or UnauthorizedAccessException or SqlException or CryptographicException)
        {
            await error.WriteLineAsync($"Failed: {exception.Message}");
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 1;
        }
        catch (Exception exception)
        {
            // Something nobody foresaw: say everything there is, and end like any other failure.
            await error.WriteLineAsync($"Failed unexpectedly: {exception}");
            return 1;
        }
    }

    /// <summary>When the next daily backup is due: the next occurrence of the given time of day, in local time.</summary>
    public static DateTimeOffset NextOccurrence(DateTimeOffset now, TimeOnly timeOfDay, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var candidate = local.Date + timeOfDay.ToTimeSpan();
        if (candidate <= local.DateTime)
        {
            candidate = candidate.AddDays(1);
        }

        // A time that does not exist on the day the clocks change is moved on by the zone's rules.
        if (zone.IsInvalidTime(candidate))
        {
            candidate = candidate.AddHours(1);
        }

        return new DateTimeOffset(candidate, zone.GetUtcOffset(candidate));
    }

    private static async Task<int> PullAsync(Dictionary<string, string> options, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var address = Environment.GetEnvironmentVariable("HB_URL");
        if (!Uri.TryCreate(address?.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress)
            || (baseAddress.Scheme != Uri.UriSchemeHttps && !baseAddress.IsLoopback))
        {
            // Over plain HTTP the token would travel readable for everyone on the way.
            throw new ArgumentException("HB_URL must be the https address of the application.");
        }

        var token = ReadToken();
        var timeOfDay = TimeOnly.TryParseExact(Environment.GetEnvironmentVariable("HB_TIME") ?? "02:30", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : throw new ArgumentException("HB_TIME must be a time of day like 02:30.");

        var store = new BackupStore(Directory(options));
        var time = TimeProvider.System;
        void Log(string message) => output.WriteLine($"{time.GetUtcNow():yyyy-MM-dd HH:mm:ss}Z {message}");

        // No overall timeout: a large backup over a slow line may take long. A stalled connection ends by cancellation.
        using var http = new HttpClient { BaseAddress = baseAddress, Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("hb-backup", BackupClient.Version.Split('+')[0]));
        var client = new BackupClient(http, store, time, Log);

        if (options.ContainsKey("once"))
        {
            await client.RunAsync(cancellationToken);
            return 0;
        }

        var zone = TimeZoneInfo.Local;
        Log($"Started. Backups go to {store.Root}, daily at {timeOfDay:HH\\:mm} ({zone.Id}).");

        // After a start, catch up at once when there is no backup of the last day.
        var newest = store.ListSets().FirstOrDefault();
        var next = newest.Name is null || time.GetUtcNow() - newest.Time > TimeSpan.FromHours(24)
            ? time.GetUtcNow()
            : NextOccurrence(time.GetUtcNow(), timeOfDay, zone);
        while (true)
        {
            var wait = next - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                Log($"Next backup at {next.ToLocalTime():yyyy-MM-dd HH:mm}.");
                await Task.Delay(wait, time, cancellationToken);
            }

            try
            {
                await client.RunAsync(cancellationToken);
                next = NextOccurrence(time.GetUtcNow(), timeOfDay, zone);
            }
            catch (Exception exception) when (exception is BackupFailedException or BackupFormatException or IOException or HttpRequestException or UnauthorizedAccessException)
            {
                // The earlier backups are untouched. The application notices the missing report and warns.
                var message = $"Backup failed: {exception.Message} Trying again in {RetryAfterFailure.TotalMinutes:0} minutes.";
                Log(message);
                await error.WriteLineAsync(message);
                next = time.GetUtcNow() + RetryAfterFailure;
            }
        }
    }

    private static async Task<int> ListAsync(Dictionary<string, string> options, TextWriter output, CancellationToken cancellationToken)
    {
        var store = new BackupStore(Directory(options));
        var sets = store.ListSets();
        if (sets.Count == 0)
        {
            await output.WriteLineAsync($"No backups in {store.Root}.");
            return 0;
        }

        foreach (var (name, _) in sets)
        {
            var manifest = await BackupStore.ReadManifestAsync(store.SetPath(name), cancellationToken);
            await output.WriteLineAsync(
                $"{name}  database {manifest.Database.Bytes,12:N0} bytes  {manifest.Files.Count,6} files  application {manifest.AppVersion.Split('+')[0]}  key {manifest.KeyId[..16]}");
        }

        return 0;
    }

    private static async Task<int> VerifyAsync(Dictionary<string, string> options, TextWriter output, CancellationToken cancellationToken)
    {
        var store = new BackupStore(Directory(options));
        var names = options.TryGetValue("set", out var chosen) ? [SetName(store, chosen)] : store.ListSets().Select(set => set.Name).ToList();
        if (names.Count == 0)
        {
            await output.WriteLineAsync($"No backups in {store.Root}.");
            return 1;
        }

        var damaged = 0;
        foreach (var name in names)
        {
            var problems = await BackupRestore.VerifyAsync(store, name, cancellationToken);
            if (problems.Count == 0)
            {
                await output.WriteLineAsync($"OK       {name}");
                continue;
            }

            damaged++;
            await output.WriteLineAsync($"DAMAGED  {name}");
            foreach (var problem in problems)
            {
                await output.WriteLineAsync($"           {problem.File} {problem.Problem}");
            }
        }

        await output.WriteLineAsync(damaged == 0 ? $"All {names.Count} backups are complete and unchanged." : $"{damaged} of {names.Count} backups are damaged.");
        return damaged == 0 ? 0 : 1;
    }

    private static async Task<int> RestoreAsync(Dictionary<string, string> options, TextWriter output, CancellationToken cancellationToken)
    {
        var store = new BackupStore(Directory(options));
        var setName = SetName(store, options.GetValueOrDefault("set") ?? "latest");
        var keyFile = Required(options, "key");
        var database = Required(options, "database");
        var filesTarget = Path.GetFullPath(Required(options, "files"));
        if (System.IO.Directory.Exists(filesTarget) && System.IO.Directory.EnumerateFileSystemEntries(filesTarget).Any())
        {
            throw new ArgumentException($"The folder '{filesTarget}' is not empty. Files are restored into a new or empty folder.");
        }

        using var privateKey = LoadPrivateKey(keyFile);
        await using var connection = new SqlConnection(LocalDbConnection.Resolve(database));
        await connection.OpenAsync(cancellationToken);

        await output.WriteLineAsync($"Restoring {setName} into database '{connection.Database}' and folder '{filesTarget}' ...");
        var result = await BackupRestore.RestoreAsync(store, setName, privateKey, connection, filesTarget, cancellationToken);
        await output.WriteLineAsync($"Restored: {result.Rows:N0} rows in {result.Tables} tables, {result.FileHashes.Count} files.");
        return 0;
    }

    private static async Task<int> KeygenAsync(Dictionary<string, string> options, TextWriter output)
    {
        var folder = Path.GetFullPath(Required(options, "out"));
        System.IO.Directory.CreateDirectory(folder);
        var privateFile = Path.Combine(folder, "backup-private-key.pem");
        var publicFile = Path.Combine(folder, "backup-public-key.pem");
        if (File.Exists(privateFile) || File.Exists(publicFile))
        {
            throw new ArgumentException($"There already is a key in '{folder}'. An existing key is never overwritten.");
        }

        using var key = RSA.Create(4096);
        string privatePem;
        if (options.ContainsKey("protect"))
        {
            var password = ReadSecret("Password for the private key: ");
            if (password.Length < 12 || password != ReadSecret("Once more: "))
            {
                throw new ArgumentException("The passwords differ or are shorter than 12 characters. No key was created.");
            }

            privatePem = key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000));
        }
        else
        {
            privatePem = key.ExportPkcs8PrivateKeyPem();
        }

        await File.WriteAllTextAsync(privateFile, privatePem + Environment.NewLine);
        await File.WriteAllTextAsync(publicFile, key.ExportSubjectPublicKeyInfoPem() + Environment.NewLine);
        await output.WriteLineAsync($"Key ID      {BackupEncryption.KeyId(key)}");
        await output.WriteLineAsync($"Public key  {publicFile}   (register it in the application: Verwaltung -> Sicherung)");
        await output.WriteLineAsync($"Private key {privateFile}  (keep it away from the application and the NAS; without it no backup can be read)");
        return 0;
    }

    private static RSA LoadPrivateKey(string path)
    {
        var pem = File.ReadAllText(path);
        var key = RSA.Create();
        try
        {
            if (pem.Contains("ENCRYPTED PRIVATE KEY", StringComparison.Ordinal))
            {
                key.ImportFromEncryptedPem(pem, ReadSecret("Password of the private key: "));
            }
            else
            {
                key.ImportFromPem(pem);
            }

            return key;
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            key.Dispose();
            throw new BackupFormatException("The private key could not be read: wrong file or wrong password.", exception);
        }
    }

    private static string ReadToken()
    {
        var token = Environment.GetEnvironmentVariable("HB_TOKEN");
        if (string.IsNullOrWhiteSpace(token) && Environment.GetEnvironmentVariable("HB_TOKEN_FILE") is { Length: > 0 } file)
        {
            token = File.ReadAllText(file);
        }

        return string.IsNullOrWhiteSpace(token)
            ? throw new ArgumentException("HB_TOKEN (or HB_TOKEN_FILE) must contain the backup token.")
            : token.Trim();
    }

    /// <summary>Reads a secret from the keyboard without showing it.</summary>
    private static string ReadSecret(string prompt)
    {
        Console.Error.Write(prompt);
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var secret = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return secret.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                secret.Length = Math.Max(0, secret.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                secret.Append(key.KeyChar);
            }
        }
    }

    private static string Directory(Dictionary<string, string> options) =>
        options.GetValueOrDefault("dir") ?? Environment.GetEnvironmentVariable("HB_DIR") ?? "/backup";

    private static string SetName(BackupStore store, string chosen)
    {
        if (chosen == "latest")
        {
            return store.ListSets().FirstOrDefault().Name ?? throw new ArgumentException($"No backups in {store.Root}.");
        }

        return BackupStore.SetTime(chosen) is not null && System.IO.Directory.Exists(store.SetPath(chosen))
            ? chosen
            : throw new ArgumentException($"There is no backup '{chosen}' in {store.Root}.");
    }

    private static string Required(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && value.Length > 0 ? value : throw new ArgumentException($"--{name} is missing. Run 'hb-backup help'.");

    private static Dictionary<string, string> ParseOptions(ReadOnlySpan<string> args)
    {
        string[] switches = ["once", "protect"];
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument '{args[index]}'. Run 'hb-backup help'.");
            }

            var name = args[index][2..];
            if (switches.Contains(name))
            {
                options[name] = "true";
            }
            else if (index + 1 < args.Length)
            {
                options[name] = args[++index];
            }
            else
            {
                throw new ArgumentException($"--{name} needs a value.");
            }
        }

        return options;
    }
}
