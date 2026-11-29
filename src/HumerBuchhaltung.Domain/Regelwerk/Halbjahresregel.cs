using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>How much of the yearly Abschreibung a year gets.</summary>
public enum AbschreibungAnteil
{
    /// <summary>The Wirtschaftsgut was not in use in that year.</summary>
    Keiner,

    /// <summary>In use for six months or less in that year: half the yearly amount.</summary>
    Halb,

    /// <summary>In use for more than six months in that year: the full yearly amount.</summary>
    Ganz,
}

/// <summary>
/// Halbjahresregel (§ 7 Abs. 2 EStG): a Wirtschaftsgut in use for more than six months of a
/// Wirtschaftsjahr gets the full yearly Abschreibung, otherwise half. Put into operation on or after
/// 1 July, the first year gets half; put into operation on 30 June or earlier, it gets the full amount.
/// The Wirtschaftsjahr is the calendar year (Einnahmen-Ausgaben-Rechnung).
/// </summary>
public static class Halbjahresregel
{
    /// <summary>Whether the first year gets only half the yearly amount: put into operation in the second half of its year.</summary>
    public static bool IsHalfInFirstYear(DateOnly inbetriebnahme) => inbetriebnahme.Month > 6;

    /// <summary>
    /// The share of <paramref name="jahr"/>: none before the Inbetriebnahme and after the Ausscheiden, half when the
    /// Wirtschaftsgut is in use for six months or less of that year, otherwise all of it. The day of the
    /// Ausscheiden is taken as the last day of use (Steuerberater: confirm).
    /// </summary>
    public static AbschreibungAnteil AnteilForJahr(int jahr, DateOnly inbetriebnahme, DateOnly? ausscheiden = null)
    {
        if (ausscheiden is { } end && end < inbetriebnahme)
        {
            throw new ArgumentException("A Wirtschaftsgut cannot leave before it was put into operation.", nameof(ausscheiden));
        }

        var first = Max(inbetriebnahme, new DateOnly(jahr, 1, 1));
        var last = Min(ausscheiden ?? DateOnly.MaxValue, new DateOnly(jahr, 12, 31));
        if (last < first)
        {
            return AbschreibungAnteil.Keiner;
        }

        // In use for more than six months: still in use on the day six months after the first day.
        return last >= first.AddMonths(6) ? AbschreibungAnteil.Ganz : AbschreibungAnteil.Halb;
    }

    /// <summary>The Abschreibung of a year from the yearly amount and the share, rounded to cents.</summary>
    public static decimal Apply(decimal jahresbetrag, AbschreibungAnteil anteil) => anteil switch
    {
        AbschreibungAnteil.Keiner => 0m,
        AbschreibungAnteil.Halb => MoneyRounding.ToCents(jahresbetrag / 2m),
        AbschreibungAnteil.Ganz => MoneyRounding.ToCents(jahresbetrag),
        _ => throw new ArgumentOutOfRangeException(nameof(anteil)),
    };

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
