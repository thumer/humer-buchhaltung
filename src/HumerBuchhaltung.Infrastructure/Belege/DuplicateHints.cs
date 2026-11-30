using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// Existing Buchungen that may stand for the same document (requirement C-06): same partner and
/// Belegnummer, or same total and Belegdatum. Stornos and Buchungen cancelled by one are left out,
/// because booking a document anew after a Storno is right. Hints, never refusals. Asked for one
/// Buchung being typed (<see cref="BelegService"/>) or for every Vorschlag of the Eingang at once.
/// </summary>
internal static class DuplicateHints
{
    /// <summary>Per query, in the same order, the hints found within the open Mandant.</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<DuplicateHint>>> FindAsync(
        AppDbContext context,
        IReadOnlyList<DuplicateHintQuery> queries,
        CancellationToken cancellationToken)
    {
        var wanted = queries.Select(Normalize).ToList();
        var partnerIds = wanted.Where(query => query.ByNumber).Select(query => query.Partner).Distinct().ToList();
        var nummern = wanted.Where(query => query.ByNumber).Select(query => query.Belegnummer!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var daten = wanted.Where(query => query.ByAmount).Select(query => query.Datum).Distinct().ToList();
        if (partnerIds.Count == 0 && daten.Count == 0)
        {
            return [.. wanted.Select(_ => (IReadOnlyList<DuplicateHint>)[])];
        }

        var buchungen = context.Set<Buchung>().AsNoTracking();
        var found = await buchungen
            .Where(buchung => buchung.StornoVonId == null && !buchungen.Any(storno => storno.StornoVonId == buchung.Id))
            .Where(buchung => (partnerIds.Contains(buchung.GeschaeftspartnerId) && nummern.Contains(buchung.Belegnummer)) || daten.Contains(buchung.Belegdatum))
            .OrderBy(buchung => buchung.Belegdatum).ThenBy(buchung => buchung.Id)
            .ToListAsync(cancellationToken);
        var totals = found.ToDictionary(buchung => buchung.Id, buchung => buchung.Positionen.Sum(position => position.Brutto));

        return [.. wanted.Select(query => (IReadOnlyList<DuplicateHint>)[.. HintsFor(query, found, totals).Take(IBelegService.MaxListSize)])];
    }

    private static IEnumerable<DuplicateHint> HintsFor(Normalized query, IEnumerable<Buchung> found, IReadOnlyDictionary<Guid, decimal> totals)
    {
        foreach (var buchung in found)
        {
            if (buchung.Id == query.ExceptBuchungId)
            {
                continue;
            }

            var total = totals[buchung.Id];
            var reasons = new List<DuplicateHintReason>();

            // The database compares the Belegnummer without regard to case, like a person would.
            if (query.ByNumber && buchung.GeschaeftspartnerId == query.Partner && string.Equals(buchung.Belegnummer, query.Belegnummer, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add(DuplicateHintReason.SamePartnerAndBelegnummer);
            }

            if (query.ByAmount && buchung.Belegdatum == query.Datum && total == query.Brutto && (query.Art is null || query.Art == buchung.Art))
            {
                reasons.Add(DuplicateHintReason.SameAmountAndDate);
            }

            if (reasons.Count > 0)
            {
                yield return new DuplicateHint(buchung.Id, reasons, buchung.Art, buchung.Status, buchung.GeschaeftspartnerId, buchung.Belegnummer, buchung.Belegdatum, total);
            }
        }
    }

    private static Normalized Normalize(DuplicateHintQuery query)
    {
        var belegnummer = query.Belegnummer?.Trim();
        var byNumber = query.GeschaeftspartnerId is not null && !string.IsNullOrEmpty(belegnummer);
        var byAmount = query.Belegdatum is not null && query.Brutto is not null;
        return new Normalized(
            byNumber,
            byAmount,
            query.GeschaeftspartnerId.GetValueOrDefault(),
            belegnummer,
            query.Belegdatum.GetValueOrDefault(),
            query.Brutto is { } amount ? MoneyRounding.ToCents(amount) : 0m,
            query.Art,
            query.ExceptBuchungId);
    }

    private sealed record Normalized(bool ByNumber, bool ByAmount, Guid Partner, string? Belegnummer, DateOnly Datum, decimal Brutto, BuchungArt? Art, Guid? ExceptBuchungId);
}
