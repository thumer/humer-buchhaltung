using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// Which Buchungen carry a yearly transfer (Fahrtenliste, Eigenverbrauch). Such a Buchung must not
/// differ from the snapshot its transfer stored, so the Buchungen refuse to change or delete it; the
/// owning function takes it back together with its transfer, after removing that transfer first.
/// </summary>
internal static class Jahresuebernahmen
{
    /// <summary>The transfers of the open Mandant among <paramref name="buchungIds"/>, by Buchung.</summary>
    public static async Task<Dictionary<Guid, BuchungJahresuebernahme>> FuerBuchungenAsync(AppDbContext context, IReadOnlyCollection<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var fahrten = await context.Set<FahrtenJahresuebernahme>().AsNoTracking()
            .Where(uebernahme => ids.Contains(uebernahme.BuchungId))
            .Select(uebernahme => new { uebernahme.BuchungId, uebernahme.Jahr })
            .ToListAsync(cancellationToken);
        var eigenverbrauch = await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Where(jahr => jahr.BuchungId != null && ids.Contains(jahr.BuchungId.Value))
            .Select(jahr => new { BuchungId = jahr.BuchungId!.Value, jahr.Jahr })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, BuchungJahresuebernahme>();
        fahrten.ForEach(entry => result[entry.BuchungId] = new BuchungJahresuebernahme(JahresuebernahmeArt.Fahrtenliste, entry.Jahr));
        eigenverbrauch.ForEach(entry => result[entry.BuchungId] = new BuchungJahresuebernahme(JahresuebernahmeArt.Eigenverbrauch, entry.Jahr));
        return result;
    }

    /// <summary>
    /// The Belegnummer for the Buchung of a new transfer (<see cref="Jahresuebernahme.Belegnummer"/>): the plain one, or
    /// numbered when Buchungen of earlier, released transfers carry it already.
    /// </summary>
    public static async Task<string> BelegnummerAsync(AppDbContext context, string grundform, CancellationToken cancellationToken)
    {
        var praefix = grundform + " (";
        var vorhanden = await context.Set<Domain.Buchhaltung.Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Belegnummer == grundform || buchung.Belegnummer.StartsWith(praefix))
            .Select(buchung => buchung.Belegnummer)
            .ToListAsync(cancellationToken);
        return Jahresuebernahme.Belegnummer(grundform, vorhanden);
    }

    public static async Task<BuchungJahresuebernahme?> FuerBuchungAsync(AppDbContext context, Guid buchungId, CancellationToken cancellationToken) =>
        (await FuerBuchungenAsync(context, [buchungId], cancellationToken)).GetValueOrDefault(buchungId);
}
