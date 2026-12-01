using System.Globalization;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>A period in which a Vorlage expects one Buchung: a month, a quarter or a year.</summary>
public sealed record Erwartungszeitraum
{
    private static readonly string[] Monatsnamen =
        ["Jänner", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    private Erwartungszeitraum(Rhythmus rhythmus, int jahr, int nummer, DateOnly von, DateOnly bis)
    {
        Rhythmus = rhythmus;
        Jahr = jahr;
        Nummer = nummer;
        Von = von;
        Bis = bis;
    }

    public Rhythmus Rhythmus { get; }

    public int Jahr { get; }

    /// <summary>1 to 12 for a month, 1 to 4 for a quarter, 1 for a year.</summary>
    public int Nummer { get; }

    public DateOnly Von { get; }

    public DateOnly Bis { get; }

    /// <summary>„Oktober 2026“, „3. Quartal 2026“ or „2026“, as shown to people.</summary>
    public string Bezeichnung => Rhythmus switch
    {
        Rhythmus.Monatlich => string.Create(CultureInfo.InvariantCulture, $"{Monatsnamen[Nummer - 1]} {Jahr}"),
        Rhythmus.Quartal => string.Create(CultureInfo.InvariantCulture, $"{Nummer}. Quartal {Jahr}"),
        _ => Jahr.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>All periods of <paramref name="rhythmus"/> in <paramref name="jahr"/>, in order.</summary>
    public static IReadOnlyList<Erwartungszeitraum> OfJahr(Rhythmus rhythmus, int jahr)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jahr, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jahr, 2100);
        return rhythmus switch
        {
            Rhythmus.Monatlich => [.. Enumerable.Range(1, 12).Select(month => Months(jahr, month, month, rhythmus, month))],
            Rhythmus.Quartal => [.. Enumerable.Range(1, 4).Select(quarter => Months(jahr, (quarter * 3) - 2, quarter * 3, rhythmus, quarter))],
            Rhythmus.Jaehrlich => [Months(jahr, 1, 12, rhythmus, 1)],
            _ => throw new ArgumentOutOfRangeException(nameof(rhythmus), rhythmus, "Unknown Rhythmus."),
        };
    }

    public bool Contains(DateOnly day) => day >= Von && day <= Bis;

    private static Erwartungszeitraum Months(int jahr, int firstMonth, int lastMonth, Rhythmus rhythmus, int nummer) =>
        new(rhythmus, jahr, nummer, new DateOnly(jahr, firstMonth, 1), new DateOnly(jahr, lastMonth, DateTime.DaysInMonth(jahr, lastMonth)));
}

/// <summary>
/// What the comparison needs to know of a Buchung that counts: neither a Storno nor cancelled by one.
/// A Vorschlag counts as well; it waits in the Eingang and must not be entered a second time.
/// </summary>
/// <param name="GeschaeftspartnerId">The partner of the Buchung.</param>
/// <param name="TechnischeAnlageId">The Anlage of the Buchung, if any.</param>
/// <param name="KategorieIds">The Kategorien of its Positionen.</param>
/// <param name="Stichtag">The day that places it in a period; see <see cref="VorlagenAbgleich.Stichtag"/>.</param>
public sealed record VorhandeneBuchung(Guid GeschaeftspartnerId, Guid? TechnischeAnlageId, IReadOnlyCollection<Guid> KategorieIds, DateOnly Stichtag);

/// <summary>A period for which a Vorlage expects a Buchung and none is there.</summary>
public sealed record FehlendeBuchung(Vorlage Vorlage, Erwartungszeitraum Zeitraum);

/// <summary>How many Buchungen the Vorlagen expect within a range of days and how many of them are there.</summary>
/// <param name="Erwartet">Periods of active Vorlagen lying entirely within the range, also those still running.</param>
/// <param name="Da">Of those, the periods a Buchung covers.</param>
public sealed record VorlagenStand(int Erwartet, int Da);

/// <summary>
/// Which of the Buchungen the Vorlagen expect are missing. The rule of the prototype that the main
/// user accepted, without the Eingang (a Vorschlag is a Buchung now and is passed in like any other).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An active Vorlage expects one Buchung per period of its <see cref="Vorlage.Rhythmus"/>, from the
/// period that contains <see cref="Vorlage.ErwartetAb"/> on. An inactive one expects nothing.</item>
/// <item>A period is covered by a Buchung with the partner of the Vorlage, a Position with its Kategorie,
/// the same Anlage when the Vorlage names one (two Anlagen with the same buyer and Kategorie each get
/// their own credit note), and a <see cref="Stichtag"/> inside the period.</item>
/// <item>A period counts as missing only <see cref="KarenzTage"/> days after its end: bills and credit notes
/// arrive late.</item>
/// </list>
/// </remarks>
public static class VorlagenAbgleich
{
    /// <summary>Days after the end of a period before an expected Buchung counts as missing.</summary>
    public const int KarenzTage = 20;

