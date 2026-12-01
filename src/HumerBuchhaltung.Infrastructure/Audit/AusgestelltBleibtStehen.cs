using HumerBuchhaltung.Domain.Rechnungen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// An issued invoice stays as it was issued (requirement H-02, in the spirit of „Gemeldetes bleibt stehen“), also for code
/// that goes around <see cref="Rechnung"/>: no save deletes it, changes a field of it other than the payment, the last
/// reminder and the mark „storniert“, or adds, changes or deletes one of its lines. Only a draft changes freely. The one
/// exception: a taken-over invoice may be deleted as a whole with its lines (withdrawn after a mistake; the change log keeps it).
/// </summary>
internal static class AusgestelltBleibtStehen
{
    /// <summary>What may change on an issued invoice: the payment, the reminder, the status that goes with them.</summary>
    private static readonly HashSet<string> NachDerAusstellung =
    [
        nameof(Rechnung.Status),
        nameof(Rechnung.BezahltAm),
        nameof(Rechnung.Zahlungsweg),
        nameof(Rechnung.LetzteErinnerungAm),
        nameof(Rechnung.Version),
    ];

    public static async Task EnsureAsync(DbContext context, IReadOnlyList<EntityEntry> changed, CancellationToken cancellationToken)
    {
        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case Rechnung when entry.State != EntityState.Added && OriginalStatus(entry) != RechnungStatus.Entwurf:
                    // The one way an issued invoice goes: a taken-over one withdrawn as a whole (its number was never given here).
                    var zurueckgenommen = entry.State == EntityState.Deleted && Uebernommen(entry);
                    var erlaubt = zurueckgenommen || entry.State == EntityState.Modified
                        && (RechnungStatus)entry.Property(nameof(Rechnung.Status)).CurrentValue! != RechnungStatus.Entwurf
                        && entry.Properties.Where(property => property.IsModified).All(property => NachDerAusstellung.Contains(property.Metadata.Name));
                    if (!erlaubt)
                    {
                        throw new InvalidOperationException("An issued invoice is never changed or deleted; a correction is a Stornorechnung of its own.");
                    }

                    break;

                case RechnungPosition position:
                    if (await ParentIssuedAsync(context, position.RechnungId, cancellationToken))
                    {
                        throw new InvalidOperationException("The lines of an issued invoice are never changed; a correction is a Stornorechnung of its own.");
                    }

                    break;
            }
        }
    }

    private static RechnungStatus OriginalStatus(EntityEntry entry) => (RechnungStatus)entry.Property(nameof(Rechnung.Status)).OriginalValue!;

    private static bool Uebernommen(EntityEntry entry) => (bool)entry.Property(nameof(Rechnung.Uebernommen)).OriginalValue!;

    /// <summary>Whether the invoice of a line was issued before this save; one being added now takes its lines along.</summary>
    private static async Task<bool> ParentIssuedAsync(DbContext context, Guid rechnungId, CancellationToken cancellationToken)
    {
        var parent = context.ChangeTracker.Entries<Rechnung>().FirstOrDefault(candidate => candidate.Entity.Id == rechnungId);
        if (parent is not null)
        {
            return parent.State != EntityState.Added
                && OriginalStatus(parent) != RechnungStatus.Entwurf
                && !(parent.State == EntityState.Deleted && Uebernommen(parent));
        }

        var status = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => rechnung.Id == rechnungId)
            .Select(rechnung => (RechnungStatus?)rechnung.Status)
            .FirstOrDefaultAsync(cancellationToken);
        return status is not null and not RechnungStatus.Entwurf;
    }
}
