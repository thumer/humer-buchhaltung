using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// The command line of the tool. Returns the exit code: 0 read (and written) without findings,
/// 1 failed and nothing written, 2 called wrongly or refused, 3 read (and written) with findings:
/// rows not mapped or totals of a workbook that differ from the tool's.
/// </summary>
internal static class Cli
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Wrong = 2;
    public const int Findings = 3;

    private const string Usage =
        """
        hb-uebernahme - reads the quarterly UVA workbooks of a year into one transfer file

          read --year <year> --folder <folder> [--target <file>] [--overwrite] [--details]
                      Reads every .xlsx workbook in <folder> whose name names a quarter of <year>,
                      e.g. "... 2.Quartal 26.xlsx", and reports what it found. An old .xls is
                      skipped with a note: save it in Excel as .xlsx first.
                      --target    writes the transfer file there; without it nothing is written.
                                  It must lie outside any repository; an existing file is replaced
                                  only with --overwrite.
                      --details   also prints every transaction and the contents of every row that
                                  was not mapped. Without it the report holds counts, sums and row
                                  references only.

        Exit codes: 0 fine, 1 failed (nothing written), 2 called wrongly or refused,
                    3 done, but rows were not mapped, totals of a workbook differ, or a quarter
                    is there only as an old .xls.
        See docs/UEBERNAHME.md.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(time);
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? Wrong : Ok;
        }

        try
        {
            var options = ParseOptions(args.AsSpan(1));
            return args[0] switch
            {
                "read" => Read(options, output, time),
                _ => throw new ArgumentException($"Unknown command '{args[0]}'. Run 'hb-uebernahme help'."),
            };
        }
        catch (ArgumentException exception)
        {
            error.WriteLine(exception.Message);
            return Wrong;
        }
        catch (Exception exception) when (exception is TakeoverException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Failed: {exception.Message}");
            error.WriteLine("Nothing was written.");
            return Failed;
        }
    }

    private static int Read(Dictionary<string, string> options, TextWriter output, TimeProvider time)
    {
        var yearText = Required(options, "year");
        if (!int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            throw new ArgumentException($"--year must be a year like 2026, not '{yearText}'.");
        }

        var folder = Path.GetFullPath(Required(options, "folder"));
        string? target = null;
        if (options.TryGetValue("target", out var targetOption))
        {
            target = CheckTarget(targetOption, options.ContainsKey("overwrite"));
        }

        var result = YearReader.Read(folder, year, time.GetUtcNow());
        output.WriteLine($"Reading {year} from {folder}");
        ConsoleReport.Write(result, output, options.ContainsKey("details"));
        if (result.Datei.Quartale.Count == 0)
        {
            throw new TakeoverException($"No workbook in '{folder}' names a quarter of {year}.");
        }

        if (target is not null)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(result.Datei, UebernahmeDatei.Json);
            using (var file = new FileStream(target, options.ContainsKey("overwrite") ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(json);
                file.Write(Encoding.UTF8.GetBytes("\n"));
            }

            output.WriteLine($"Written   {target}");
            if (!Path.GetFileName(target).Contains(".privat.", StringComparison.OrdinalIgnoreCase))
            {
                output.WriteLine("Note      the name has no '.privat.'; such names are what the PR build refuses, should the file ever get near a repository.");
            }
        }
        else
        {
            output.WriteLine("Nothing written (no --target).");
        }

        return ConsoleReport.HasFindings(result) ? Findings : Ok;
    }

    private static string CheckTarget(string target, bool overwrite)
    {
        var full = Path.GetFullPath(target);
        if (TargetGuard.RepositoryContaining(full) is { } repository)
        {
            throw new ArgumentException($"Refused: '{full}' lies inside the repository '{repository}'. The transfer file holds real data and is kept outside, e.g. in D:\\Src\\eingabe_ausgaben_software\\privat\\.");
        }

        if (!Directory.Exists(Path.GetDirectoryName(full)))
        {
            throw new ArgumentException($"The folder of '{full}' does not exist. The tool creates no folders.");
        }

        if (File.Exists(full) && !overwrite)
        {
            throw new ArgumentException($"'{full}' exists already. Add --overwrite to replace it.");
        }

        return full;
    }

    private static string Required(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && value.Length > 0 ? value : throw new ArgumentException($"--{name} is missing. Run 'hb-uebernahme help'.");

    private static Dictionary<string, string> ParseOptions(ReadOnlySpan<string> args)
    {
        string[] switches = ["details", "overwrite"];
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument '{args[index]}'. Run 'hb-uebernahme help'.");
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
