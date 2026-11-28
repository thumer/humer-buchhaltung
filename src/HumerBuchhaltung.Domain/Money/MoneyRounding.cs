namespace HumerBuchhaltung.Domain.Money;

/// <summary>
/// Single place for rounding monetary amounts. Amounts are rounded per line item to cents,
/// half away from zero (commercial rounding). Totals are built from already rounded items.
/// </summary>
public static class MoneyRounding
{
    public const int DecimalPlaces = 2;

    public static decimal ToCents(decimal amount) =>
        Math.Round(amount, DecimalPlaces, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Calculated Umsatzsteuer from a net amount and a tax rate in percent.
    /// Used as a suggestion and plausibility check; the amount printed on the Beleg is authoritative.
    /// </summary>
    public static decimal Umsatzsteuer(decimal netAmount, decimal ratePercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ratePercent);
        return ToCents(netAmount * ratePercent / 100m);
    }
}
