using System.Globalization;
using System.Security.Cryptography;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace HumerBuchhaltung.Uebernahme;

internal enum CellKind
{
    Text,
    Number,
    Date,
    Boolean,
    Error,
}

/// <summary>How a formula's cached value compares with a fresh calculation of the same formula.</summary>
internal enum FormulaCheck
{
    Same,
    Differs,

    /// <summary>The formula uses something the evaluator does not know; the cached value is used unchecked.</summary>
    NotEvaluable,
}

/// <summary>
/// One filled cell as the workbook stores it. For a formula cell the value is the one Excel
/// cached when the workbook was last saved: what the family saw and reported. <see cref="Check"/>
/// says whether a fresh calculation agrees.
/// </summary>
internal sealed record SheetCell(int Column, CellKind Kind, string? Text, double? Number, DateOnly? Date, string? Formula, FormulaCheck? Check)
{
    public string Address(int row) => CellReference.ConvertNumToColString(Column) + row.ToString(CultureInfo.InvariantCulture);

    /// <summary>The value as text, for the list of unmapped rows and the details on the console.</summary>
    public string Display() => Kind switch
    {
        CellKind.Number => Number!.Value.ToString("0.##########", CultureInfo.InvariantCulture),
        CellKind.Date => Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Text ?? string.Empty,
    };
}

/// <param name="Number">Row number as Excel shows it, from 1.</param>
/// <param name="Cells">Only the filled cells, left to right.</param>
internal sealed record SheetRow(int Number, bool Hidden, IReadOnlyList<SheetCell> Cells)
{
    public SheetCell? At(int column) => Cells.FirstOrDefault(cell => cell.Column == column);
}

/// <summary>A merged area; rows from 1, columns from 0.</summary>
internal sealed record MergedArea(int FirstRow, int LastRow, int FirstColumn, int LastColumn)
{
    public bool CoversRow(int row) => row >= FirstRow && row <= LastRow;
}

/// <param name="LastRow">The last row number that exists in the sheet, filled or not.</param>
internal sealed record Sheet(string Name, int LastRow, IReadOnlyList<SheetRow> Rows, IReadOnlyList<MergedArea> Merged);

internal sealed record WorkbookContent(string FileName, string Sha256, IReadOnlyList<Sheet> Sheets);

/// <summary>Reads a workbook (.xls or .xlsx) into plain rows and cells. The file is opened for reading only and never changed.</summary>
internal static class WorkbookReader
{
    /// <summary>Differences below this are floating-point noise, not a stale cached value.</summary>
    private const double Tolerance = 0.000001;

    public static WorkbookContent Read(string path)
    {
        byte[] bytes;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var buffer = new MemoryStream())
        {
            file.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var stream = new MemoryStream(bytes, writable: false);
        IWorkbook workbook;
        try
        {
            workbook = WorkbookFactory.Create(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException($"'{Path.GetFileName(path)}' is not a readable workbook: {exception.Message}", exception);
        }

        using (workbook)
        {
            var evaluator = workbook.GetCreationHelper().CreateFormulaEvaluator();
            var sheets = new List<Sheet>();
            for (var index = 0; index < workbook.NumberOfSheets; index++)
            {
                sheets.Add(ReadSheet(workbook.GetSheetAt(index), evaluator));
            }

            return new WorkbookContent(Path.GetFileName(path), sha256, sheets);
        }
    }

    private static Sheet ReadSheet(ISheet sheet, IFormulaEvaluator evaluator)
    {
        var rows = new List<SheetRow>();
        var lastRow = 0;
        for (var index = sheet.FirstRowNum; index <= sheet.LastRowNum; index++)
        {
            if (sheet.GetRow(index) is not { } row)
            {
                continue;
            }

            lastRow = index + 1;
            var cells = new List<SheetCell>();
            foreach (var cell in row.Cells)
            {
                if (ReadCell(cell, evaluator) is { } read)
                {
                    cells.Add(read);
                }
            }

            if (cells.Count > 0)
            {
                rows.Add(new SheetRow(index + 1, row.ZeroHeight, [.. cells.OrderBy(cell => cell.Column)]));
            }
        }

        var merged = new List<MergedArea>();
        for (var index = 0; index < sheet.NumMergedRegions; index++)
        {
            var region = sheet.GetMergedRegion(index);
            merged.Add(new MergedArea(region.FirstRow + 1, region.LastRow + 1, region.FirstColumn, region.LastColumn));
        }

        return new Sheet(sheet.SheetName, lastRow, rows, merged);
    }

    private static SheetCell? ReadCell(ICell cell, IFormulaEvaluator evaluator)
    {
        var column = cell.ColumnIndex;
        switch (cell.CellType)
        {
            case CellType.String:
                return Text(column, cell.StringCellValue, formula: null, check: null);
            case CellType.Numeric:
                return Numeric(cell, column, cell.NumericCellValue, formula: null, check: null);
            case CellType.Boolean:
                return new SheetCell(column, CellKind.Boolean, cell.BooleanCellValue ? "WAHR" : "FALSCH", null, null, null, null);
            case CellType.Error:
                return new SheetCell(column, CellKind.Error, "#FEHLER", null, null, null, null);
            case CellType.Formula:
                return Formula(cell, column, evaluator);
            default:
                return null;
        }
    }

    private static SheetCell? Formula(ICell cell, int column, IFormulaEvaluator evaluator)
    {
        var formula = cell.CellFormula;
        CellValue? fresh;
        try
        {
            fresh = evaluator.Evaluate(cell);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            fresh = null;
        }

        switch (cell.CachedFormulaResultType)
        {
            case CellType.Numeric:
                var cached = cell.NumericCellValue;
                var check = fresh is { CellType: CellType.Numeric } value
                    ? Math.Abs(value.NumberValue - cached) < Tolerance ? FormulaCheck.Same : FormulaCheck.Differs
                    : fresh is null ? FormulaCheck.NotEvaluable : FormulaCheck.Differs;
                return Numeric(cell, column, cached, formula, check);
            case CellType.String:
                var text = cell.StringCellValue;
                var textCheck = fresh is null ? FormulaCheck.NotEvaluable
                    : fresh.CellType == CellType.String && fresh.StringValue == text ? FormulaCheck.Same : FormulaCheck.Differs;
                return Text(column, text, formula, textCheck);
            case CellType.Boolean:
                return new SheetCell(column, CellKind.Boolean, cell.BooleanCellValue ? "WAHR" : "FALSCH", null, null, formula, FormulaCheck.Same);
            default:
                return new SheetCell(column, CellKind.Error, "#FEHLER", null, null, formula, FormulaCheck.Same);
        }
    }

    private static SheetCell? Text(int column, string? text, string? formula, FormulaCheck? check)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : new SheetCell(column, CellKind.Text, trimmed, null, null, formula, check);
    }

    private static SheetCell Numeric(ICell cell, int column, double value, string? formula, FormulaCheck? check)
    {
        // DateCellValue honours the workbook's date system (1900 or 1904).
        if (DateUtil.IsCellDateFormatted(cell) && DateUtil.IsValidExcelDate(value) && cell.DateCellValue is { } date)
        {
            return new SheetCell(column, CellKind.Date, null, value, DateOnly.FromDateTime(date), formula, check);
        }

        return new SheetCell(column, CellKind.Number, null, value, null, formula, check);
    }
}
