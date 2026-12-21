using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Regelwerk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Audit;

/// <summary>
/// What belongs to a closed year stays as it is (S1-14), also for code that goes around the services and for a step saved
/// at the very moment the year is closed – the one lock on Buchungen (docs/AENDERN-STATT-STORNO.md):
/// <list type="bullet">
/// <item>the record of a closing is never changed or deleted;</item>
/// <item>no confirmed Buchung whose year in the Einnahmen-Ausgaben-Rechnung is closed (before or after the change) is added,
/// changed or deleted – the steps left are those of the reports: confirmed → gemeldet, and festschreiben;</item>
/// <item>no Wirtschaftsgut changes the depreciation of a closed year;</item>
/// <item>no trip, transfer of the Fahrtenliste or Eigenverbrauch (with its sources and invoices) of a closed year changes;</item>
/// <item>the Beleg of a Buchung locked by a closed year neither leaves it nor goes.</item>
/// </list>
/// The services refuse all of this first with a sentence; this raises <see cref="JahrAbgeschlossenException"/>, which the API
/// answers the same way. The UVA year of a Buchung is the services' business (it needs the periods).
/// </summary>
internal static class AbgeschlossenBleibtStehen
{
    /// <summary>What reporting and festschreiben change on a Buchung; nothing else of it may change in a closed year.</summary>
    private static readonly HashSet<string> Meldeschritt = [nameof(Buchung.Status), nameof(Buchung.MeldungId), nameof(Buchung.GemeldetStand), nameof(Buchung.Version)];

