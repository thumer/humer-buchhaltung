using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Jahresabschluss;

/// <summary>
/// The one answer to „is this year closed?“ inside the infrastructure: the years with an <see cref="AbgeschlossenesJahr"/>
/// of the open Mandant. Buchungen, Einnahmen-Ausgaben-Rechnung, Anlagen, Fahrten, Eigenverbrauch, invoices and the
/// takeover all ask here (through <c>BuchungenQuery.AbgeschlosseneJahreAsync</c> or directly), never derive it themselves.
/// </summary>
internal static class Jahresabschluesse
{
    /// <summary>The closed years of the open Mandant; empty while none is open (the context sees no other).</summary>
    public static async Task<IReadOnlySet<int>> JahreAsync(AppDbContext context, CancellationToken cancellationToken)
    {
        var jahre = await context.Set<AbgeschlossenesJahr>().AsNoTracking()
            .Select(abschluss => abschluss.Jahr)
            .ToListAsync(cancellationToken);
        return jahre.ToHashSet();
    }

    /// <summary>Whether <paramref name="jahr"/> is closed for the open Mandant.</summary>
    public static Task<bool> IstAbgeschlossenAsync(AppDbContext context, int jahr, CancellationToken cancellationToken) =>
        context.Set<AbgeschlossenesJahr>().AsNoTracking().AnyAsync(abschluss => abschluss.Jahr == jahr, cancellationToken);
}
