namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class QuarterTests
{
    [TestMethod]
    public void WrongHeading_FileNameAndDatesDecideAndTheMismatchIsReported()
    {
        // The third quarter's workbook still carries the heading of the second.
        var quartal = Muster.ReadOne(Muster.Quartal(3, headingQuartal: 2), quartal: 3);

        Assert.AreEqual(3, quartal.Quartal);
        Assert.AreEqual("2026-Q3", quartal.Zeitraum);
        Assert.AreEqual(new DateOnly(2026, 7, 1), quartal.Von);
        Assert.AreEqual(new DateOnly(2026, 9, 30), quartal.Bis);
        Assert.AreEqual(2, quartal.Ueberschrift!.Quartal);
        Assert.IsFalse(quartal.Ueberschrift.PasstZurDatei);
        var hinweis = quartal.Hinweise.Single();
        Assert.AreEqual(HinweisCode.UeberschriftFalsch, hinweis.Code);
        CollectionAssert.AreEqual(new[] { "Tabelle1!1" }, hinweis.Bezug!.ToArray());
        Assert.IsTrue(quartal.Buchungen.All(buchung => buchung.Key.StartsWith("2026-Q3/", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void MatchingHeading_HasNoQuarterNote()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(2), quartal: 2);

        Assert.IsTrue(quartal.Ueberschrift!.PasstZurDatei);
        Assert.IsEmpty(quartal.Hinweise);
    }

    [TestMethod]
    public void NameAndDatesDisagree_NothingIsGuessed()
    {
        using var folder = new TempFolder();
        Muster.Quartal(2).Save(folder.Path, Muster.FileName(3));

        var exception = Assert.ThrowsExactly<TakeoverException>(() => Muster.Read(folder));

        StringAssert.Contains(exception.Message, "quarter 3");
        StringAssert.Contains(exception.Message, "quarter 2");
    }

    [TestMethod]
    public void RowDatedOutsideTheQuarter_IsTakenOverAndFlagged()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(2).Expense(27, new DateOnly(2026, 2, 17), Muster.Baumarkt, "Abo", 18.00, 20, 3.60), quartal: 2);

        Assert.IsTrue(quartal.At(27).Has(HinweisCode.DatumAusserhalbQuartal));
        Assert.IsFalse(quartal.At(23).Has(HinweisCode.DatumAusserhalbQuartal));
    }

    [TestMethod]
    public void Folder_ReadsTheQuartersOfTheYearOnlyAndSaysWhatItSkips()
    {
        using var folder = new TempFolder();
        Muster.Quartal(2).Save(folder.Path, Muster.FileName(2));
        Muster.Quartal(1).Save(folder.Path, Muster.FileName(1));
        Muster.Quartal(4, jahr: 2025).Save(folder.Path, Muster.FileName(4, jahr: 2025));
        Muster.Quartal(1).Save(folder.Path, "Jahreserklaerung.xlsx");
        File.WriteAllText(folder.File("notiz.txt"), "keine Mappe");

        var result = YearReader.Read(folder.Path, 2026, DateTimeOffset.UnixEpoch);

        CollectionAssert.AreEqual(new[] { 1, 2 }, result.Datei.Quartale.Select(quartal => quartal.Quartal).ToArray());
        Assert.HasCount(2, result.Skipped);
        Assert.AreEqual(Muster.FileName(1), result.Datei.Quartale[0].Quelle.Datei);
        Assert.AreEqual(64, result.Datei.Quartale[0].Quelle.Sha256.Length);
        Assert.AreEqual("Zahlungsdatum", result.Datei.Datumsrolle);
        Assert.AreEqual(UebernahmeDatei.FormatName, result.Datei.Format);
    }

    [TestMethod]
    public void TwoWorkbooksForOneQuarter_AreRefused()
    {
        using var folder = new TempFolder();
        Muster.Quartal(1).Save(folder.Path, Muster.FileName(1));
        Muster.Quartal(1).Save(folder.Path, "USTVoranmeldung 1.Quartal 26 Kopie.xlsx");

        Assert.ThrowsExactly<TakeoverException>(() => Muster.Read(folder));
    }

    [TestMethod]
    public void OldXlsWorkbook_IsSkippedWithTheRequestToSaveItAsXlsx()
    {
        using var folder = new TempFolder();
        Muster.Quartal(1).Save(folder.Path, Muster.FileName(1));
        Muster.Quartal(2).Save(folder.Path, Muster.FileName(2));

        // The old copies stay next to the new ones; their content does not matter, they are not opened.
        File.WriteAllBytes(folder.File("USTVoranmeldung 1.Quartal 26.xls"), [0xD0, 0xCF, 0x11, 0xE0]);
        File.WriteAllBytes(folder.File("USTVoranmeldung 3.Quartal 26.xls"), [0xD0, 0xCF, 0x11, 0xE0]);

        var result = YearReader.Read(folder.Path, 2026, DateTimeOffset.UnixEpoch);

        CollectionAssert.AreEqual(new[] { 1, 2 }, result.Datei.Quartale.Select(quartal => quartal.Quartal).ToArray());
        Assert.HasCount(2, result.Skipped);
        Assert.IsTrue(result.Skipped.All(file => file.Grund.Contains("bitte in Excel als .xlsx speichern", StringComparison.Ordinal)));

        // The .xls of Q1 is the old copy next to its .xlsx; the one of Q3 is all there is: that quarter is missing.
        Assert.IsNull(result.Skipped.Single(file => file.Datei.Contains("1.Quartal", StringComparison.Ordinal)).QuartalFehlt);
        Assert.AreEqual(3, result.Skipped.Single(file => file.Datei.Contains("3.Quartal", StringComparison.Ordinal)).QuartalFehlt);
    }

    [TestMethod]
    public void QuarterOnlyAsXls_EndsWithFindingsAndSaysSo()
    {
        using var folder = new TempFolder();
        Muster.Quartal(1).Save(folder.Path, Muster.FileName(1));
        File.WriteAllBytes(folder.File("USTVoranmeldung 2.Quartal 26.xls"), [0xD0, 0xCF, 0x11, 0xE0]);
        using var output = new StringWriter();

        var exit = Cli.Run(["read", "--year", "2026", "--folder", folder.Path], output, TextWriter.Null, new FixedTime(DateTimeOffset.UnixEpoch));

        Assert.AreEqual(Cli.Findings, exit);
        StringAssert.Contains(output.ToString(), "MISSING   Q2 2026");
    }

    [TestMethod]
    public void YearWithoutRuleSet_IsRefused()
    {
        using var folder = new TempFolder();

        Assert.ThrowsExactly<ArgumentException>(() => YearReader.Read(folder.Path, 2019, DateTimeOffset.UnixEpoch));
    }
}
