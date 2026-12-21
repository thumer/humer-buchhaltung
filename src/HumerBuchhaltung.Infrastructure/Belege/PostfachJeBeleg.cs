using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>The mail each Beleg was fetched with from the mailbox (<see cref="BelegInfo.Postfach"/>), read for a whole list at once.</summary>
internal static class PostfachJeBeleg
{
    /// <summary>
    /// The mail of each of <paramref name="belegIds"/>, by Beleg; a Beleg that came with no fetched mail is missing. When
    /// several mails name the same Beleg, the one it was taken over from counts, else the one fetched first. One query,
    /// within the open Mandant.
    /// </summary>
    public static async Task<Dictionary<Guid, BelegPostfach>> LesenAsync(AppDbContext context, IReadOnlyCollection<Guid> belegIds, CancellationToken cancellationToken)
    {
        if (belegIds.Count == 0)
        {
            return [];
        }

        var ids = belegIds.Distinct().ToList();
        var gefunden = await context.Set<PostfachAnhang>().AsNoTracking()
            .Where(anhang => anhang.BelegId != null && ids.Contains(anhang.BelegId.Value))
            .Join(
                context.Set<PostfachNachricht>().AsNoTracking(),
                anhang => anhang.NachrichtId,
                nachricht => nachricht.Id,
                (anhang, nachricht) => new
                {
                    BelegId = anhang.BelegId!.Value,
                    anhang.Ergebnis,
                    nachricht.Absender,
                    nachricht.Betreff,
                    nachricht.EmpfangenAm,
                    nachricht.AbgeholtAm,
                })
            .ToListAsync(cancellationToken);
        return gefunden
            .GroupBy(entry => entry.BelegId)
            .ToDictionary(
                gruppe => gruppe.Key,
                gruppe => gruppe
                    .OrderBy(entry => entry.Ergebnis == PostfachAnhangErgebnis.Uebernommen ? 0 : 1)
                    .ThenBy(entry => entry.AbgeholtAm)
                    .Select(entry => new BelegPostfach(entry.Absender, entry.Betreff, entry.EmpfangenAm))
                    .First());
    }
}
