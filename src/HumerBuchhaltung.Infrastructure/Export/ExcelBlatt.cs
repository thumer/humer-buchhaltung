using ClosedXML.Excel;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// Writes one sheet from top to bottom in the calm style of the application: real numbers and dates
/// with their formats, sums as formulas, headings and sum lines as in the familiar workbook, and a
/// print setup that gives a usable page (A4, header with Mandant and year, page x of y).
/// </summary>
internal sealed class ExcelBlatt
{
    private static readonly XLColor Accent = XLColor.FromHtml("#1B6B58");
    private static readonly XLColor Muted = XLColor.FromHtml("#566270");
    private static readonly XLColor Warning = XLColor.FromHtml("#A23B12");
    private static readonly XLColor HeaderFill = XLColor.FromHtml("#EEF0F3");

    private readonly IXLWorksheet _sheet;
    private readonly HashSet<int> _rechts = [];

    public ExcelBlatt(IXLWorksheet sheet, params (string Titel, double Breite)[] spalten)
    {
        _sheet = sheet;
        Spalten = [.. spalten.Select(spalte => spalte.Titel)];
        for (var index = 0; index < spalten.Length; index++)
        {
            sheet.Column(index + 1).Width = spalten[index].Breite;
        }

        sheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
    }

    public IXLWorksheet Sheet => _sheet;

    public string Name => _sheet.Name;

    /// <summary>The row written next.</summary>
    public int Zeile { get; private set; } = 1;

    public IReadOnlyList<string> Spalten { get; }

    public void Leerzeile(int count = 1) => Zeile += count;

    /// <summary>Columns of amounts and rates: their header and their text stand right, above the figures.</summary>
    public ExcelBlatt Rechts(params int[] spalten)
    {
        _rechts.UnionWith(spalten);
        return this;
    }

    /// <summary>A reference to a cell of this sheet from another one: <c>'Einnahmen-Ausgaben'!D12</c>.</summary>
    public string Verweis(string zelle) => $"'{Name.Replace("'", "''", StringComparison.Ordinal)}'!{zelle}";

    /// <summary>Title, Mandant and Steuernummer at the top, as in the familiar workbook.</summary>
    public void Kopf(string titel, ExportKopf kopf, params string[] weitere)
    {
        var title = Cell(1);
        title.Value = titel;
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 14;
        Zeile++;
        Cell(1).Value = kopf.Mandant;
        Zeile++;
        if (!string.IsNullOrWhiteSpace(kopf.Steuernummer))
        {
            Cell(1).Value = $"Steuernummer {kopf.Steuernummer}";
            Zeile++;
        }

        foreach (var text in weitere.Where(text => text.Length > 0))
        {
            Cell(1).Value = text;
            Zeile++;
        }
    }

