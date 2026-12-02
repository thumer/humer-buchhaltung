using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>Where one line stands, without its text: for counts, filters and the start page.</summary>
internal sealed record ZeilenStand(Guid Id, Guid BankkontoId, DateOnly Buchungsdatum, BankbewegungStand Stand);

/// <summary>
/// Where the lines stand, read lean: per line only its day and state, the Buchungen its assignments name and their status.
/// The one rule for „where does a line stand now“ (<see cref="Stand"/>) is shared with <see cref="BankDaten"/>.
/// </summary>
internal static class BankStaende
{
    /// <summary>
    /// A Vorschlag confirmed in the Eingang makes a line assigned; one rejected there (gone), or assigned Buchungen that are all
    /// gone, make it open again. Otherwise the stored state.
    /// </summary>
    public static BankbewegungStand Stand(BankbewegungStand gespeichert, Guid? vorschlagId, IEnumerable<Guid> zugeordnet, Func<Guid, BuchungStatus?> status)
    {
        switch (gespeichert)
        {
            case BankbewegungStand.ImEingang when vorschlagId is { } vorschlag:
                return status(vorschlag) switch
                {
                    null => BankbewegungStand.Offen,
                    BuchungStatus.Vorschlag => BankbewegungStand.ImEingang,
                    _ => BankbewegungStand.Zugeordnet,
                };
            case BankbewegungStand.Zugeordnet:
                return zugeordnet.Any(id => status(id) is not null) ? BankbewegungStand.Zugeordnet : BankbewegungStand.Offen;
            default:
                return gespeichert;
        }
    }

    /// <summary>Every line of <paramref name="bankkontoId"/> (every account without it) with where it stands now, newest first.</summary>
    public static async Task<List<ZeilenStand>> LesenAsync(AppDbContext context, Guid? bankkontoId, CancellationToken cancellationToken)
    {
        var zeilenAbfrage = context.Set<Bankbewegung>().AsNoTracking();
        if (bankkontoId is { } konto)
        {
            zeilenAbfrage = zeilenAbfrage.Where(zeile => zeile.BankkontoId == konto);
        }

        var zeilen = await zeilenAbfrage
            .OrderByDescending(zeile => zeile.Buchungsdatum).ThenByDescending(zeile => zeile.Id)
            .Select(zeile => new { zeile.Id, zeile.BankkontoId, zeile.Buchungsdatum, zeile.Stand, zeile.VorschlagBuchungId })
            .ToListAsync(cancellationToken);

        // Only lines stored as cleared by a Buchung can have lost it.
        var zuordnungen = await context.Set<Bankzuordnung>().AsNoTracking()
            .Join(zeilenAbfrage.Where(zeile => zeile.Stand == BankbewegungStand.Zugeordnet), zuordnung => zuordnung.BankbewegungId, zeile => zeile.Id, (zuordnung, _) => new { zuordnung.BankbewegungId, zuordnung.BuchungId })
            .ToListAsync(cancellationToken);
        var genannt = zuordnungen.Select(zuordnung => zuordnung.BuchungId)
            .Concat(zeilen.Where(zeile => zeile.Stand == BankbewegungStand.ImEingang && zeile.VorschlagBuchungId is not null).Select(zeile => zeile.VorschlagBuchungId!.Value))
            .Distinct()
            .ToList();
        var status = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => genannt.Contains(buchung.Id))
            .Select(buchung => new { buchung.Id, buchung.Status })
            .ToDictionaryAsync(buchung => buchung.Id, buchung => buchung.Status, cancellationToken);
        var jeZeile = zuordnungen.ToLookup(zuordnung => zuordnung.BankbewegungId, zuordnung => zuordnung.BuchungId);
        return
        [
            .. zeilen.Select(zeile => new ZeilenStand(
                zeile.Id,
                zeile.BankkontoId,
                zeile.Buchungsdatum,
                Stand(zeile.Stand, zeile.VorschlagBuchungId, jeZeile[zeile.Id], id => status.TryGetValue(id, out var gefunden) ? gefunden : null))),
        ];
    }

    public static bool Geklaert(BankbewegungStand stand) => stand is BankbewegungStand.Zugeordnet or BankbewegungStand.KeinGeschaeftsfall;
}
