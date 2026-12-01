using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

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
/// <param name="Column">From 0 (A).</param>
internal sealed record SheetCell(int Column, CellKind Kind, string? Text, double? Number, DateOnly? Date, string? Formula, FormulaCheck? Check)
{
    public string Address(int row) => ColumnName(Column) + row.ToString(CultureInfo.InvariantCulture);

    /// <summary>The value as text, for the list of unmapped rows and the details on the console.</summary>
    public string Display() => Kind switch
    {
        CellKind.Number => Number!.Value.ToString("0.##########", CultureInfo.InvariantCulture),
        CellKind.Date => Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Text ?? string.Empty,
    };

    /// <summary>"A" for 0, "AB" for 27.</summary>
    public static string ColumnName(int column)
    {
        var name = string.Empty;
        for (var number = column + 1; number > 0; number = (number - 1) / 26)
        {
            name = (char)('A' + ((number - 1) % 26)) + name;
        }

        return name;
    }

    /// <summary>0 for "A", 27 for "AB".</summary>
    public static int ColumnIndex(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return name.ToUpperInvariant().Aggregate(0, (sum, letter) => (sum * 26) + (letter - 'A' + 1)) - 1;
    }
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

/// <param name="LastRow">The last row number that is used in the sheet.</param>
internal sealed record Sheet(string Name, int LastRow, IReadOnlyList<SheetRow> Rows, IReadOnlyList<MergedArea> Merged);

internal sealed record WorkbookContent(string FileName, string Sha256, IReadOnlyList<Sheet> Sheets);

/// <summary>
/// Reads a workbook (.xlsx) into plain rows and cells. The file is opened for reading only and
/// never changed. Formula cells keep the value Excel stored; every formula is then calculated
/// anew, and the comparison is noted per cell.
/// </summary>
internal static partial class WorkbookReader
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
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException($"'{Path.GetFileName(path)}' is not a readable .xlsx workbook: {exception.Message}", exception);
        }

        using (workbook)
        {
            // First what Excel stored, then a fresh calculation of the same formulas to compare.
            var uses1904 = Uses1904DateSystem(bytes);
            var stored = workbook.Worksheets.Select(worksheet => ReadStored(worksheet, uses1904)).ToList();
            var evaluated = Recalculate(workbook);
            var sheets = stored.Select(sheet => WithChecks(sheet, evaluated)).ToList();
            return new WorkbookContent(Path.GetFileName(path), sha256, sheets);
        }
    }

    private static (string Name, IXLWorksheet Worksheet, List<(int Row, bool Hidden, List<SheetCell> Cells)> Rows, List<MergedArea> Merged) ReadStored(IXLWorksheet worksheet, bool uses1904)
    {
        var rows = new List<(int Row, bool Hidden, List<SheetCell> Cells)>();
        foreach (var row in worksheet.RowsUsed(XLCellsUsedOptions.Contents))
        {
            var cells = row.CellsUsed(XLCellsUsedOptions.Contents)
                .Select(cell => ReadCell(cell, uses1904))
                .OfType<SheetCell>()
                .OrderBy(cell => cell.Column)
                .ToList();
            if (cells.Count > 0)
            {
                rows.Add((row.RowNumber(), row.IsHidden, cells));
            }
        }

        var merged = worksheet.MergedRanges
            .Select(range => new MergedArea(
                range.RangeAddress.FirstAddress.RowNumber,
                range.RangeAddress.LastAddress.RowNumber,
                range.RangeAddress.FirstAddress.ColumnNumber - 1,
                range.RangeAddress.LastAddress.ColumnNumber - 1))
            .ToList();
        return (worksheet.Name, worksheet, rows, merged);
    }

    private static SheetCell? ReadCell(IXLCell cell, bool uses1904)
    {
        var column = cell.Address.ColumnNumber - 1;
        var formula = cell.HasFormula ? cell.FormulaA1 : null;
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (value.Type == XLDataType.Number && IsDateFormat(cell.Style.NumberFormat) && SerialToDate(value.GetNumber(), uses1904) is { } date)
        {
            // A date format ClosedXML does not take for one, such as the built-in "mmm-yy".
            return new SheetCell(column, CellKind.Date, null, value.GetNumber(), date, formula, null);
        }

        return value.Type switch
        {
            XLDataType.Text => string.IsNullOrWhiteSpace(value.GetText()) ? null : new SheetCell(column, CellKind.Text, value.GetText().Trim(), null, null, formula, null),
            XLDataType.Number => new SheetCell(column, CellKind.Number, null, value.GetNumber(), null, formula, null),
            XLDataType.DateTime => new SheetCell(column, CellKind.Date, null, value.GetUnifiedNumber(), DateOnly.FromDateTime(value.GetDateTime()), formula, null),
            XLDataType.TimeSpan => new SheetCell(column, CellKind.Number, null, value.GetUnifiedNumber(), null, formula, null),
            XLDataType.Boolean => new SheetCell(column, CellKind.Boolean, value.GetBoolean() ? "WAHR" : "FALSCH", null, null, formula, null),
            XLDataType.Error => new SheetCell(column, CellKind.Error, "#FEHLER", null, null, formula, null),
            _ => formula is null ? null : new SheetCell(column, CellKind.Text, null, null, null, formula, null),
        };
    }

    /// <summary>Built-in number formats that show a date (ECMA-376, 18.8.30, and the usual East Asian ones).</summary>
    private static bool IsDateFormat(IXLNumberFormat format)
    {
        var id = format.NumberFormatId;
        if (id is (>= 14 and <= 17) or 22 or (>= 27 and <= 36) or (>= 50 and <= 58))
        {
            return true;
        }

        // A custom format: a day, month or year token outside quoted text and [..] sections.
        var code = format.Format;
        return !string.IsNullOrEmpty(code) && DateToken().IsMatch(QuotedOrBracketed().Replace(code, string.Empty));
    }

    private static DateOnly? SerialToDate(double serial, bool uses1904)
    {
        if (serial is < 1 or > 2_958_465)
        {
            return null;
        }

        var date = uses1904 ? new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddDays(Math.Floor(serial)) : DateTime.FromOADate(Math.Floor(serial));
        return DateOnly.FromDateTime(date);
    }

    /// <summary>Workbooks saved from an old Mac format count days from 1904; ClosedXML applies that only to cells it takes for dates itself.</summary>
    private static bool Uses1904DateSystem(byte[] bytes)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (zip.GetEntry("xl/workbook.xml") is not { } entry)
            {
                return false;
            }

            using var reader = new StreamReader(entry.Open());
            return Date1904().IsMatch(reader.ReadToEnd());
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"date1904\s*=\s*[""'](1|true)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex Date1904();

    [GeneratedRegex("""("[^"]*"|\[[^\]]*\]|\\.)""")]
    private static partial Regex QuotedOrBracketed();

    [GeneratedRegex("[dmyDMYjJtT]")]
    private static partial Regex DateToken();

    /// <summary>The freshly calculated value of every formula cell, by sheet and address; null when the workbook cannot be calculated.</summary>
    private static Dictionary<(string Sheet, string Address), XLCellValue>? Recalculate(XLWorkbook workbook)
    {
        var formulas = workbook.Worksheets
            .SelectMany(worksheet => worksheet.CellsUsed(XLCellsUsedOptions.Contents).Where(cell => cell.HasFormula))
            .ToList();
        try
        {
            foreach (var cell in formulas)
            {
                cell.InvalidateFormula();
            }

            workbook.RecalculateAllFormulas();
            return formulas.ToDictionary(cell => (cell.Worksheet.Name, cell.Address.ToString()!), cell => cell.Value);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static Sheet WithChecks(
        (string Name, IXLWorksheet Worksheet, List<(int Row, bool Hidden, List<SheetCell> Cells)> Rows, List<MergedArea> Merged) sheet,
        Dictionary<(string Sheet, string Address), XLCellValue>? evaluated)
    {
        var rows = sheet.Rows
            .Select(row => new SheetRow(
                row.Row,
                row.Hidden,
                [.. row.Cells
                    .Select(cell => cell.Formula is null ? cell : cell with { Check = Check(cell, evaluated, sheet.Name, cell.Address(row.Row)) })
                    .Where(cell => cell.Kind != CellKind.Text || cell.Text is not null)]))
            .Where(row => row.Cells.Count > 0)
            .ToList();
        return new Sheet(sheet.Name, rows.Count == 0 ? 0 : rows[^1].Number, rows, sheet.Merged);
    }

    private static FormulaCheck Check(SheetCell cell, Dictionary<(string Sheet, string Address), XLCellValue>? evaluated, string sheet, string address)
    {
        if (evaluated is null || !evaluated.TryGetValue((sheet, address), out var fresh) || fresh.IsError)
        {
            return FormulaCheck.NotEvaluable;
        }

        return cell.Kind switch
        {
            CellKind.Number or CellKind.Date => fresh.IsUnifiedNumber && Math.Abs(fresh.GetUnifiedNumber() - cell.Number!.Value) < Tolerance ? FormulaCheck.Same : FormulaCheck.Differs,
            CellKind.Text => fresh.IsText && fresh.GetText().Trim() == cell.Text ? FormulaCheck.Same : FormulaCheck.Differs,
            CellKind.Boolean => fresh.IsBoolean && (fresh.GetBoolean() ? "WAHR" : "FALSCH") == cell.Text ? FormulaCheck.Same : FormulaCheck.Differs,
            _ => FormulaCheck.Same,
        };
    }
}
