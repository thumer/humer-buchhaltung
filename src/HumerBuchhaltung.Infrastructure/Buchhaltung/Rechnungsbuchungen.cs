using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// Which Buchungen are the Einnahme of an issued invoice or the Storno of a Stornorechnung. Such a Buchung says exactly what
/// its invoice says, so the Buchungen neither change, delete nor cancel it; the invoice records its payment and cancels it.
/// </summary>
internal static class Rechnungsbuchungen
{
    /// <summary>The invoices of the open Mandant among <paramref name="buchungIds"/>, by Buchung.</summary>
    public static async Task<Dictionary<Guid, BuchungRechnung>> FuerBuchungenAsync(AppDbContext context, IReadOnlyCollection<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rechnungen = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => rechnung.BuchungId != null && ids.Contains(rechnung.BuchungId.Value))
            .Select(rechnung => new { BuchungId = rechnung.BuchungId!.Value, rechnung.Id, rechnung.Nummer, rechnung.Art })
            .ToListAsync(cancellationToken);
        return rechnungen.ToDictionary(entry => entry.BuchungId, entry => new BuchungRechnung(entry.Id, entry.Nummer, entry.Art == RechnungArt.Stornorechnung));
    }

    public static async Task<BuchungRechnung?> FuerBuchungAsync(AppDbContext context, Guid buchungId, CancellationToken cancellationToken) =>
        (await FuerBuchungenAsync(context, [buchungId], cancellationToken)).GetValueOrDefault(buchungId);
}
