using System.Globalization;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>A transaction as read from one row, before the year-wide checks add keys, links and further notes.</summary>
internal sealed class RowTransaction
{
    public required Zeilenbezug Quelle { get; init; }

    public required int SheetIndex { get; init; }

    public required Abschnitt Abschnitt { get; init; }

    public string? Anlage { get; init; }

    public required BuchungArt Art { get; init; }

    public string? PartnerName { get; init; }

    public string? Text { get; init; }

    public string? Notiz { get; init; }

    public required DateOnly Datum { get; init; }

    public Zeitraum? Leistung { get; init; }

    public required decimal Netto { get; init; }

    public required decimal Umsatzsteuer { get; init; }

    public decimal? Satz { get; init; }

    public decimal? BruttoLautMappe { get; init; }

    public string? Steuerschluessel { get; init; }

    public decimal? UmsatzsteuerGerechnet { get; init; }

    public required int NetColumn { get; init; }

    public int? VatColumn { get; init; }

    public List<Hinweis> Hinweise { get; } = [];

    public string Key { get; set; } = string.Empty;

    public string? StornoVon { get; set; }

    public string? StorniertDurch { get; set; }

    public string? Ersetzt { get; set; }

    public string? ErsetztDurch { get; set; }

    public string? PartnerKey => PartnerName is null ? null : global::HumerBuchhaltung.Uebernahme.PartnerName.Normalize(PartnerName);

    public void Note(HinweisCode code, IReadOnlyList<string>? bezug = null)
    {
        if (Hinweise.All(hinweis => hinweis.Code != code))
        {
            Hinweise.Add(Hinweis.Of(code, bezug));
        }
    }
}

/// <summary>A total the sheet states, before it is compared.</summary>
internal sealed record RowTotal(
    Zeilenbezug Quelle,
    int SheetIndex,
    int Column,
    string Zelle,
    string? Label,
    string? Formula,
    decimal Wert,
    SumRange? Range,
    FormulaCheck? Check,
    Abschnitt? Abschnitt);

/// <summary>A SUM over one column, rows from 1.</summary>
internal sealed record SumRange(int Column, int FirstRow, int LastRow)
{
    public bool Contains(int column, int row) => column == Column && row >= FirstRow && row <= LastRow;
}

internal sealed record SheetTitle(Zeilenbezug Quelle, string Text, int? Quartal, int? Jahr);

internal sealed record SheetResult(
    IReadOnlyList<RowTransaction> Transactions,
    IReadOnlyList<RowTotal> Totals,
    IReadOnlyList<ErkannteZeile> Recognized,
    IReadOnlyList<NichtZugeordneteZeile> Unmapped,
    int BlankRows,
    SheetTitle? Title);

/// <summary>
/// Reads one sheet of a quarterly workbook. The layout is found from the content, not from fixed
/// rows: a heading row names a block (a site of the income, "Ausgaben", "Eigenleistung"), a header
/// row names the columns, a row with a date and an amount is a transaction, a row with a label like
/// "Summe" or a sum formula is a total. Everything else is listed as not mapped.
/// </summary>
internal static partial class SheetParser
{
    private const string ZeroRateIncomeKey = "RC";

    private enum Role
    {
        Date,
        Partner,
        Text,
        Net,
        Rate,
        Vat,
        Gross,
    }

    public static SheetResult Parse(Sheet sheet, int sheetIndex, Jahresregelwerk regelwerk)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(regelwerk);
        var state = new State(sheet, sheetIndex, regelwerk);
        foreach (var row in sheet.Rows)
        {
            state.Read(row);
        }

