using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Uebernahmen;

/// <summary>The notes a takeover row carries for its Vorschlag, for the Eingang (<see cref="Buchhaltung.VorschlagService"/>).</summary>
internal static class UebernahmeHinweise
{
    /// <summary>The notes of the rows behind <paramref name="buchungIds"/> of the open Mandant, by Buchung; Buchungen from no takeover are left out.</summary>
    public static async Task<Dictionary<Guid, IReadOnlyList<string>>> FuerBuchungenAsync(AppDbContext context, IReadOnlyCollection<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var zeilen = await context.Set<UebernahmeZeile>().AsNoTracking()
            .Where(zeile => ids.Contains(zeile.BuchungId) && zeile.Hinweise != null)
            .Select(zeile => new { zeile.BuchungId, zeile.Hinweise })
            .ToListAsync(cancellationToken);
        return zeilen
            .GroupBy(zeile => zeile.BuchungId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)[.. group.SelectMany(zeile => zeile.Hinweise!.Split('\n'))]);
    }
}
