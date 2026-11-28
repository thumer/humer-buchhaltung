using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.Infrastructure.Datenbank;

/// <summary>
/// Hilfe für die lokale Entwicklung: LocalDB ist eine x64-Komponente. Ein ARM64-Prozess kann
/// <c>(localdb)\Instanz</c> nicht direkt öffnen, wohl aber die Named Pipe der laufenden Instanz.
/// Diese Klasse ersetzt die Serverangabe bei Bedarf durch den Pipe-Namen.
/// In Azure und in GitHub Actions wird nie LocalDB verwendet; dort bleibt die Zeichenfolge unverändert.
/// </summary>
public static partial class LocalDbVerbindung
{
    private const string Praefix = @"(localdb)\";

    public static string Aufloesen(string verbindungszeichenfolge)
    {
        var teile = new SqlConnectionStringBuilder(verbindungszeichenfolge);
        if (!teile.DataSource.StartsWith(Praefix, StringComparison.OrdinalIgnoreCase)
            || !OperatingSystem.IsWindows()
            || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return verbindungszeichenfolge;
        }

        var instanz = teile.DataSource[Praefix.Length..];
        if (!GueltigerInstanzname().IsMatch(instanz))
        {
            throw new ArgumentException($"Ungültiger LocalDB-Instanzname: '{instanz}'.", nameof(verbindungszeichenfolge));
        }

        SqlLocalDb("start", instanz);
        var auskunft = SqlLocalDb("info", instanz);
        var treffer = PipeName().Match(auskunft);
        if (!treffer.Success)
        {
            throw new InvalidOperationException(
                $"Die LocalDB-Instanz '{instanz}' meldet keinen Pipe-Namen. Ausgabe von sqllocaldb:{Environment.NewLine}{auskunft}");
        }

        teile.DataSource = treffer.Value;
        return teile.ConnectionString;
    }

    private static string SqlLocalDb(string befehl, string instanz)
    {
        var start = new ProcessStartInfo("sqllocaldb")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(befehl);
        start.ArgumentList.Add(instanz);

        using var prozess = Process.Start(start)
            ?? throw new InvalidOperationException("sqllocaldb konnte nicht gestartet werden.");
        var ausgabe = prozess.StandardOutput.ReadToEnd();
        prozess.WaitForExit();
        return ausgabe;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+$")]
    private static partial Regex GueltigerInstanzname();

    [GeneratedRegex(@"np:\\\\\.\\pipe\\[^\s]+")]
    private static partial Regex PipeName();
}