    /// <summary>The header of the columns; it repeats on every printed page and stays in view while scrolling.</summary>
    public int Spaltenkopf(params string[]? titel)
    {
        var texte = titel is { Length: > 0 } ? titel : [.. Spalten];
        for (var index = 0; index < texte.Length; index++)
        {
            var cell = Cell(index + 1);
            cell.Value = texte[index];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = HeaderFill;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Alignment.WrapText = true;
            if (_rechts.Contains(index + 1))
            {
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
        }

        return Zeile++;
    }

    public void Abschnitt(string titel)
    {
        var cell = Cell(1);
        cell.Value = titel;
        cell.Style.Font.Bold = true;
        cell.Style.Font.FontSize = 12;
        cell.Style.Font.FontColor = Accent;
        Zeile++;
    }

    public void Ueberschrift(string titel, bool kursiv = false)
    {
        var cell = Cell(1);
        cell.Value = titel;
        cell.Style.Font.Bold = !kursiv;
        cell.Style.Font.Italic = kursiv;
        Zeile++;
    }

    public void Info(string text, int spalte = 1)
    {
        var cell = Cell(spalte);
        cell.Value = text;
        cell.Style.Font.Italic = true;
        cell.Style.Font.FontColor = Muted;
        Zeile++;
    }

    public void Warnung(string text)
    {
        var cell = Cell(1);
        cell.Value = text;
        cell.Style.Font.Bold = true;
        cell.Style.Font.FontColor = Warning;
        Zeile++;
    }

    /// <summary>Ends the current row and returns its number.</summary>
    public int Weiter() => Zeile++;

    public IXLCell Cell(int spalte) => _sheet.Cell(Zeile, spalte);

    public void Text(int spalte, string? text, bool fett = false, bool umbrechen = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var cell = Cell(spalte);
        cell.Value = text;
        cell.Style.Font.Bold = fett;
        cell.Style.Alignment.WrapText = umbrechen;
        if (_rechts.Contains(spalte))
        {
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }
    }

    public void Zahl(int spalte, decimal value, string format = "0")
    {
        var cell = Cell(spalte);
        cell.Value = value;
        cell.Style.NumberFormat.Format = format;
    }

    public void Betrag(int spalte, decimal value, bool fett = false)
    {
        var cell = Cell(spalte);
        cell.Value = value;
        cell.Style.NumberFormat.Format = ExportText.ExcelBetrag;
        cell.Style.Font.Bold = fett;
    }

    public void Datum(int spalte, DateOnly? value)
    {
        if (value is not { } day)
        {
            return;
        }

        var cell = Cell(spalte);
        cell.Value = day.ToDateTime(TimeOnly.MinValue);
        cell.Style.DateFormat.Format = ExportText.ExcelDatum;
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }

    public void Zeitpunkt(int spalte, DateTimeOffset value)
    {
        var cell = Cell(spalte);
        cell.Value = value.DateTime;
        cell.Style.DateFormat.Format = ExportText.ExcelZeitpunkt;
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }

    /// <summary>An amount as a formula, e.g. the sum of the items above; returns the address of the cell.</summary>
    public string Formel(int spalte, string formel, bool fett = false, XLBorderStyleValues rand = XLBorderStyleValues.None)
    {
        var cell = Cell(spalte);
        cell.FormulaA1 = formel;
        cell.Style.NumberFormat.Format = ExportText.ExcelBetrag;
        cell.Style.Font.Bold = fett;
        cell.Style.Border.TopBorder = rand;
        return cell.Address.ToStringRelative();
    }

    /// <summary>
    /// A sum line: the label in the first column and in <paramref name="spalte"/> the sum of the rows
    /// <paramref name="von"/> to <paramref name="bis"/> as a formula, or zero when there were none.
    /// Returns the address of the sum.
    /// </summary>
    public string Summe(string label, int spalte, int von, int bis, bool doppelt = false)
    {
        Text(1, label, fett: true);
        var column = XLHelper.GetColumnLetterFromNumber(spalte);
        var formel = bis >= von ? $"SUM({column}{von}:{column}{bis})" : "0";
        var address = Formel(spalte, formel, fett: true, doppelt ? XLBorderStyleValues.Double : XLBorderStyleValues.Thin);
        Zeile++;
        return address;
    }

    /// <summary>A line that adds or subtracts sums of other lines: <c>=D12-D20-D24</c>.</summary>
    public string Rechenzeile(string label, int spalte, string formel, bool fett = false, bool doppelt = false)
    {
        Text(1, label, fett);
        var address = Formel(spalte, formel, fett, doppelt ? XLBorderStyleValues.Double : XLBorderStyleValues.None);
        Zeile++;
        return address;
    }

    /// <summary>
    /// A4, landscape where the sheet is wide, one page wide, the column header repeated, Mandant and
    /// year in the header, export time and page x of y in the footer.
    /// </summary>
    public void Druck(ExportKopf kopf, string titel, bool quer, int? kopfzeile, bool eineSeite = false)
    {
        var page = _sheet.PageSetup;
        page.PaperSize = XLPaperSize.A4Paper;
        page.PageOrientation = quer ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        page.FitToPages(1, eineSeite ? 1 : 0);
        page.Margins.Left = 0.5;
        page.Margins.Right = 0.5;
        page.Margins.Top = 0.8;
        page.Margins.Bottom = 0.8;
        page.Margins.Header = 0.3;
        page.Margins.Footer = 0.3;
        page.CenterHorizontally = false;
        if (kopfzeile is { } row)
        {
            page.SetRowsToRepeatAtTop(row, row);
            _sheet.SheetView.FreezeRows(row);
        }

        page.Header.Left.AddText(Escape(kopf.Mandant));
        page.Header.Center.AddText(Escape(titel));
        page.Header.Right.AddText(Escape(kopf.Steuernummer is { Length: > 0 } nummer ? $"St.-Nr. {nummer}" : string.Empty));
        page.Footer.Left.AddText(Escape($"Exportiert am {ExportText.Zeitpunkt(kopf.ExportiertAm)} von {kopf.ExportiertVon}, Humer Buchhaltung {kopf.Version}"));
        page.Footer.Right.AddText("Seite ");
        page.Footer.Right.AddText(XLHFPredefinedText.PageNumber);
        page.Footer.Right.AddText(" von ");
        page.Footer.Right.AddText(XLHFPredefinedText.NumberOfPages);
    }

    /// <summary>The ampersand starts a code in Excel's header and footer.</summary>
    private static string Escape(string text) => text.Replace("&", "&&", StringComparison.Ordinal);
}
