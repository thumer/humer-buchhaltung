using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// What the Buchungen and the UVA read the same way: the periods of the open Mandant, the
/// Buchungen that may fall into a range of days, and today in Austria.
/// </summary>
internal static class BuchungenQuery
{
    /// <summary>The Steuerprofile and UVA reports of the open Mandant, which decide every period.</summary>
    public static async Task<BuchungPerioden> PeriodenAsync(AppDbContext context, CancellationToken cancellationToken) =>
        new(
            await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken),
            await context.Set<UvaMeldung>().AsNoTracking().ToListAsync(cancellationToken));

    /// <summary>
    /// A coarse filter in the database for Buchungen whose Stichtag may fall between
    /// <paramref name="from"/> and <paramref name="to"/>; the exact one is <see cref="BuchungPerioden.Stichtag(Buchung)"/>.
    /// The day that decides is one of the three dates or, under Sollbesteuerung, at most the end
    /// of the month after the service, so a Leistungsdatum up to a month earlier is taken too.
    /// Also unpaid ones dated in the range, which belong to no period yet, and Ausgaben whose Vorsteuer is caught up in
    /// a period starting in the range.
    /// </summary>
    public static IQueryable<Buchung> Kandidaten(IQueryable<Buchung> buchungen, DateOnly from, DateOnly to)
    {
        var leistungFrom = from.AddMonths(-1);
        return buchungen.Where(buchung =>
            (buchung.Belegdatum >= from && buchung.Belegdatum <= to)
            || (buchung.Zahlungsdatum >= from && buchung.Zahlungsdatum <= to)
            || (buchung.Leistungsdatum >= leistungFrom && buchung.Leistungsdatum <= to)
            || (buchung.VorsteuerNachgeholtAb >= from && buchung.VorsteuerNachgeholtAb <= to));
    }

    /// <summary>
    /// The first day the books cover in the UVA (<see cref="BuchungPerioden.GefuehrtAb"/>), looking at the confirmed
    /// Buchungen that may count up to <paramref name="bis"/>. A Buchung's period is never before the earliest of its dates, so
    /// the Buchungen are read in the order of that date, a few at a time, only until no later one can be earlier: usually one
    /// small query, never the whole history.
    /// </summary>
    public static async Task<DateOnly?> GefuehrtAbAsync(AppDbContext context, BuchungPerioden perioden, DateOnly bis, CancellationToken cancellationToken)
    {
        const int Schritt = 20;
        DateOnly? frueheste = perioden.GefuehrtAb([]);
        var reihe = context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .Select(buchung => new
            {
                buchung.Id,
                Frueh = buchung.Leistungsdatum != null && buchung.Leistungsdatum < buchung.Belegdatum
                    ? (buchung.Zahlungsdatum != null && buchung.Zahlungsdatum < buchung.Leistungsdatum ? buchung.Zahlungsdatum.Value : buchung.Leistungsdatum.Value)
                    : (buchung.Zahlungsdatum != null && buchung.Zahlungsdatum < buchung.Belegdatum ? buchung.Zahlungsdatum.Value : buchung.Belegdatum),
            })
            .Where(entry => entry.Frueh <= bis)
            .OrderBy(entry => entry.Frueh)
            .ThenBy(entry => entry.Id);

        for (var gelesen = 0; ; gelesen += Schritt)
        {
            var schritt = await reihe.Skip(gelesen).Take(Schritt).ToListAsync(cancellationToken);
            if (schritt.Count == 0 || (frueheste is { } bisher && schritt[0].Frueh >= bisher))
            {
                return frueheste;
            }

            var ids = schritt.Select(entry => entry.Id).ToList();
            var buchungen = await context.Set<Buchung>().AsNoTracking().Where(buchung => ids.Contains(buchung.Id)).ToListAsync(cancellationToken);

            // A Buchung outside the UVA (no Kennzahl) does not make a period one of these books.
            var stichtage = buchungen.Select(perioden.Stichtag).Where(stichtag => !stichtag.OhneUva).ToList();
            var tag = perioden.GefuehrtAb(stichtage);
            frueheste = (frueheste, tag) switch
            {
                ({ } a, { } b) => a < b ? a : b,
                (null, var b) => b,
                (var a, null) => a,
            };
        }
    }

    /// <summary>
    /// The years that are closed, the one notion for Buchungen, the Einnahmen-Ausgaben-Rechnung and the Anlagen: a Buchung
    /// of the year is festgeschrieben with the annual declaration. A Buchung belongs to the year it counts in for the
    /// Einnahmen-Ausgaben-Rechnung: the year it is consciously assigned to (<see cref="Buchung.EaJahr"/>), else the year of
    /// its payment, else of its Belegdatum – so a January payment assigned to the old year closes the old year, not the new.
    /// Until closing a year is an explicit record of its own (S1-14), this is derived; nothing of such a year changes any more.
    /// </summary>
    public static async Task<IReadOnlySet<int>> AbgeschlosseneJahreAsync(AppDbContext context, CancellationToken cancellationToken)
    {
        var jahre = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status == BuchungStatus.Festgeschrieben)
            .Select(buchung => buchung.EaJahr ?? (buchung.Zahlungsdatum ?? buchung.Belegdatum).Year)
            .Distinct()
            .ToListAsync(cancellationToken);
        return jahre.ToHashSet();
    }

    /// <summary>Today in Austria, where the books are kept.</summary>
    public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(InAustria(time.GetUtcNow()).DateTime);

    /// <summary>A moment as the clock in Austria shows it.</summary>
    public static DateTimeOffset InAustria(DateTimeOffset moment)
    {
        try
        {
            return TimeZoneInfo.ConvertTime(moment, TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna"));
        }
        catch (TimeZoneNotFoundException)
        {
            return moment.ToUniversalTime();
        }
    }
}