    /// <summary>
    /// The day that places a Buchung in a period of a Vorlage: the Leistungsdatum, or the Belegdatum when
    /// there is none. The question is which month's or quarter's bill this is, and that is the service it
    /// was for, whatever the Versteuerungsart: the credit note for October paid in November covers October,
    /// also under Istbesteuerung, where its Umsatzsteuer counts in November. A Buchung entered from a missing
    /// period gets the last day of the period as Leistungsdatum and so covers exactly that period.
    /// </summary>
    public static DateOnly Stichtag(DateOnly belegdatum, DateOnly? leistungsdatum) => leistungsdatum ?? belegdatum;

    /// <summary>Whether the Buchung is one the Vorlage expects, regardless of its period.</summary>
    public static bool Passt(Vorlage vorlage, VorhandeneBuchung buchung)
    {
        ArgumentNullException.ThrowIfNull(vorlage);
        ArgumentNullException.ThrowIfNull(buchung);
        return buchung.GeschaeftspartnerId == vorlage.GeschaeftspartnerId
            && (vorlage.TechnischeAnlageId is null || buchung.TechnischeAnlageId == vorlage.TechnischeAnlageId)
            && buchung.KategorieIds.Contains(vorlage.KategorieId);
    }

    /// <summary>The periods of <paramref name="jahr"/> in which the Vorlage expects a Buchung, also those still running.</summary>
    public static IReadOnlyList<Erwartungszeitraum> Erwartet(Vorlage vorlage, int jahr)
    {
        ArgumentNullException.ThrowIfNull(vorlage);
        return vorlage.IsActive
            ? [.. Erwartungszeitraum.OfJahr(vorlage.Rhythmus, jahr).Where(zeitraum => zeitraum.Bis >= vorlage.ErwartetAb)]
            : [];
    }

    /// <summary>
    /// The periods of <paramref name="jahr"/> that ended at least <see cref="KarenzTage"/> days before
    /// <paramref name="heute"/> and for which a Vorlage expects a Buchung that is not there. Ordered by
    /// period, then by the Vorlage's name.
    /// </summary>
    public static IReadOnlyList<FehlendeBuchung> Fehlende(IEnumerable<Vorlage> vorlagen, IEnumerable<VorhandeneBuchung> buchungen, int jahr, DateOnly heute)
    {
        ArgumentNullException.ThrowIfNull(vorlagen);
        ArgumentNullException.ThrowIfNull(buchungen);
        var vorhanden = buchungen.ToList();
        return
        [
            .. vorlagen
                .SelectMany(vorlage => Erwartet(vorlage, jahr)
                    .Where(zeitraum => zeitraum.Bis.AddDays(KarenzTage) <= heute)
                    .Where(zeitraum => !vorhanden.Any(buchung => Passt(vorlage, buchung) && zeitraum.Contains(buchung.Stichtag)))
                    .Select(zeitraum => new FehlendeBuchung(vorlage, zeitraum)))
                .OrderBy(fehlend => fehlend.Zeitraum.Von)
                .ThenBy(fehlend => fehlend.Vorlage.Bezeichnung, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(fehlend => fehlend.Vorlage.Id),
        ];
    }

    /// <summary>
    /// What the Vorlagen expect between <paramref name="von"/> and <paramref name="bis"/> (for example the
    /// running Voranmeldungszeitraum) and how much of it is there: every period of an active Vorlage that
    /// lies entirely within the range counts, also one still running and without grace period, because
    /// the question is how far the range has come. A quarterly Vorlage does not count in a single month.
    /// </summary>
    public static VorlagenStand Stand(IEnumerable<Vorlage> vorlagen, IEnumerable<VorhandeneBuchung> buchungen, DateOnly von, DateOnly bis)
    {
        ArgumentNullException.ThrowIfNull(vorlagen);
        ArgumentNullException.ThrowIfNull(buchungen);
        var vorhanden = buchungen.ToList();
        var erwartet = vorlagen
            .SelectMany(vorlage => Enumerable.Range(von.Year, bis.Year - von.Year + 1)
                .SelectMany(jahr => Erwartet(vorlage, jahr))
                .Where(zeitraum => zeitraum.Von >= von && zeitraum.Bis <= bis)
                .Select(zeitraum => (Vorlage: vorlage, Zeitraum: zeitraum)))
            .ToList();
        var da = erwartet.Count(entry => vorhanden.Any(buchung => Passt(entry.Vorlage, buchung) && entry.Zeitraum.Contains(buchung.Stichtag)));
        return new VorlagenStand(erwartet.Count, da);
    }
}
