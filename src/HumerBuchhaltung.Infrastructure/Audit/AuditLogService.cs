using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Audit;

internal sealed class AuditLogService(AppDbContext context, MandantScope scope) : IAuditLogService
{
    public Task<AuditPage> ListForCurrentMandantAsync(long? before, int take, CancellationToken cancellationToken)
    {
        if (scope.CurrentMandantId is null)
        {
            throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        }

        // The context limits this query to the open Mandant by itself.
        return PageAsync(context.AuditEntries, before, take, cancellationToken);
    }

    public Task<AuditPage> ListAdministrativeAsync(long? before, int take, CancellationToken cancellationToken) =>
        PageAsync(
            context.AuditEntries.IgnoreQueryFilters().Where(entry => entry.IsAdministrative),
            before,
            take,
            cancellationToken);

    private static async Task<AuditPage> PageAsync(IQueryable<AuditEntry> entries, long? before, int take, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(take, 1, IAuditLogService.MaxPageSize);
        if (before is { } limit)
        {
            entries = entries.Where(entry => entry.Id < limit);
        }

        // One more than asked for tells whether there is a next page.
        var rows = await entries.AsNoTracking()
            .OrderByDescending(entry => entry.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken);

        var page = rows.Take(size)
            .Select(entry => new AuditEntryView(
                entry.Id,
                entry.OccurredAt,
                entry.ActorKind,
                entry.ActorName,
                entry.EntityType,
                entry.EntityLabel,
                entry.Action,
                entry.Changes))
            .ToList();
        return new AuditPage(page, rows.Count > size ? page[^1].Id : null);
    }
}
