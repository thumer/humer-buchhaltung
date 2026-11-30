using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// A month or quarter for which a Umsatzsteuervoranmeldung is due (§ 21 UStG). Quarterly when the
/// turnover of the previous year did not exceed 100.000 euro, otherwise monthly; which one applies
/// is stated in the Steuerprofil (<see cref="UvaZeitraum"/>).
/// </summary>
public sealed record Voranmeldungszeitraum
{
    private static readonly string[] Monatsnamen =
        ["Jänner", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    private Voranmeldungszeitraum(int jahr, UvaZeitraum art, int nummer)
    {
        Jahr = jahr;
        Art = art;
        Nummer = nummer;
        var firstMonth = art == UvaZeitraum.Quartal ? ((nummer - 1) * 3) + 1 : nummer;
        var lastMonth = art == UvaZeitraum.Quartal ? firstMonth + 2 : firstMonth;
        Von = new DateOnly(jahr, firstMonth, 1);
        Bis = new DateOnly(jahr, lastMonth, DateTime.DaysInMonth(jahr, lastMonth));
    }

    public int Jahr { get; }

    /// <summary>Monat or Quartal.</summary>
    public UvaZeitraum Art { get; }

    /// <summary>1 to 12 for a month, 1 to 4 for a quarter.</summary>
    public int Nummer { get; }

    /// <summary>First day of the period.</summary>
    public DateOnly Von { get; }

    /// <summary>Last day of the period.</summary>
    public DateOnly Bis { get; }

    /// <summary>
    /// The Fälligkeitstag: the 15th of the second month after the period (§ 21 Abs. 1 UStG), Q1 → 15.05.,
    /// Q4 → 15.02. of the next year. When that day is a Saturday, Sunday, public holiday, Karfreitag or 24 December,
    /// the next day that is none of these: § 210 Abs. 3 BAO for the Fälligkeitstag of a tax, which names the same days as
    /// § 108 Abs. 3 BAO for the end of a deadline (<see cref="Feiertage.Fristende"/>).
    /// </summary>
    public DateOnly Faelligkeit => Feiertage.Fristende(FaelligkeitLautKalender);

    /// <summary>The 15th of the second month after the period, before moving it past a weekend or holiday.</summary>
    public DateOnly FaelligkeitLautKalender
    {
        get
        {
            var secondMonthAfter = Bis.AddDays(1).AddMonths(1);
            return new DateOnly(secondMonthAfter.Year, secondMonthAfter.Month, 15);
        }
    }

    /// <summary>
    /// The first day the period can be marked as reported: the day after it ended. Reporting earlier would lock the
    /// period while Buchungen may still fall into it.
    /// </summary>
    public DateOnly MeldbarAb => Bis.AddDays(1);

    /// <summary>Whether the period can be marked as reported on <paramref name="heute"/>, today in Austria as handed in.</summary>
    public bool IstMeldbar(DateOnly heute) => heute >= MeldbarAb;

    /// <summary>„4. Quartal 2026“ or „Jänner 2026“.</summary>
    public string Label => Art == UvaZeitraum.Quartal
        ? string.Create(CultureInfo.InvariantCulture, $"{Nummer}. Quartal {Jahr}")
        : string.Create(CultureInfo.InvariantCulture, $"{Monatsnamen[Nummer - 1]} {Jahr}");

    /// <summary>„2026-Q4“ or „2026-01“: stable and sortable.</summary>
    public string Kennung => Art == UvaZeitraum.Quartal
        ? string.Create(CultureInfo.InvariantCulture, $"{Jahr}-Q{Nummer}")
        : string.Create(CultureInfo.InvariantCulture, $"{Jahr}-{Nummer:D2}");

    public static Voranmeldungszeitraum Create(int jahr, UvaZeitraum art, int nummer)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jahr, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jahr, 2100);
        CheckArt(art);
        ArgumentOutOfRangeException.ThrowIfLessThan(nummer, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(nummer, art == UvaZeitraum.Quartal ? 4 : 12);
        return new Voranmeldungszeitraum(jahr, art, nummer);
    }

    /// <summary>The period of <paramref name="art"/> a day falls into, for example the Stichtag of a position.</summary>
    public static Voranmeldungszeitraum Containing(DateOnly day, UvaZeitraum art)
    {
        CheckArt(art);
        var nummer = art == UvaZeitraum.Quartal ? ((day.Month - 1) / 3) + 1 : day.Month;
        return Create(day.Year, art, nummer);
    }

    /// <summary>All periods of a year in order.</summary>
    public static IReadOnlyList<Voranmeldungszeitraum> OfJahr(int jahr, UvaZeitraum art)
    {
        CheckArt(art);
        var count = art == UvaZeitraum.Quartal ? 4 : 12;
        return [.. Enumerable.Range(1, count).Select(nummer => Create(jahr, art, nummer))];
    }

    /// <summary>Reads a <see cref="Kennung"/> („2026-Q4“, „2026-01“); false for anything else.</summary>
    public static bool TryParse(string? kennung, [NotNullWhen(true)] out Voranmeldungszeitraum? zeitraum)
    {
        zeitraum = null;
        if (kennung is not { Length: 7 } || kennung[4] != '-'
            || !int.TryParse(kennung.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var jahr)
            || jahr is < 2000 or > 2100)
        {
            return false;
        }

        if (kennung[5] == 'Q')
        {
            if (kennung[6] is < '1' or > '4')
            {
                return false;
            }

            zeitraum = Create(jahr, UvaZeitraum.Quartal, kennung[6] - '0');
            return true;
        }

        if (!int.TryParse(kennung.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var monat) || monat is < 1 or > 12)
        {
            return false;
        }

        zeitraum = Create(jahr, UvaZeitraum.Monat, monat);
        return true;
    }

    public bool Contains(DateOnly day) => day >= Von && day <= Bis;

    public override string ToString() => Kennung;

    private static void CheckArt(UvaZeitraum art)
    {
        if (art is not (UvaZeitraum.Monat or UvaZeitraum.Quartal))
        {
            throw new ArgumentOutOfRangeException(nameof(art), art, "Only a Mandant with monthly or quarterly UVA has Voranmeldungszeiträume.");
        }
    }
}
