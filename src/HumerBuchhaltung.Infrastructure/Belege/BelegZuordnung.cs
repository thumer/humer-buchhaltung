using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// The one rule for whether a Beleg waits for the Belegprüfung, as the database answers it. A Beleg is zugeordnet when it
/// proves a Buchung (<see cref="Beleg.BuchungId"/>) or when a Lohnzettel names it as its PDF; the link of the latter lies with
/// the Lohnzettel, so every query that looks for waiting Belege asks both. Queries run in the open Mandant, like every other.
/// </summary>
internal static class BelegZuordnung
{
    /// <summary>The Belege of the open Mandant that are the PDF of a Lohnzettel.</summary>
    public static IQueryable<Guid> BeimLohnzettel(AppDbContext context) =>
        context.Set<Lohnzettel>().Where(lohnzettel => lohnzettel.BelegId != null).Select(lohnzettel => lohnzettel.BelegId!.Value);

    /// <summary>Waits for the Belegprüfung: laid to no Buchung, not discarded, and the PDF of no Lohnzettel.</summary>
    public static IQueryable<Beleg> Wartend(this IQueryable<Beleg> belege, AppDbContext context)
    {
        var lohnzettel = BeimLohnzettel(context);
        return belege.Where(beleg => beleg.BuchungId == null && beleg.VerworfenAm == null && !lohnzettel.Contains(beleg.Id));
    }

    /// <summary>Zugeordnet: proves a Buchung or is the PDF of a Lohnzettel.</summary>
    public static IQueryable<Beleg> Zugeordnet(this IQueryable<Beleg> belege, AppDbContext context)
    {
        var lohnzettel = BeimLohnzettel(context);
        return belege.Where(beleg => beleg.BuchungId != null || lohnzettel.Contains(beleg.Id));
    }
}
