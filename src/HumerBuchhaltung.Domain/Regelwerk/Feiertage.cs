namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The Austrian public holidays (gesetzliche Feiertage) and the end of a tax deadline that falls on a
/// day without business (§ 108 Abs. 3 BAO). Pure date arithmetic: the day is handed in, nothing reads a clock.
/// </summary>
/// <remarks>
/// <para>
/// <b>Public holidays</b> (Feiertagsruhegesetz 1957 together with the Arbeitsruhegesetz, as far as known): Neujahr (1.1.),
/// Heilige Drei Könige (6.1.), Ostermontag, Staatsfeiertag (1.5.), Christi Himmelfahrt (39 days after Easter Sunday),
/// Pfingstmontag (50 days after), Fronleichnam (60 days after), Mariä Himmelfahrt (15.8.), Nationalfeiertag (26.10.),
/// Allerheiligen (1.11.), Mariä Empfängnis (8.12.), Christtag (25.12.) and Stefanitag (26.12.). Easter Sunday, Pfingstsonntag
/// and the other Sundays fall on a Sunday anyway. Karfreitag has been no public holiday since 2019; 24.12. and 31.12. are
/// none either.
/// </para>
/// <para>
/// <b>End of a deadline, due date of a tax</b>: § 108 Abs. 3 BAO moves the end of a deadline, § 210 Abs. 3 BAO the
/// Fälligkeitstag of a tax (such as the UVA payment), when it falls on a Saturday, Sunday, public holiday, Karfreitag or
/// 24 December, to the next day that is none of these (wording checked in the RIS). So for this purpose Karfreitag and
/// 24.12. count like holidays although they are none; 31.12. does not.
/// </para>
/// </remarks>
public static class Feiertage
{
    /// <summary>Easter Sunday of the year (Gregorian calendar, anonymous algorithm of Meeus/Jones/Butcher).</summary>
    public static DateOnly Ostersonntag(int jahr)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jahr, 1583);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jahr, 9999);
        var a = jahr % 19;
        var b = jahr / 100;
        var c = jahr % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var monat = (h + l - (7 * m) + 114) / 31;
        var tag = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateOnly(jahr, monat, tag);
    }

    /// <summary>The public holidays of the year in order, with their names.</summary>
    public static IReadOnlyList<(DateOnly Tag, string Name)> Of(int jahr)
    {
        var ostern = Ostersonntag(jahr);
        return
        [
            .. new (DateOnly Tag, string Name)[]
            {
                (new DateOnly(jahr, 1, 1), "Neujahr"),
                (new DateOnly(jahr, 1, 6), "Heilige Drei Könige"),
                (ostern.AddDays(1), "Ostermontag"),
                (new DateOnly(jahr, 5, 1), "Staatsfeiertag"),
                (ostern.AddDays(39), "Christi Himmelfahrt"),
                (ostern.AddDays(50), "Pfingstmontag"),
                (ostern.AddDays(60), "Fronleichnam"),
                (new DateOnly(jahr, 8, 15), "Mariä Himmelfahrt"),
                (new DateOnly(jahr, 10, 26), "Nationalfeiertag"),
                (new DateOnly(jahr, 11, 1), "Allerheiligen"),
                (new DateOnly(jahr, 12, 8), "Mariä Empfängnis"),
                (new DateOnly(jahr, 12, 25), "Christtag"),
                (new DateOnly(jahr, 12, 26), "Stefanitag"),
            }.OrderBy(entry => entry.Tag),
        ];
    }

    public static bool IsGesetzlicherFeiertag(DateOnly tag) => Of(tag.Year).Any(entry => entry.Tag == tag);

    /// <summary>A day on which a deadline cannot end (§ 108 Abs. 3 BAO): weekend, public holiday, Karfreitag or 24 December.</summary>
    public static bool IsFristfrei(DateOnly tag) =>
        tag.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
        || IsGesetzlicherFeiertag(tag)
        || tag == Ostersonntag(tag.Year).AddDays(-2)
        || (tag.Month == 12 && tag.Day == 24);

    /// <summary>The last day of a deadline whose end by the calendar is <paramref name="tag"/>: that day, or the next day a deadline can end on.</summary>
    public static DateOnly Fristende(DateOnly tag)
    {
        var ende = tag;
        while (IsFristfrei(ende))
        {
            ende = ende.AddDays(1);
        }

        return ende;
    }
}
