using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The private share of an expense position, in percent. The business part of an amount is
/// rounded per position, so that totals are made of rounded positions.
/// </summary>
public static class Privatanteil
{
    /// <summary>
    /// The business part of <paramref name="amount"/> when <paramref name="privatanteilPercent"/> of it is private,
    /// rounded to cents: the deductible Vorsteuer of a position, and its expense in the Einnahmen-Ausgaben-Rechnung.
    /// </summary>
    public static decimal BusinessShare(decimal amount, decimal privatanteilPercent)
    {
        Validate(privatanteilPercent);
        return MoneyRounding.ToCents(amount * (100m - privatanteilPercent) / 100m);
    }

    /// <summary>A Privatanteil lies between 0 and 100 %.</summary>
    public static void Validate(decimal privatanteilPercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(privatanteilPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(privatanteilPercent, 100m);
    }
}
