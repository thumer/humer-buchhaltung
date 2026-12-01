using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// Compares the totals a workbook states with the tool's own sums of its transactions. What a
/// total means comes from what it adds up: a sum formula over the net column of the income rows
/// is the income net, over the tax column of the expense rows the Vorsteuer, whatever its label says.
/// </summary>
internal static partial class TotalsCheck
{
    public static QuartalSummen Sum(IReadOnlyList<RowTransaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        var einnahmen = transactions.Where(transaction => transaction.Abschnitt == Abschnitt.Einnahmen).ToList();
        var ausgaben = transactions.Where(transaction => transaction.Abschnitt == Abschnitt.Ausgaben).ToList();
        var eigenleistungen = transactions.Where(transaction => transaction.Abschnitt == Abschnitt.Eigenleistung).ToList();
        return new QuartalSummen(
            transactions.Count,
            einnahmen.Count,
            ausgaben.Count,
            eigenleistungen.Count,
            einnahmen.Sum(transaction => transaction.Netto),
            ausgaben.Sum(transaction => transaction.Netto),
            ausgaben.Sum(transaction => transaction.Umsatzsteuer),
            eigenleistungen.Sum(transaction => transaction.Netto));
    }

    /// <param name="transactions">All transactions of the quarter, every sheet.</param>
    /// <param name="totals">All totals of the quarter, every sheet.</param>
    public static List<Kontrollsumme> Compare(IReadOnlyList<RowTransaction> transactions, IReadOnlyList<RowTotal> totals)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(totals);
        var result = new List<Kontrollsumme>();
        foreach (var total in totals)
        {
            var sheet = transactions.Where(transaction => transaction.SheetIndex == total.SheetIndex).ToList();
            var bedeutung = Meaning(total, sheet);
            if (bedeutung == Bedeutung.Unbekannt)
            {
                result.Add(new Kontrollsumme(total.Quelle, total.Zelle, total.Label, total.Formula, bedeutung, Summenart.Quartalssumme, total.Wert, null, null, null, FormulaHints(total)));
                continue;
            }

            var relevant = sheet.Where(transaction => Counts(transaction, bedeutung)).ToList();
            var art = relevant.Any(transaction => transaction.Quelle.Zeile > total.Quelle.Zeile) ? Summenart.Zwischensumme : Summenart.Quartalssumme;
            var hints = FormulaHints(total);
            decimal berechnet;
            if (art == Summenart.Quartalssumme)
            {
                berechnet = transactions.Where(transaction => Counts(transaction, bedeutung)).Sum(transaction => Amount(transaction, bedeutung));
                if (total.Range is { } range)
                {
                    var outside = relevant.Where(transaction => !InRange(transaction, bedeutung, range)).Select(transaction => transaction.Quelle.ToString()).ToList();
                    if (outside.Count > 0)
                    {
                        hints.Add(Hinweis.Of(HinweisCode.BereichUnvollstaendig, outside));
                    }
                }
            }
            else
            {
                berechnet = total.Range is { } range
                    ? relevant.Where(transaction => InRange(transaction, bedeutung, range)).Sum(transaction => Amount(transaction, bedeutung))
                    : relevant.Where(transaction => transaction.Quelle.Zeile < total.Quelle.Zeile && transaction.Quelle.Zeile > PreviousTotalRow(total, totals, bedeutung, sheet))
                        .Sum(transaction => Amount(transaction, bedeutung));
            }

            if (total.Range is { } sumRange)
            {
                var inner = totals.Where(other => other != total && other.SheetIndex == total.SheetIndex && sumRange.Contains(other.Column, other.Quelle.Zeile))
                    .Select(other => other.Quelle.ToString()).ToList();
                if (inner.Count > 0)
                {
                    hints.Add(Hinweis.Of(HinweisCode.BereichEnthaeltSumme, inner));
                }
            }

            var differenz = total.Wert - berechnet;
            if (differenz != 0)
            {
                hints.Add(Hinweis.Of(HinweisCode.SummeWeichtAb));
            }

            result.Add(new Kontrollsumme(total.Quelle, total.Zelle, total.Label, total.Formula, bedeutung, art, total.Wert, berechnet, differenz, differenz == 0, hints));
        }

