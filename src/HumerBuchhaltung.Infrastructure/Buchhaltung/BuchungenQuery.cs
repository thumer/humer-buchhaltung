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
    /// Buchungen that may count up to <paramref name="bis"/>: a Buchung's period is never before the earliest of its dates.
    /// </summary>
    public static async Task<DateOnly?> GefuehrtAbAsync(AppDbContext context, BuchungPerioden perioden, DateOnly bis, CancellationToken cancellationToken)
    {
        var frueh = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .Where(buchung => buchung.Belegdatum <= bis || buchung.Leistungsdatum <= bis || buchung.Zahlungsdatum <= bis)
            .ToListAsync(cancellationToken);
        return perioden.GefuehrtAb(frueh.Select(perioden.Stichtag));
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
