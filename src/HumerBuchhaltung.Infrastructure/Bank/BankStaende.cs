using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>Where one line stands, without its text: for counts, filters and the start page.</summary>
internal sealed record ZeilenStand(Guid Id, Guid BankkontoId, DateOnly Buchungsdatum, BankbewegungStand Stand);

/// <summary>
/// What the state of a line needs of a Buchung it names: its status, and whether it is <see cref="Aufgehoben"/> – cancelled
/// by a Storno that no bank line pays, so that the pair is gone from the books.
/// </summary>
internal readonly record struct BuchungLage(BuchungStatus Status, bool Aufgehoben);

/// <summary>
/// Where the lines stand, read lean: per line only its day and state, the Buchungen its assignments name and their status.
/// The one rule for „where does a line stand now“ (<see cref="Stand"/>) is shared with <see cref="BankDaten"/>.
/// </summary>
internal static class BankStaende
{
    /// <summary>
    /// A Vorschlag confirmed in the Eingang makes a line assigned; one rejected there (gone), or assigned Buchungen that are all
    /// gone or <see cref="BuchungLage.Aufgehoben"/>, make it ungeklärt again – decided here on every read, so that lines stored
    /// before a Storno are right without changing them. A line that still pays one standing Buchung stays assigned as a
    /// whole. Otherwise the stored state.
    /// </summary>
    public static BankbewegungStand Stand(BankbewegungStand gespeichert, Guid? vorschlagId, IEnumerable<Guid> zugeordnet, Func<Guid, BuchungLage?> lage)
    {
        switch (gespeichert)
        {
            case BankbewegungStand.ImEingang when vorschlagId is { } vorschlag:
                return lage(vorschlag) switch
                {
                    null or { Aufgehoben: true } => BankbewegungStand.Offen,
                    { Status: BuchungStatus.Vorschlag } => BankbewegungStand.ImEingang,
                    _ => BankbewegungStand.Zugeordnet,
                };
            case BankbewegungStand.Zugeordnet:
                return zugeordnet.Any(id => lage(id) is { Aufgehoben: false }) ? BankbewegungStand.Zugeordnet : BankbewegungStand.Offen;
            default:
                return gespeichert;
        }
    }

    /// <summary>
    /// The Buchungen among <paramref name="ids"/> that a Storno cancels, each with whether that Storno is assigned to a bank
    /// line of its own (then it is a refund, and the lines of both stay).
    /// </summary>
    public static async Task<Dictionary<Guid, bool>> StornosAsync(AppDbContext context, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var stornos = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value))
            .Select(storno => new { Original = storno.StornoVonId!.Value, MitZeile = context.Set<Bankzuordnung>().Any(zuordnung => zuordnung.BuchungId == storno.Id) })
            .ToListAsync(cancellationToken);
        return stornos.GroupBy(storno => storno.Original).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.Any(storno => storno.MitZeile));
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
        var stornos = await StornosAsync(context, genannt, cancellationToken);
        var jeZeile = zuordnungen.ToLookup(zuordnung => zuordnung.BankbewegungId, zuordnung => zuordnung.BuchungId);
        BuchungLage? Lage(Guid id) =>
            status.TryGetValue(id, out var gefunden) ? new BuchungLage(gefunden, stornos.TryGetValue(id, out var mitZeile) && !mitZeile) : null;
        return
        [
            .. zeilen.Select(zeile => new ZeilenStand(
                zeile.Id,
                zeile.BankkontoId,
                zeile.Buchungsdatum,
                Stand(zeile.Stand, zeile.VorschlagBuchungId, jeZeile[zeile.Id], Lage))),
        ];
    }

    public static bool Geklaert(BankbewegungStand stand) => stand is BankbewegungStand.Zugeordnet or BankbewegungStand.KeinGeschaeftsfall;
}
