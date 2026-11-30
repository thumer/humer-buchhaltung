using System.Text.Json;

namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class CliTests
{
    private static readonly FixedTime Time = new(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));

    [TestMethod]
    public void Read_WritesTheTransferFileAndNothingElse()
    {
        using var source = Workbooks();
        using var target = new TempFolder();
        var before = Directory.GetFiles(source.Path).Order().ToArray();
        var file = target.File("uebernahme-2026.privat.json");

        var (exit, output, _) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);

        Assert.AreEqual(Cli.Ok, exit);
        CollectionAssert.AreEqual(new[] { file }, Directory.GetFiles(target.Path));
        CollectionAssert.AreEqual(before, Directory.GetFiles(source.Path).Order().ToArray());
        StringAssert.Contains(output, "Written");
        using var json = JsonDocument.Parse(File.ReadAllBytes(file));
        Assert.AreEqual(UebernahmeDatei.FormatName, json.RootElement.GetProperty("format").GetString());
        Assert.AreEqual(2026, json.RootElement.GetProperty("jahr").GetInt32());
        var quartal = json.RootElement.GetProperty("quartale")[0];
        var buchung = quartal.GetProperty("buchungen")[0];
        Assert.AreEqual("Einnahme", buchung.GetProperty("art").GetString());
        Assert.AreEqual("2026-01-28", buchung.GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(120.40m, buchung.GetProperty("positionen")[0].GetProperty("netto").GetDecimal());
        Assert.AreEqual("RC", buchung.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString());
        Assert.AreEqual("Quartalssumme", quartal.GetProperty("kontrollsummen")[0].GetProperty("art").GetString());

        // What it wrote reads back as the same file.
        var roundTrip = JsonSerializer.Deserialize<UebernahmeDatei>(File.ReadAllBytes(file), UebernahmeDatei.Json);
        Assert.AreEqual(2, roundTrip!.Quartale.Count);
        Assert.AreEqual(Muster.EinnahmenNetto, roundTrip.Quartale[0].Berechnet.EinnahmenNetto);
    }

    [TestMethod]
    public void Read_WithoutTargetWritesNothing()
    {
        using var source = Workbooks();
        var before = Directory.GetFiles(source.Path).Order().ToArray();

        var (exit, output, _) = Run("read", "--year", "2026", "--folder", source.Path);

        Assert.AreEqual(Cli.Ok, exit);
        StringAssert.Contains(output, "Nothing written");
        CollectionAssert.AreEqual(before, Directory.GetFiles(source.Path).Order().ToArray());
    }

    [TestMethod]
    public void Read_RefusesATargetInsideARepository()
    {
        using var source = Workbooks();
        using var repository = new TempFolder();
        File.WriteAllText(repository.File("HumerBuchhaltung.slnx"), "<Solution />");
        Directory.CreateDirectory(repository.File("docs"));
        var file = Path.Combine(repository.Path, "docs", "uebernahme.privat.json");

        var (exit, _, error) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);

        Assert.AreEqual(Cli.Wrong, exit);
        StringAssert.Contains(error, "Refused");
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    public void Read_RefusesATargetInThisRepository()
    {
        using var source = Workbooks();
        var file = Path.Combine(AppContext.BaseDirectory, "uebernahme.privat.json");

        var (exit, _, error) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);

        Assert.AreEqual(Cli.Wrong, exit);
        StringAssert.Contains(error, "Refused");
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    public void TargetGuard_FindsAGitWorktree()
    {
        using var worktree = new TempFolder();
        File.WriteAllText(worktree.File(".git"), "gitdir: elsewhere");

        Assert.AreEqual(worktree.Path, TargetGuard.RepositoryContaining(worktree.File("a.json")));
        Assert.IsNull(TargetGuard.RepositoryContaining(Path.Combine(Path.GetTempPath(), "hb-uebernahme-tests", "a.json")));
    }

    [TestMethod]
    public void Read_ReplacesAnExistingFileOnlyWhenAsked()
    {
        using var source = Workbooks();
        using var target = new TempFolder();
        var file = target.File("uebernahme.privat.json");
        File.WriteAllText(file, "old");

        var (refused, _, error) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);
        Assert.AreEqual(Cli.Wrong, refused);
        StringAssert.Contains(error, "--overwrite");
        Assert.AreEqual("old", File.ReadAllText(file));

        var (replaced, _, _) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file, "--overwrite");
        Assert.AreEqual(Cli.Ok, replaced);
        Assert.AreNotEqual("old", File.ReadAllText(file));
    }

    [TestMethod]
    public void Report_ShowsNoNamesOrTextsUnlessAskedForDetails()
    {
        using var source = Workbooks(extra: workbook => workbook.Text("B27", Muster.Baumarkt).Text("C27", "Geheimer Text").Number("D27", 9.99));

        var (_, plain, _) = Run("read", "--year", "2026", "--folder", source.Path);
        var (_, detailed, _) = Run("read", "--year", "2026", "--folder", source.Path, "--details");

        foreach (var content in new[] { Muster.Abnehmer, Muster.Baumarkt, Muster.Wiese, "Geheimer Text", "Stromerzeugung" })
        {
            Assert.DoesNotContain(content, plain, $"'{content}' must not appear without --details.");
        }

        StringAssert.Contains(plain, "Tabelle1!27");
        StringAssert.Contains(plain, "680,60");
        StringAssert.Contains(detailed, Muster.Abnehmer);
        StringAssert.Contains(detailed, "Geheimer Text");
    }

    [TestMethod]
    public void Read_WithFindingsEndsWithThree()
    {
        using var source = Workbooks(extra: workbook => workbook.Number("D18", 1.00));
        using var target = new TempFolder();
        var file = target.File("uebernahme.privat.json");

        var (exit, output, _) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);

        Assert.AreEqual(Cli.Findings, exit);
        StringAssert.Contains(output, "DIFFERS by");
        Assert.IsTrue(File.Exists(file), "A difference is a finding to show, not a reason to keep the file back.");
    }

    [TestMethod]
    public void Read_ThatCannotDecideTheQuarterWritesNothing()
    {
        using var source = new TempFolder();
        Muster.Quartal(2).Save(source.Path, Muster.FileName(1));
        using var target = new TempFolder();
        var file = target.File("uebernahme.privat.json");

        var (exit, _, error) = Run("read", "--year", "2026", "--folder", source.Path, "--target", file);

        Assert.AreEqual(Cli.Failed, exit);
        StringAssert.Contains(error, "Nothing was written");
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    [DataRow(new[] { "lesen" })]
    [DataRow(new[] { "read", "--folder", "x" })]
    [DataRow(new[] { "read", "--year", "zwanzig", "--folder", "x" })]
    [DataRow(new[] { "read", "--year", "2026", "--folder" })]
    public void WrongCall_EndsWithTwo(string[] args)
    {
        Assert.AreEqual(Cli.Wrong, Run(args).Exit);
    }

    [TestMethod]
    public void NoArguments_ShowsUsageAndEndsWithTwo()
    {
        var (exit, output, _) = Run();

        Assert.AreEqual(Cli.Wrong, exit);
        StringAssert.Contains(output, "read --year");
    }

    private static TempFolder Workbooks(Action<TestWorkbook>? extra = null)
    {
        var folder = new TempFolder();
        var first = Muster.Quartal(1);
        extra?.Invoke(first);
        first.Save(folder.Path, Muster.FileName(1));
        Muster.Quartal(2).Save(folder.Path, Muster.FileName(2));
        return folder;
    }

    private static (int Exit, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = Cli.Run(args, output, error, Time);
        return (exit, output.ToString(), error.ToString());
    }
}
