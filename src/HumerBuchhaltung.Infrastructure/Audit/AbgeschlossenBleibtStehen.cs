using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Jahresabschluss;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// What belongs to a closed year stays as it is (S1-14), also for code that goes around the services, in the spirit of
/// „Gemeldetes bleibt stehen“: no save changes or deletes the record of a closing; no save adds, changes or deletes a
/// confirmed Buchung whose year in the Einnahmen-Ausgaben-Rechnung is closed (before or after the change) – the one step
/// left is festschreiben itself; no trip, transfer of the Fahrtenliste or Eigenverbrauch of a closed year changes; and the
/// Beleg of a festgeschriebene Buchung neither leaves it nor goes. The services refuse all of this first with a sentence;
/// this only makes sure nothing slips through. The UVA year of a Buchung is the services' business (it needs the periods).
/// </summary>
internal static class AbgeschlossenBleibtStehen
{
    public static async Task EnsureAsync(DbContext context, IReadOnlyList<EntityEntry> changed, CancellationToken cancellationToken)
    {
        var betroffen = new List<(Guid MandantId, int Jahr, string Was)>();
        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case AbgeschlossenesJahr when entry.State != EntityState.Added:
                    throw new InvalidOperationException("A closed year is never changed or deleted; there is no reopening.");

                case Buchung buchung when !NurVorschlag(entry) && !IsFestschreiben(entry):
                    foreach (var jahr in EaJahre(entry))
                    {
                        betroffen.Add((buchung.MandantId, jahr, "Buchung"));
                    }

                    break;

                case Fahrt fahrt:
                    foreach (var jahr in Jahre(entry, nameof(Fahrt.Datum), value => ((DateOnly)value).Year))
                    {
                        betroffen.Add((fahrt.MandantId, jahr, "trip"));
                    }

                    break;

                case FahrtenJahresuebernahme uebernahme:
                    betroffen.Add((uebernahme.MandantId, uebernahme.Jahr, "transfer of the Fahrtenliste"));
                    break;

                case EigenverbrauchJahr eigenverbrauch:
                    betroffen.Add((eigenverbrauch.MandantId, eigenverbrauch.Jahr, "Eigenverbrauch"));
                    break;

                case Beleg beleg when entry.State != EntityState.Added && entry.Property(nameof(Beleg.BuchungId)).OriginalValue is Guid buchungId
                    && (entry.State == EntityState.Deleted || !Equals(entry.Property(nameof(Beleg.BuchungId)).CurrentValue, buchungId)):
                    if (await FestgeschriebenAsync(context, buchungId, cancellationToken))
                    {
                        throw new InvalidOperationException($"The Beleg {beleg.Id} proves a festgeschriebene Buchung; it stays with it.");
                    }

                    break;
            }
        }

        foreach (var gruppe in betroffen.GroupBy(entry => entry.MandantId))
        {
            var abgeschlossen = await AbgeschlosseneJahreAsync(context, gruppe.Key, cancellationToken);
            if (gruppe.FirstOrDefault(entry => abgeschlossen.Contains(entry.Jahr)) is { Was: { } was } treffer)
            {
                throw new InvalidOperationException($"The year {treffer.Jahr} is closed; a {was} of it is never added, changed or deleted.");
            }
        }
    }

    /// <summary>A Vorschlag counts nowhere: it may come, change and go also with a date in a closed year (confirming it is refused).</summary>
    private static bool NurVorschlag(EntityEntry entry)
    {
        var vorher = entry.State == EntityState.Added ? BuchungStatus.Vorschlag : (BuchungStatus)entry.Property(nameof(Buchung.Status)).OriginalValue!;
        var nachher = entry.State == EntityState.Deleted ? BuchungStatus.Vorschlag : (BuchungStatus)entry.Property(nameof(Buchung.Status)).CurrentValue!;
        return vorher == BuchungStatus.Vorschlag && nachher == BuchungStatus.Vorschlag;
    }

    /// <summary>Festschreiben with the closing: the status and nothing else.</summary>
    private static bool IsFestschreiben(EntityEntry entry) =>
        entry.State == EntityState.Modified
        && (BuchungStatus)entry.Property(nameof(Buchung.Status)).CurrentValue! == BuchungStatus.Festgeschrieben
        && entry.Properties.Where(property => property.IsModified).All(property => property.Metadata.Name is nameof(Buchung.Status) or nameof(Buchung.Version));

    /// <summary>The year in the Einnahmen-Ausgaben-Rechnung before and after the change, as far as the Buchung is paid.</summary>
    private static IEnumerable<int> EaJahre(EntityEntry entry)
    {
        if (entry.State != EntityState.Added
            && AbgeschlossenesJahr.EaJahrVon((int?)entry.Property(nameof(Buchung.EaJahr)).OriginalValue, (DateOnly?)entry.Property(nameof(Buchung.Zahlungsdatum)).OriginalValue) is { } vorher)
        {
            yield return vorher;
        }

        if (entry.State != EntityState.Deleted
            && AbgeschlossenesJahr.EaJahrVon((int?)entry.Property(nameof(Buchung.EaJahr)).CurrentValue, (DateOnly?)entry.Property(nameof(Buchung.Zahlungsdatum)).CurrentValue) is { } nachher)
        {
            yield return nachher;
        }
    }

    private static IEnumerable<int> Jahre(EntityEntry entry, string property, Func<object, int> jahr)
    {
        if (entry.State != EntityState.Added)
        {
            yield return jahr(entry.Property(property).OriginalValue!);
        }

        if (entry.State != EntityState.Deleted)
        {
            yield return jahr(entry.Property(property).CurrentValue!);
        }
    }

    /// <summary>The closed years of the Mandant: stored, and those being closed in this very save.</summary>
    private static async Task<HashSet<int>> AbgeschlosseneJahreAsync(DbContext context, Guid mandantId, CancellationToken cancellationToken)
    {
        var jahre = await context.Set<AbgeschlossenesJahr>().AsNoTracking()
            .Where(abschluss => abschluss.MandantId == mandantId)
            .Select(abschluss => abschluss.Jahr)
            .ToListAsync(cancellationToken);
        jahre.AddRange(context.ChangeTracker.Entries<AbgeschlossenesJahr>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.MandantId == mandantId)
            .Select(entry => entry.Entity.Jahr));
        return [.. jahre];
    }

    private static async Task<bool> FestgeschriebenAsync(DbContext context, Guid buchungId, CancellationToken cancellationToken)
    {
        var tracked = context.ChangeTracker.Entries<Buchung>().FirstOrDefault(entry => entry.Entity.Id == buchungId);
        if (tracked is not null)
        {
            return tracked.State != EntityState.Added && (BuchungStatus)tracked.Property(nameof(Buchung.Status)).OriginalValue! == BuchungStatus.Festgeschrieben;
        }

        return await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .AnyAsync(buchung => buchung.Id == buchungId && buchung.Status == BuchungStatus.Festgeschrieben, cancellationToken);
    }
}
