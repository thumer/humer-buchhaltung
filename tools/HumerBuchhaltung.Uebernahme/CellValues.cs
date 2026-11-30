using System.Globalization;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>An amount read from a cell, rounded to cents, and how it was obtained.</summary>
internal readonly record struct ReadAmount(decimal Value, bool FromText, bool Rounded, bool FromFormula);

/// <summary>Turns cells into amounts, dates and rates, also when they were typed as text.</summary>
internal static partial class CellValues
{
    private static readonly string[] DateFormats = ["d.M.yyyy", "d.M.yy", "yyyy-MM-dd", "d.M.yyyy H:mm", "d.M.yyyy H:mm:ss"];

    /// <summary>Below this, what is left after rounding to cents is the binary noise of a double (0.1 + 0.2), not a real digit.</summary>
    private const decimal Noise = 0.000001m;

    /// <summary>
    /// The amount in a cell, rounded to cents (AGENTS.md: amounts read from Excel are always rounded
    /// to cents). False when the cell is empty or holds something that is no amount.
    /// </summary>
    public static bool TryAmount(SheetCell? cell, out ReadAmount amount)
    {
        amount = default;
        if (cell is null)
        {
            return false;
        }

        if (cell.Kind == CellKind.Number)
        {
            amount = Rounded(ToDecimal(cell.Number!.Value), fromText: false, fromFormula: cell.Formula is not null);
            return true;
        }

        if (cell.Kind == CellKind.Text && TryParseAmount(cell.Text, out var parsed))
        {
            amount = Rounded(parsed, fromText: true, fromFormula: cell.Formula is not null);
            return true;
        }

        return false;
    }

    /// <summary>An amount typed as text the Austrian way ("1.234,56", "-13,70 €", "€ 3,20") or with a decimal point.</summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Replace("€", string.Empty, StringComparison.Ordinal)
            .Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("'", string.Empty, StringComparison.Ordinal);
        var negative = false;
        if (cleaned.EndsWith('-'))
        {
            negative = true;
            cleaned = cleaned[..^1];
        }

        if (cleaned.StartsWith('-'))
        {
            negative = !negative;
            cleaned = cleaned[1..];
        }

        if (cleaned.Contains(',', StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }
        else if (ThousandsWithDots().IsMatch(cleaned))
        {
            cleaned = cleaned.Replace(".", string.Empty, StringComparison.Ordinal);
        }

        if (!PlainNumber().IsMatch(cleaned) || !decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        value = negative ? -value : value;
        return true;
    }

    /// <summary>A date from a date cell or from text like "17.03.2026".</summary>
    public static bool TryDate(SheetCell? cell, out DateOnly date, out bool fromText)
    {
        date = default;
        fromText = false;
        switch (cell)
        {
            case { Kind: CellKind.Date, Date: { } value }:
                date = value;
                return true;
            case { Kind: CellKind.Text, Text: { } text }
                when DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed):
                date = DateOnly.FromDateTime(parsed);
                fromText = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>A tax rate in percent: 20, "20 %", or 0.2 from a cell formatted as percent.</summary>
    public static bool TryRate(SheetCell? cell, out decimal ratePercent)
    {
        ratePercent = 0;
        decimal raw;
        if (cell is { Kind: CellKind.Number, Number: { } number })
        {
            raw = ToDecimal(number);
        }
        else if (cell is { Kind: CellKind.Text, Text: { } text } && TryParseAmount(text.Replace("%", string.Empty, StringComparison.Ordinal), out var parsed))
        {
            raw = parsed;
        }
        else
        {
            return false;
        }

        ratePercent = raw is > 0 and < 1 ? raw * 100 : raw;
        ratePercent = decimal.Round(ratePercent, 2);
        return ratePercent is >= 0 and <= 100;
    }

    /// <summary>
    /// A double as the shortest decimal that reads back as the same double: 2.8, not
    /// 2.79999999999999982236431605997495353221893310546875. That is the number Excel shows.
    /// </summary>
    public static decimal ToDecimal(double value) =>
        decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static ReadAmount Rounded(decimal raw, bool fromText, bool fromFormula)
    {
        var cents = MoneyRounding.ToCents(raw);
        return new ReadAmount(cents, fromText, Math.Abs(cents - raw) >= Noise, fromFormula);
    }

    [GeneratedRegex(@"^\d{1,3}(\.\d{3})+$")]
    private static partial Regex ThousandsWithDots();

    [GeneratedRegex(@"^\d+(\.\d+)?$")]
    private static partial Regex PlainNumber();
}