    public static async Task EnsureAsync(DbContext context, IReadOnlyList<EntityEntry> changed, CancellationToken cancellationToken)
    {
        var betroffen = new List<(Guid MandantId, int Jahr, string Was)>();
        var anlagen = new List<(Guid MandantId, AbschreibungInput? Vorher, AbschreibungInput? Nachher)>();
        foreach (var entry in changed)
        {
            switch (entry.Entity)
            {
                case AbgeschlossenesJahr abschluss when entry.State != EntityState.Added:
                    throw new JahrAbgeschlossenException(abschluss.Jahr, "A closed year is never changed or deleted; there is no reopening.");

                case Buchung buchung when !NurVorschlag(entry) && !IsMeldeschritt(entry):
                    betroffen.AddRange(EaJahre(entry).Select(jahr => (buchung.MandantId, jahr, "Buchung")));
                    break;

                case Wirtschaftsgut gut:
                    anlagen.Add((
                        gut.MandantId,
                        entry.State == EntityState.Added ? null : ((Wirtschaftsgut)entry.OriginalValues.ToObject()).ToAbschreibungInput(),
                        entry.State == EntityState.Deleted ? null : gut.ToAbschreibungInput()));
                    break;

                case Fahrt fahrt:
                    betroffen.AddRange(Jahre(entry, nameof(Fahrt.Datum), value => ((DateOnly)value).Year).Select(jahr => (fahrt.MandantId, jahr, "trip")));
                    break;

                case FahrtenJahresuebernahme uebernahme:
                    betroffen.Add((uebernahme.MandantId, uebernahme.Jahr, "transfer of the Fahrtenliste"));
                    break;

                case EigenverbrauchJahr eigenverbrauch:
                    betroffen.Add((eigenverbrauch.MandantId, eigenverbrauch.Jahr, "Eigenverbrauch"));
                    break;

                case EigenverbrauchQuelle or EigenverbrauchRechnungszeile:
                    if (await EigenverbrauchJahrAsync(context, entry, cancellationToken) is { } eltern)
                    {
                        betroffen.Add((eltern.MandantId, eltern.Jahr, "source or invoice of the Eigenverbrauch"));
                    }

                    break;

                case Beleg beleg when entry.State != EntityState.Added && entry.Property(nameof(Beleg.BuchungId)).OriginalValue is Guid buchungId
                    && (entry.State == EntityState.Deleted || !Equals(entry.Property(nameof(Beleg.BuchungId)).CurrentValue, buchungId)):
                    if (await GesperrteBuchungAsync(context, beleg.MandantId, buchungId, cancellationToken) is { } jahr)
                    {
                        throw new JahrAbgeschlossenException(jahr, $"The Beleg {beleg.Id} proves a Buchung of the closed year {jahr}; it stays with it.");
                    }

                    break;
            }
        }

        foreach (var gruppe in betroffen.GroupBy(entry => entry.MandantId))
        {
            var abgeschlossen = await AbgeschlosseneJahreAsync(context, gruppe.Key, cancellationToken);
            if (gruppe.FirstOrDefault(entry => abgeschlossen.Contains(entry.Jahr)) is { Was: { } was } treffer)
            {
                throw new JahrAbgeschlossenException(treffer.Jahr, $"The year {treffer.Jahr} is closed; a {was} of it is never added, changed or deleted.");
            }
        }

        foreach (var (mandantId, vorher, nachher) in anlagen)
        {
            var abgeschlossen = await AbgeschlosseneJahreAsync(context, mandantId, cancellationToken);
            var regeln = abgeschlossen.Where(Regelwerke.Exists).ToDictionary(jahr => jahr, jahr => Regelwerke.ForJahr(jahr).Abschreibung);
            if (AbgeschlosseneJahre.GeaenderteJahre(vorher, nachher, regeln).Order().FirstOrDefault() is var jahr and > 0)
            {
                throw new JahrAbgeschlossenException(jahr, $"The year {jahr} is closed; its depreciation does not change.");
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

    /// <summary>
    /// The steps of the reports and nothing else: a confirmed Buchung marked as reported with the UVA of an open period (a
    /// January payment assigned to the closed year counts in the first period of the next one), and festschreiben.
    /// </summary>
    private static bool IsMeldeschritt(EntityEntry entry) =>
        entry.State == EntityState.Modified
        && (BuchungStatus)entry.Property(nameof(Buchung.Status)).CurrentValue! is BuchungStatus.Gemeldet or BuchungStatus.Festgeschrieben
        && entry.Properties.Where(property => property.IsModified).All(property => Meldeschritt.Contains(property.Metadata.Name));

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

    /// <summary>The year of the Eigenverbrauch a source or invoice line belongs to.</summary>
    private static async Task<(Guid MandantId, int Jahr)?> EigenverbrauchJahrAsync(DbContext context, EntityEntry entry, CancellationToken cancellationToken)
    {
        var property = entry.Property(nameof(EigenverbrauchQuelle.EigenverbrauchJahrId));
        var jahrId = (Guid)(entry.State == EntityState.Added ? property.CurrentValue! : property.OriginalValue!);
        if (context.ChangeTracker.Entries<EigenverbrauchJahr>().FirstOrDefault(candidate => candidate.Entity.Id == jahrId) is { } tracked)
        {
            return (tracked.Entity.MandantId, tracked.Entity.Jahr);
        }

        var stored = await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Where(jahr => jahr.Id == jahrId)
            .Select(jahr => new { jahr.MandantId, jahr.Jahr })
            .SingleOrDefaultAsync(cancellationToken);
        return stored is null ? null : (stored.MandantId, stored.Jahr);
    }

    /// <summary>The closed year that locks the Buchung: festgeschrieben, or counting in a closed Einnahmen-Ausgaben-Rechnung.</summary>
    private static async Task<int?> GesperrteBuchungAsync(DbContext context, Guid mandantId, Guid buchungId, CancellationToken cancellationToken)
    {
        var buchung = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(candidate => candidate.Id == buchungId)
            .Select(candidate => new { candidate.Status, candidate.EaJahr, candidate.Zahlungsdatum })
            .SingleOrDefaultAsync(cancellationToken);
        if (buchung is null || buchung.Status == BuchungStatus.Vorschlag)
        {
            return null;
        }

        var abgeschlossen = await AbgeschlosseneJahreAsync(context, mandantId, cancellationToken);
        if (AbgeschlossenesJahr.EaJahrVon(buchung.EaJahr, buchung.Zahlungsdatum) is { } jahr && abgeschlossen.Contains(jahr))
        {
            return jahr;
        }

        // Festgeschrieben with the closing of a later year than the one of its payment (its UVA came later).
        return buchung.Status == BuchungStatus.Festgeschrieben && abgeschlossen.Count > 0 ? abgeschlossen.Max() : null;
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
}
