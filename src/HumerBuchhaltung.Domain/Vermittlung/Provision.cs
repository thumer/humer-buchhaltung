using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Vermittlung;

/// <summary>The commission of a case: calculated from order sum and rate, or a fixed amount a person set instead.</summary>
/// <param name="Berechnet">Order sum × rate, rounded once to the cent; null while one of them is missing.</param>
/// <param name="Betrag">What is invoiced: the amount set by hand, else the calculated one.</param>
/// <param name="Ueberschrieben">The amount was set by hand and differs from the calculation, or there is no calculation.</param>
public sealed record ProvisionErgebnis(decimal? Berechnet, decimal? Betrag, bool Ueberschrieben);

/// <summary>
/// The commission calculator (requirement H-10): the installer pays the order sum (net, without Umsatzsteuer) times an
/// individually agreed rate. Rounded once, commercially to the cent (<see cref="MoneyRounding.ToCents"/>), never per digit
/// of the rate. A person may set another amount instead; it is then marked as set by hand.
/// </summary>
public static class Provision
{
    /// <summary>The highest rate accepted, in percent; agreed rates are usually 1 to 5 %.</summary>
    public const decimal MaxSatzProzent = 100m;

    /// <summary>Order sum × rate in percent, to the cent.</summary>
    public static decimal Berechnen(decimal auftragssumme, decimal satzProzent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(auftragssumme);
        ArgumentOutOfRangeException.ThrowIfNegative(satzProzent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(satzProzent, MaxSatzProzent);
        return MoneyRounding.ToCents(auftragssumme * satzProzent / 100m);
    }

    /// <summary>The commission from what is known; <paramref name="festgesetzt"/> wins over the calculation.</summary>
    public static ProvisionErgebnis Ermitteln(decimal? auftragssumme, decimal? satzProzent, decimal? festgesetzt)
    {
        decimal? berechnet = auftragssumme is { } summe && satzProzent is { } satz && summe >= 0m && satz is >= 0m and <= MaxSatzProzent
            ? Berechnen(summe, satz)
            : null;
        return festgesetzt is { } betrag
            ? new ProvisionErgebnis(berechnet, betrag, berechnet != betrag)
            : new ProvisionErgebnis(berechnet, berechnet, false);
    }

    /// <summary>
    /// Whether the amount of a commission line is not order sum × rate – set by hand, or without the two figures – so that
    /// an invoice must not print the equation beside it. A Stornorechnung's negated amount is compared by its value.
    /// </summary>
    public static bool VonHand(decimal? auftragssumme, decimal? satzProzent, decimal betrag) =>
        Ermitteln(auftragssumme, satzProzent, Math.Abs(betrag)).Ueberschrieben;

    /// <summary>A rate in percent: 0 to 100 with at most two decimals.</summary>
    public static Checker Satz(this Checker check, string field, decimal? satzProzent)
    {
        ArgumentNullException.ThrowIfNull(check);
        return satzProzent is { } satz && (satz < 0m || satz > MaxSatzProzent || satz != decimal.Round(satz, 2))
            ? check.Add(field, FieldErrorCode.OutOfRange)
            : check;
    }
}
