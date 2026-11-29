using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Local development helper: LocalDB is an x64 component. An ARM64 process cannot open
/// <c>(localdb)\Instance</c> directly, but it can use the named pipe of the running instance.
/// This class replaces the data source with the pipe name when needed.
/// Azure and GitHub Actions never use LocalDB; there the connection string is returned unchanged.
/// </summary>
public static partial class LocalDbConnection
{
    private const string Prefix = @"(localdb)\";

    public static string Resolve(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!builder.DataSource.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !OperatingSystem.IsWindows()
            || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return connectionString;
        }

        var instance = builder.DataSource[Prefix.Length..];
        if (!ValidInstanceName().IsMatch(instance))
        {
            throw new ArgumentException($"Invalid LocalDB instance name: '{instance}'.", nameof(connectionString));
        }

        RunSqlLocalDb("start", instance);
        var info = RunSqlLocalDb("info", instance);
        var match = PipeName().Match(info);

        // An instance that is just starting (several processes may ask at once) reports its pipe a moment later.
        for (var attempt = 0; !match.Success && attempt < 20; attempt++)
        {
            Thread.Sleep(500);
            info = RunSqlLocalDb("info", instance);
            match = PipeName().Match(info);
        }

        if (!match.Success)
        {
            throw new InvalidOperationException(
                $"LocalDB instance '{instance}' reports no pipe name. Output of sqllocaldb:{Environment.NewLine}{info}");
        }

        builder.DataSource = match.Value;
        return builder.ConnectionString;
    }

    private static string RunSqlLocalDb(string command, string instance)
    {
        var startInfo = new ProcessStartInfo("sqllocaldb")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(command);
        startInfo.ArgumentList.Add(instance);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("sqllocaldb could not be started.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+$")]
    private static partial Regex ValidInstanceName();

    [GeneratedRegex(@"np:\\\\\.\\pipe\\[^\s]+")]
    private static partial Regex PipeName();
}