        return result;
    }

    private static Bedeutung Meaning(RowTotal total, List<RowTransaction> sheet)
    {
        if (total.Range is { } range)
        {
            var covered = sheet.Where(transaction => transaction.Quelle.Zeile >= range.FirstRow && transaction.Quelle.Zeile <= range.LastRow).ToList();
            return covered.Count > 0 && covered.Select(transaction => transaction.Abschnitt).Distinct().Count() == 1
                ? ByColumn(covered[0].Abschnitt, range.Column, covered)
                : Bedeutung.Unbekannt;
        }

        if (total.Abschnitt is not { } section)
        {
            return Bedeutung.Unbekannt;
        }

        var before = sheet.Where(transaction => transaction.Abschnitt == section && transaction.Quelle.Zeile < total.Quelle.Zeile).ToList();
        var byColumn = before.Count > 0 ? ByColumn(section, total.Column, before) : Bedeutung.Unbekannt;
        if (byColumn != Bedeutung.Unbekannt || total.Label is null)
        {
            return byColumn;
        }

        // A plain figure in another column: only a label that says what it is ties it to the transactions.
        return total.Label switch
        {
            var label when section == Abschnitt.Ausgaben && TaxLabel().IsMatch(label) => Bedeutung.Vorsteuer,
            var label when section == Abschnitt.Einnahmen && IncomeLabel().IsMatch(label) => Bedeutung.EinnahmenNetto,
            var label when section == Abschnitt.Ausgaben && ExpenseLabel().IsMatch(label) => Bedeutung.AusgabenNetto,
            _ => Bedeutung.Unbekannt,
        };
    }

    private static Bedeutung ByColumn(Abschnitt section, int column, List<RowTransaction> transactions)
    {
        if (transactions.All(transaction => transaction.NetColumn == column))
        {
            return section switch
            {
                Abschnitt.Einnahmen => Bedeutung.EinnahmenNetto,
                Abschnitt.Ausgaben => Bedeutung.AusgabenNetto,
                _ => Bedeutung.Eigenleistung,
            };
        }

        return section == Abschnitt.Ausgaben && transactions.All(transaction => transaction.VatColumn == column) ? Bedeutung.Vorsteuer : Bedeutung.Unbekannt;
    }

    private static bool Counts(RowTransaction transaction, Bedeutung bedeutung) => bedeutung switch
    {
        Bedeutung.EinnahmenNetto => transaction.Abschnitt == Abschnitt.Einnahmen,
        Bedeutung.AusgabenNetto or Bedeutung.Vorsteuer => transaction.Abschnitt == Abschnitt.Ausgaben,
        Bedeutung.Eigenleistung => transaction.Abschnitt == Abschnitt.Eigenleistung,
        _ => false,
    };

    private static decimal Amount(RowTransaction transaction, Bedeutung bedeutung) =>
        bedeutung == Bedeutung.Vorsteuer ? transaction.Umsatzsteuer : transaction.Netto;

    private static bool InRange(RowTransaction transaction, Bedeutung bedeutung, SumRange range) =>
        range.Contains(bedeutung == Bedeutung.Vorsteuer ? transaction.VatColumn ?? -1 : transaction.NetColumn, transaction.Quelle.Zeile);

    private static int PreviousTotalRow(RowTotal total, IReadOnlyList<RowTotal> totals, Bedeutung bedeutung, List<RowTransaction> sheet) =>
        totals.Where(other => other.SheetIndex == total.SheetIndex && other.Quelle.Zeile < total.Quelle.Zeile && Meaning(other, sheet) == bedeutung)
            .Select(other => other.Quelle.Zeile)
            .DefaultIfEmpty(0)
            .Max();

    private static List<Hinweis> FormulaHints(RowTotal total) => total.Check switch
    {
        FormulaCheck.Differs => [Hinweis.Of(HinweisCode.FormelNeuberechnungWeichtAb)],
        FormulaCheck.NotEvaluable => [Hinweis.Of(HinweisCode.FormelNichtPruefbar)],
        _ => [],
    };

    [GeneratedRegex(@"vorsteuer|zahllast|mwst|ust", RegexOptions.IgnoreCase)]
    private static partial Regex TaxLabel();

    [GeneratedRegex(@"einnahmen", RegexOptions.IgnoreCase)]
    private static partial Regex IncomeLabel();

    [GeneratedRegex(@"ausgaben", RegexOptions.IgnoreCase)]
    private static partial Regex ExpenseLabel();
}