        var lastFilled = sheet.Rows.Count == 0 ? 0 : sheet.Rows[^1].Number;
        return new SheetResult(state.Transactions, state.Totals, state.Recognized, state.Unmapped, lastFilled - sheet.Rows.Count, state.Title);
    }

    /// <summary>A sum formula over one column ("SUM(D5:D17)"); null for any other formula.</summary>
    public static SumRange? ParseSum(string? formula)
    {
        if (formula is null || SumFormula().Match(formula) is not { Success: true } match
            || !string.Equals(match.Groups["c1"].Value, match.Groups["c2"].Value, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var column = NPOI.SS.Util.CellReference.ConvertColStringToIndex(match.Groups["c1"].Value.ToUpperInvariant());
        var first = int.Parse(match.Groups["r1"].Value, CultureInfo.InvariantCulture);
        var last = int.Parse(match.Groups["r2"].Value, CultureInfo.InvariantCulture);
        return new SumRange(column, Math.Min(first, last), Math.Max(first, last));
    }

    /// <summary>The quarter and year a heading names ("Umsatzsteuervoranmeldung 2.Quartal 2026"); also used for file names.</summary>
    public static (int Quartal, int? Jahr)? QuarterIn(string? text)
    {
        if (text is null || QuarterText().Match(text) is not { Success: true } match)
        {
            return null;
        }

        int? year = match.Groups["y"].Success ? int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture) : null;
        return (int.Parse(match.Groups["q"].Value, CultureInfo.InvariantCulture), year is < 100 ? 2000 + year : year);
    }

    private static string HeaderWord(string text) => HeaderNoise().Replace(text.ToLowerInvariant(), string.Empty);

    private static Role? HeaderRole(string text) => HeaderWord(text) switch
    {
        "datum" or "zahlungsdatum" or "belegdatum" => Role.Date,
        "name" or "lieferant" or "partner" or "firma" or "geschaeftspartner" or "geschäftspartner" => Role.Partner,
        "art" or "text" or "bezeichnung" or "beschreibung" => Role.Text,
        "netto" or "betrag" or "nettobetrag" => Role.Net,
        "mwstsatz" or "ustsatz" or "satz" or "steuersatz" => Role.Rate,
        "mwst" or "ust" or "vorsteuer" or "steuer" or "umsatzsteuer" => Role.Vat,
        "brutto" or "bruttobetrag" => Role.Gross,
        _ => null,
    };

    [GeneratedRegex(@"^\s*SUM\(\s*\$?(?<c1>[A-Za-z]{1,3})\$?(?<r1>\d+)\s*:\s*\$?(?<c2>[A-Za-z]{1,3})\$?(?<r2>\d+)\s*\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SumFormula();

    [GeneratedRegex(@"(?<q>[1-4])\s*\.?\s*Quartal\s*(?<y>\d{4}|\d{2})?(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex QuarterText();

    [GeneratedRegex(@"[\s\-.%:/()]")]
    private static partial Regex HeaderNoise();

    [GeneratedRegex(@"^(zwischensumme|summe|gesamt|einnahmen\s*(netto|gesamt|summe)|ausgaben\s*(netto|gesamt|summe)|fa\s*zahllast|zahllast|vorsteuer|mwst|ust|ergebnis|überschuss|ueberschuss|gewinn|verlust)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TotalLabel();

    [GeneratedRegex(@"^(pv[\s\-]*)?anlage\b", RegexOptions.IgnoreCase)]
    private static partial Regex SiteHeading();

    [GeneratedRegex(@"^einnahmen\b", RegexOptions.IgnoreCase)]
    private static partial Regex IncomeHeading();

    [GeneratedRegex(@"^ausgaben\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExpenseHeading();

    [GeneratedRegex(@"^eigenleistung", RegexOptions.IgnoreCase)]
    private static partial Regex OwnWorkHeading();

    private sealed class State(Sheet sheet, int sheetIndex, Jahresregelwerk regelwerk)
    {
        private Abschnitt? _section;
        private string? _anlage;
        private Dictionary<Role, int>? _header;

        public List<RowTransaction> Transactions { get; } = [];

        public List<RowTotal> Totals { get; } = [];

        public List<ErkannteZeile> Recognized { get; } = [];

        public List<NichtZugeordneteZeile> Unmapped { get; } = [];

        public SheetTitle? Title { get; private set; }

        public void Read(SheetRow row)
        {
            var texts = row.Cells.Where(cell => cell.Kind == CellKind.Text).ToList();
            var numbers = row.Cells.Where(cell => cell.Kind == CellKind.Number).ToList();

            if (FindDate(row) is { } dateCell)
            {
                ReadTransaction(row, dateCell);
                return;
            }

            if (texts.FirstOrDefault(cell => TotalLabel().IsMatch(cell.Text!)) is { } label && numbers.Count > 0)
            {
                ReadTotals(row, label.Text, numbers);
                return;
            }

            if (numbers.Count > 0)
            {
                if (numbers.All(cell => cell.Formula is not null) && texts.Count == 0)
                {
                    ReadTotals(row, label: null, numbers);
                }
                else
                {
                    NotMapped(row, _section is null ? Grund.AusserhalbAbschnitt : HasUnreadableDate(row) ? Grund.DatumNichtLesbar : Grund.OhneDatum);
                }

                return;
            }

            if (texts.Count == 0)
            {
                // Only booleans or errors.
                NotMapped(row, Grund.UnbekannteZeile);
                return;
            }

            ReadTextRow(row, texts);
        }

        private void ReadTextRow(SheetRow row, List<SheetCell> texts)
        {
            var first = texts[0].Text!;
            if (Transactions.Count == 0 && _section is null && QuarterIn(first) is { } quarter && Title is null)
            {
                Title = new SheetTitle(Where(row), first, quarter.Quartal, quarter.Jahr);
                Recognize(row, ZeilenArt.Ueberschrift, first);
                return;
            }

            var roles = texts.Select(cell => (cell.Column, Role: HeaderRole(cell.Text!))).ToList();
            if (roles.All(item => item.Role is not null))
            {
                // A lone caption ("MWSt") is recognised but names no columns; a full header row does.
                if (roles.Count >= 2 && roles.Any(item => item.Role == Role.Date))
                {
                    _header = roles.GroupBy(item => item.Role!.Value).ToDictionary(group => group.Key, group => group.First().Column);
                }

                Recognize(row, ZeilenArt.Kopfzeile, string.Join(" | ", texts.Select(cell => cell.Text)));
                return;
            }

            Abschnitt? section = texts.Count != 1 ? null
                : SiteHeading().IsMatch(first) || IncomeHeading().IsMatch(first) ? Abschnitt.Einnahmen
                : ExpenseHeading().IsMatch(first) ? Abschnitt.Ausgaben
                : OwnWorkHeading().IsMatch(first) ? Abschnitt.Eigenleistung
                : null;
            if (section is { } found)
            {
                if (found != _section)
                {
                    _header = null;
                }

                _section = found;
                _anlage = SiteHeading().IsMatch(first) ? first : null;
                Recognize(row, ZeilenArt.Abschnitt, first);
                return;
            }

            NotMapped(row, _section is null ? Grund.UnbekannteZeile : HasUnreadableDate(row) ? Grund.DatumNichtLesbar : Grund.OhneDatumUndBetrag);
        }

        private void ReadTotals(SheetRow row, string? label, List<SheetCell> numbers)
        {
            var realTotals = 0;
            foreach (var cell in numbers)
            {
                var range = ParseSum(cell.Formula);
                var value = MoneyRounding.ToCents(CellValues.ToDecimal(cell.Number!.Value));
                if (cell.Formula is not null && range is null && value == 0)
                {
                    // A helper such as "=D16+D17" over empty cells: part of the template, not a total.
                    continue;
                }

                realTotals++;
                Totals.Add(new RowTotal(Where(row), sheetIndex, cell.Column, cell.Address(row.Number), label, cell.Formula, value, range, cell.Check, _section));
            }

            Recognize(row, realTotals > 0 ? ZeilenArt.Summe : ZeilenArt.Hilfsformel, label ?? string.Join(" | ", numbers.Select(cell => cell.Formula)));
        }

        private void ReadTransaction(SheetRow row, SheetCell dateCell)
        {
            if (_section is not { } section)
            {
                NotMapped(row, Grund.AusserhalbAbschnitt);
                return;
            }

            CellValues.TryDate(dateCell, out var date, out var dateFromText);
            var column = Columns(dateCell.Column, section);
            var netCell = row.At(column[Role.Net]);
            if (netCell is null)
            {
                NotMapped(row, Grund.OhneBetrag);
                return;
            }

            if (!CellValues.TryAmount(netCell, out var net))
            {
                NotMapped(row, Grund.BetragNichtLesbar);
                return;
            }

            var hints = new List<HinweisCode>();
            Collect(hints, netCell, net);
            if (dateFromText)
            {
                hints.Add(HinweisCode.DatumAusText);
            }

            var vatCell = column.TryGetValue(Role.Vat, out var vatColumn) ? row.At(vatColumn) : null;
            var vat = 0m;
            if (vatCell is not null)
            {
                if (!CellValues.TryAmount(vatCell, out var readVat))
                {
                    NotMapped(row, Grund.BetragNichtLesbar);
                    return;
                }

                Collect(hints, vatCell, readVat);
                vat = readVat.Value;
            }

            decimal? rate = column.TryGetValue(Role.Rate, out var rateColumn) && CellValues.TryRate(row.At(rateColumn), out var readRate) ? readRate : null;
            decimal? gross = null;
            if (column.TryGetValue(Role.Gross, out var grossColumn) && row.At(grossColumn) is { } grossCell)
            {
                if (!CellValues.TryAmount(grossCell, out var readGross))
                {
                    NotMapped(row, Grund.BetragNichtLesbar);
                    return;
                }

                Collect(hints, grossCell, readGross);
                gross = readGross.Value;
                if (gross != net.Value + vat)
                {
                    hints.Add(HinweisCode.BruttoWeichtAb);
                }
            }

            var partner = column.TryGetValue(Role.Partner, out var partnerColumn) ? row.At(partnerColumn)?.Display() : null;
            var text = column.TryGetValue(Role.Text, out var textColumn) ? row.At(textColumn)?.Display() : null;
            string? note = null;
            if (section == Abschnitt.Eigenleistung)
            {
                // Here the columns hold what was done and how it was valued; there is no partner.
                note = text;
                text = partner;
                partner = null;
                hints.Add(HinweisCode.Eigenleistung);
            }
            else if (partner is null)
            {
                hints.Add(HinweisCode.PartnerFehlt);
            }

            if (text is null)
            {
                hints.Add(HinweisCode.TextFehlt);
            }

            var used = column.Values.ToHashSet();
            if (sheet.Merged.Any(area => area.CoversRow(row.Number) && area.LastColumn > area.FirstColumn
                    && used.Count(index => index >= area.FirstColumn && index <= area.LastColumn) >= 2))
            {
                hints.Add(HinweisCode.VerbundeneZelle);
            }

            if (row.Hidden)
            {
                hints.Add(HinweisCode.ZeileAusgeblendet);
            }

            Zeitraum? leistung = null;
            if (section == Abschnitt.Einnahmen)
            {
                leistung = Leistungszeitraum.From(text, date);
                if (leistung is null)
                {
                    hints.Add(HinweisCode.LeistungszeitraumFehlt);
                }
                else if (leistung.Unklar)
                {
                    hints.Add(HinweisCode.LeistungszeitraumUnklar);
                }
            }

            var (key, calculated) = TaxKey(section, net.Value, vat, rate, hints);
            var transaction = new RowTransaction
            {
                Quelle = Where(row),
                SheetIndex = sheetIndex,
                Abschnitt = section,
                Anlage = section == Abschnitt.Einnahmen ? _anlage : null,
                Art = section == Abschnitt.Einnahmen ? BuchungArt.Einnahme : BuchungArt.Ausgabe,
                PartnerName = partner,
                Text = text,
                Notiz = note,
                Datum = date,
                Leistung = leistung,
                Netto = net.Value,
                Umsatzsteuer = vat,
                Satz = rate,
                BruttoLautMappe = gross,
                Steuerschluessel = key,
                UmsatzsteuerGerechnet = calculated,
                NetColumn = column[Role.Net],
                VatColumn = column.ContainsKey(Role.Vat) ? vatColumn : null,
            };
            foreach (var hint in hints)
            {
                transaction.Note(hint);
            }

            Transactions.Add(transaction);
        }

        /// <summary>
        /// The proposed tax key, by the rate the amounts imply: Umsatzsteuer = Netto × rate within
        /// a cent. The rate stated in the workbook only breaks a tie and is otherwise checked.
        /// </summary>
        private (string? Key, decimal? Calculated) TaxKey(Abschnitt section, decimal net, decimal vat, decimal? rate, List<HinweisCode> hints)
        {
            var kind = section == Abschnitt.Einnahmen ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
            var keys = regelwerk.SteuerschluesselFor(kind);
            if (vat == 0)
            {
                if (rate is > 0)
                {
                    hints.Add(HinweisCode.SatzOhneUmsatzsteuer);
                }
                else if (rate is null && section == Abschnitt.Ausgaben)
                {
                    hints.Add(HinweisCode.UmsatzsteuerFehlt);
                }

                var zero = section == Abschnitt.Einnahmen
                    ? regelwerk.GetSteuerschluessel(ZeroRateIncomeKey)
                    : keys.First(key => key.RatePercent == 0 && !key.AllowsVorsteuerabzug);
                return (zero.Code, 0m);
            }

            if (section == Abschnitt.Einnahmen)
            {
                hints.Add(HinweisCode.UStBeiEinnahme);
            }

            var fitting = keys.Where(key => key.RatePercent > 0 && Math.Abs(key.CalculateUmsatzsteuer(net) - vat) <= 0.01m)
                .OrderBy(key => key.RatePercent == rate ? 0 : 1)
                .ThenBy(key => Math.Abs(key.CalculateUmsatzsteuer(net) - vat))
                .ToList();
            if (fitting.Count == 0)
            {
                hints.Add(HinweisCode.UStPasstZuKeinemSatz);
                var stated = keys.FirstOrDefault(key => key.RatePercent > 0 && key.RatePercent == rate);
                return (stated?.Code, stated?.CalculateUmsatzsteuer(net));
            }

            var chosen = fitting[0];
            var calculated = chosen.CalculateUmsatzsteuer(net);
            if (rate is { } statedRate && statedRate != chosen.RatePercent)
            {
                hints.Add(HinweisCode.SatzspalteWeichtAb);
            }

            if (calculated != vat)
            {
                hints.Add(HinweisCode.UStCentDifferenz);
            }

            return (chosen.Code, calculated);
        }

        private static void Collect(List<HinweisCode> hints, SheetCell cell, ReadAmount amount)
        {
            if (amount.FromText)
            {
                hints.Add(HinweisCode.BetragAusText);
            }

            if (amount.Rounded)
            {
                hints.Add(HinweisCode.BetragGerundet);
            }

            if (amount.FromFormula)
            {
                hints.Add(HinweisCode.BetragAusFormel);
            }

            if (cell.Check == FormulaCheck.Differs)
            {
                hints.Add(HinweisCode.FormelNeuberechnungWeichtAb);
            }
            else if (cell.Check == FormulaCheck.NotEvaluable)
            {
                hints.Add(HinweisCode.FormelNichtPruefbar);
            }
        }

        /// <summary>The columns of a transaction row: from the header row of the block, or in the order the workbooks use, counted from the date.</summary>
        private Dictionary<Role, int> Columns(int dateColumn, Abschnitt section)
        {
            if (_header is not null && _header.ContainsKey(Role.Net))
            {
                return _header;
            }

            var columns = new Dictionary<Role, int>
            {
                [Role.Date] = dateColumn,
                [Role.Partner] = dateColumn + 1,
                [Role.Text] = dateColumn + 2,
                [Role.Net] = dateColumn + 3,
            };
            if (section == Abschnitt.Ausgaben)
            {
                columns[Role.Rate] = dateColumn + 4;
                columns[Role.Vat] = dateColumn + 5;
            }
            else if (section == Abschnitt.Einnahmen)
            {
                // Income has no tax columns in the workbooks; a figure there is noticed, not ignored.
                columns[Role.Vat] = dateColumn + 5;
            }

            return columns;
        }

        private SheetCell? FindDate(SheetRow row)
        {
            if (_header is not null && _header.TryGetValue(Role.Date, out var column))
            {
                return CellValues.TryDate(row.At(column), out _, out _) ? row.At(column) : null;
            }

            return row.Cells.FirstOrDefault(cell => CellValues.TryDate(cell, out _, out _));
        }

        private bool HasUnreadableDate(SheetRow row) =>
            _header is not null && _header.TryGetValue(Role.Date, out var column) && row.At(column) is { Kind: CellKind.Text };

        private void Recognize(SheetRow row, ZeilenArt art, string? text) => Recognized.Add(new ErkannteZeile(Where(row), art, text));

        private void NotMapped(SheetRow row, Grund grund) =>
            Unmapped.Add(new NichtZugeordneteZeile(
                Where(row),
                grund,
                Hinweise.Describe(grund),
                row.Cells.ToDictionary(cell => cell.Address(row.Number), cell => cell.Formula is null ? cell.Display() : $"{cell.Display()} (={cell.Formula})")));

        private Zeilenbezug Where(SheetRow row) => new(sheet.Name, row.Number);
    }
}
