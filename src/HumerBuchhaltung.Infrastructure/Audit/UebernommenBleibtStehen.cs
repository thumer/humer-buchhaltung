using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// What is taken over into the books stays as it was taken over, also for code that goes around
/// the services (in the spirit of „Gemeldetes bleibt stehen“): no save adds, changes or deletes a
/// trip of a year whose Fahrtenliste is taken over, changes such a transfer, or changes the
/// Eigenverbrauch of a taken-over year with its sources and invoices. Taking a transfer back is the
/// one way out, and adding the PDF annex the one step left for a taken-over Eigenverbrauch.
/// </summary>
internal static class UebernommenBleibtStehen
{
    /// <summary>What a taken-over Eigenverbrauch changes when its transfer is taken back.</summary>
    private static readonly HashSet<string> Uebernahme =
    [
        nameof(EigenverbrauchJahr.UebernommenAm),
        nameof(EigenverbrauchJahr.UebernommenVon),
        nameof(EigenverbrauchJahr.BuchungId),
        nameof(EigenverbrauchJahr.ErgebnisKwh),
        nameof(EigenverbrauchJahr.ErgebnisPreis),
        nameof(EigenverbrauchJahr.ErgebnisNetto),
        nameof(EigenverbrauchJahr.ErgebnisUmsatzsteuer),
        nameof(EigenverbrauchJahr.ErgebnisBrutto),
        nameof(EigenverbrauchJahr.Snapshot),
        nameof(EigenverbrauchJahr.AnhangDocumentId),
        nameof(EigenverbrauchJahr.Version),
    ];

    public static async Task EnsureAsync(DbContext context, IReadOnlyList<EntityEntry> changed, CancellationToken cancellationToken)
    {
        var fahrtenJahre = new HashSet<(Guid MandantId, int Jahr)>();
        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case Fahrt fahrt:
                    if (entry.State != EntityState.Added)
                    {
                        fahrtenJahre.Add((fahrt.MandantId, ((DateOnly)entry.Property(nameof(Fahrt.Datum)).OriginalValue!).Year));
                    }

                    if (entry.State != EntityState.Deleted)
                    {
                        fahrtenJahre.Add((fahrt.MandantId, fahrt.Datum.Year));
                    }

                    break;

                case FahrtenJahresuebernahme when entry.State == EntityState.Modified:
                    throw new InvalidOperationException("A transfer of the Fahrtenliste is never changed; take it back and take the year over anew.");

                case EigenverbrauchJahr when entry.State != EntityState.Added && entry.Property(nameof(EigenverbrauchJahr.UebernommenAm)).OriginalValue is not null:
                    if (entry.State == EntityState.Deleted || !IsUndoOrAnnex(entry))
                    {
                        throw new InvalidOperationException("A taken-over Eigenverbrauch is never changed or deleted; take the transfer back first.");
                    }

                    break;

                case EigenverbrauchQuelle or EigenverbrauchRechnungszeile:
                    if (await ParentTakenOverAsync(context, entry, cancellationToken))
                    {
                        throw new InvalidOperationException("The sources and invoices of a taken-over Eigenverbrauch are never changed; take the transfer back first.");
                    }

                    break;
            }
        }

        foreach (var (mandantId, jahr) in fahrtenJahre)
        {
            var taken = context.ChangeTracker.Entries<FahrtenJahresuebernahme>()
                    .Any(other => other.State == EntityState.Added && other.Entity.MandantId == mandantId && other.Entity.Jahr == jahr)
                || await context.Set<FahrtenJahresuebernahme>().AsNoTracking().AnyAsync(other => other.MandantId == mandantId && other.Jahr == jahr, cancellationToken);
            if (taken)
            {
                throw new InvalidOperationException($"The Fahrtenliste {jahr} is taken over into the books; its trips are no longer changed.");
            }
        }
    }

    /// <summary>Taking the transfer back, or storing the annex once: nothing else changes on a taken-over year.</summary>
    private static bool IsUndoOrAnnex(EntityEntry entry)
    {
        var modified = entry.Properties.Where(property => property.IsModified).Select(property => property.Metadata.Name).ToList();
        var undo = entry.Property(nameof(EigenverbrauchJahr.UebernommenAm)).CurrentValue is null && modified.All(Uebernahme.Contains);
        var annex = entry.Property(nameof(EigenverbrauchJahr.AnhangDocumentId)).OriginalValue is null
            && modified.All(name => name is nameof(EigenverbrauchJahr.AnhangDocumentId) or nameof(EigenverbrauchJahr.Version));
        return undo || annex;
    }

    private static async Task<bool> ParentTakenOverAsync(DbContext context, EntityEntry entry, CancellationToken cancellationToken)
    {
        var property = entry.Property(nameof(EigenverbrauchQuelle.EigenverbrauchJahrId));
        var jahrId = (Guid)(entry.State == EntityState.Added ? property.CurrentValue! : property.OriginalValue!);
        var parent = context.ChangeTracker.Entries<EigenverbrauchJahr>().FirstOrDefault(candidate => candidate.Entity.Id == jahrId);
        if (parent is not null)
        {
            return parent.State != EntityState.Added && parent.Property(nameof(EigenverbrauchJahr.UebernommenAm)).OriginalValue is not null;
        }

        return await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .AnyAsync(jahr => jahr.Id == jahrId && jahr.UebernommenAm != null, cancellationToken);
    }
}
