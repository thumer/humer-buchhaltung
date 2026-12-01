using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace HumerBuchhaltung.Uebernahme.Tests;

/// <summary>
/// Builds a quarterly workbook (.xlsx) with invented content. Formulas get their stored values
/// the way Excel keeps them on saving.
/// </summary>
internal sealed class TestWorkbook
{
    private readonly XLWorkbook _workbook = new();
    private readonly List<(string Sheet, string Address, double Value)> _afterCalculation = [];
    private IXLWorksheet _sheet;

    public TestWorkbook(string sheetName = "Tabelle1")
    {
        _sheet = _workbook.AddWorksheet(sheetName);
    }

    public TestWorkbook Sheet(string name)
    {
        _sheet = _workbook.AddWorksheet(name);
        return this;
    }

    public TestWorkbook Text(string address, string text)
    {
        _sheet.Cell(address).Value = text;
        return this;
    }

    /// <summary>A plain number; a formula in the cell is replaced, as when a total is typed over.</summary>
    public TestWorkbook Number(string address, double value)
    {
        _sheet.Cell(address).Value = value;
        return this;
    }

    public TestWorkbook Date(string address, int year, int month, int day)
    {
        _sheet.Cell(address).Value = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        return this;
    }

    /// <summary>A date as a serial number with the built-in format "mmm-yy", which ClosedXML does not take for a date by itself.</summary>
    public TestWorkbook MonthYearDate(string address, int year, int month, int day)
    {
        var cell = _sheet.Cell(address);
        cell.Value = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified).ToOADate();
        cell.Style.NumberFormat.NumberFormatId = 17;
        return this;
    }

    public TestWorkbook Formula(string address, string formula)
    {
        _sheet.Cell(address).FormulaA1 = formula;
        return this;
    }

    /// <summary>Changes a value in the saved file after the formulas were calculated, so that a stored result is stale, as after an edit with manual calculation.</summary>
    public TestWorkbook ChangeAfterCalculation(string address, double value)
    {
        _afterCalculation.Add((_sheet.Name, address, value));
        return this;
    }

    public TestWorkbook Merge(string range)
    {
        _sheet.Range(range).Merge();
        return this;
    }

    public TestWorkbook Hide(int row)
    {
        _sheet.Row(row).Hide();
        return this;
    }

    /// <summary>An income row: date, partner, text, net.</summary>
    public TestWorkbook Income(int row, DateOnly date, string partner, string text, double net) =>
        Date($"A{row}", date.Year, date.Month, date.Day).Text($"B{row}", partner).Text($"C{row}", text).Number($"D{row}", net);

    /// <summary>An expense row: date, partner, text, net, rate, Umsatzsteuer.</summary>
    public TestWorkbook Expense(int row, DateOnly date, string partner, string text, double net, double rate, double vat) =>
        Date($"A{row}", date.Year, date.Month, date.Day).Text($"B{row}", partner).Text($"C{row}", text)
            .Number($"D{row}", net).Number($"E{row}", rate).Number($"F{row}", vat);

    public string Save(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        _workbook.SaveAs(path, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        if (_afterCalculation.Count > 0)
        {
            PatchValues(path);
        }

        return path;
    }

    /// <summary>Writes new values straight into the sheet XML, leaving the stored formula results as they are.</summary>
    private void PatchValues(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        foreach (var group in _afterCalculation.GroupBy(change => change.Sheet))
        {
            var entryName = $"xl/worksheets/sheet{_workbook.Worksheet(group.Key).Position.ToString(CultureInfo.InvariantCulture)}.xml";
            var entry = zip.GetEntry(entryName) ?? throw new InvalidOperationException($"No {entryName} in the test workbook.");
            string xml;
            using (var reader = new StreamReader(entry.Open()))
            {
                xml = reader.ReadToEnd();
            }

            foreach (var (_, address, value) in group)
            {
                // The sheet XML may carry a namespace prefix ("x:c").
                var pattern = new Regex($"(<(?:\\w+:)?c r=\"{address}\"[^>]*>(?:<(?:\\w+:)?f>[^<]*</(?:\\w+:)?f>)?<(?:\\w+:)?v>)[^<]*(</(?:\\w+:)?v>)");
                if (!pattern.IsMatch(xml))
                {
                    throw new InvalidOperationException($"Cell {address} has no stored value to change.");
                }

                xml = pattern.Replace(xml, match => match.Groups[1].Value + value.ToString("R", CultureInfo.InvariantCulture) + match.Groups[2].Value);
            }

            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(entryName).Open());
            writer.Write(xml);
        }
    }
}

/// <summary>A folder of its own per test, removed afterwards.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hb-uebernahme-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A virus scanner may still hold a file; the folder lies in the temp area anyway.
        }
    }
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
