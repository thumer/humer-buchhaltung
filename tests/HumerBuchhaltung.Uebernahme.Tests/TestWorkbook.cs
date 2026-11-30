using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace HumerBuchhaltung.Uebernahme.Tests;

/// <summary>
/// Builds a quarterly workbook in the old binary .xls format, as the family's workbooks are, with
/// invented content. Formulas get their cached values the way Excel stores them on saving.
/// </summary>
internal sealed class TestWorkbook
{
    private readonly HSSFWorkbook _workbook = new();
    private readonly ICellStyle _dateStyle;
    private readonly List<(string Address, double Value)> _afterEvaluation = [];
    private ISheet _sheet;

    public TestWorkbook(string sheetName = "Tabelle1")
    {
        _sheet = _workbook.CreateSheet(sheetName);
        _dateStyle = _workbook.CreateCellStyle();
        _dateStyle.DataFormat = _workbook.CreateDataFormat().GetFormat("dd.mm.yyyy");
    }

    public TestWorkbook Sheet(string name)
    {
        _sheet = _workbook.CreateSheet(name);
        return this;
    }

    public TestWorkbook Text(string address, string text)
    {
        Cell(address).SetCellValue(text);
        return this;
    }

    /// <summary>A plain number; a formula in the cell is replaced, as when a total is typed over.</summary>
    public TestWorkbook Number(string address, double value)
    {
        var cell = Cell(address);
        if (cell.CellType == CellType.Formula)
        {
            cell.SetCellType(CellType.Numeric);
        }

        cell.SetCellValue(value);
        return this;
    }

    public TestWorkbook Date(string address, int year, int month, int day)
    {
        var cell = Cell(address);
        cell.SetCellValue(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified));
        cell.CellStyle = _dateStyle;
        return this;
    }

    public TestWorkbook Formula(string address, string formula)
    {
        Cell(address).SetCellFormula(formula);
        return this;
    }

    /// <summary>Changes a value after the formulas were calculated, so that a cached result is stale, as after an edit with manual calculation.</summary>
    public TestWorkbook ChangeAfterCalculation(string address, double value)
    {
        _afterEvaluation.Add((address, value));
        return this;
    }

    public TestWorkbook Merge(string range)
    {
        _sheet.AddMergedRegion(CellRangeAddress.ValueOf(range));
        return this;
    }

    public TestWorkbook Hide(int row)
    {
        (_sheet.GetRow(row - 1) ?? _sheet.CreateRow(row - 1)).ZeroHeight = true;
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
        HSSFFormulaEvaluator.EvaluateAllFormulaCells(_workbook);
        foreach (var (address, value) in _afterEvaluation)
        {
            Cell(address).SetCellValue(value);
        }

        var path = Path.Combine(folder, fileName);
        using var stream = File.Create(path);
        _workbook.Write(stream);
        return path;
    }

    private ICell Cell(string address)
    {
        var reference = new CellReference(address);
        var row = _sheet.GetRow(reference.Row) ?? _sheet.CreateRow(reference.Row);
        return row.GetCell(reference.Col) ?? row.CreateCell(reference.Col);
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
