using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: the invented mailbox (<see cref="DemoPostfach"/>) is connected, its folder „Posteingang/Sonnenstrom“
/// belongs to the PV firm, „Posteingang/Vermittlung“ to the sole proprietorship, and „Posteingang“ is shared by both (the PV
/// firm first). Then each firm fetches once through the real <see cref="IPostfachImportService"/>, and the recognition reads
/// what was fetched – so Belege, „Nicht übernommen“ and „Zuordnen“ come from the code of real operation, not from written
/// rows. The administrative rows name the demo user as the administrator who set them up.
/// </summary>
/// <remarks>
/// Runs once: while any mailbox is connected (or was), nothing is set up or fetched again. Either way it lets the one mail
/// arrive that waits for the end of the seeding, so that „Jetzt abholen“ finds something new.
/// </remarks>
internal static class DemoPostfachSeeder
{
    public const string Vermittlung = DemoPostfachDokumente.Vermittlung;

    /// <summary>„Abholen ab“ of the demo folders: well before the oldest demo mail.</summary>
    internal const int AbholenAbTageZurueck = 30;

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        try
        {
            await EinrichtenAsync(scope.ServiceProvider, scopeFactory, now, cancellationToken);
        }
        finally
        {
            scope.ServiceProvider.GetRequiredService<DemoPostfach>().WeitereFreigeben();
        }
    }

    private static async Task EinrichtenAsync(IServiceProvider services, IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<AppDbContext>();
        var mandanten = await context.Mandanten.AsNoTracking()
            .Where(mandant => mandant.Name == DemoPostfachDokumente.Sonnenstrom || mandant.Name == Vermittlung)
            .ToDictionaryAsync(mandant => mandant.Name, mandant => mandant.Id, cancellationToken);
        if (!mandanten.TryGetValue(DemoPostfachDokumente.Sonnenstrom, out var sonnenstrom) || !mandanten.TryGetValue(Vermittlung, out var vermittlung)
            || await context.Set<PostfachVerbindung>().AnyAsync(cancellationToken))
        {
            return;
        }

        var heute = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, PostfachImportService.Wien).DateTime);
        var abholenAb = heute.AddDays(-AbholenAbTageZurueck);
        var verbindung = PostfachVerbindung.Create(Guid.CreateVersion7(), PostfachAnbieter.Microsoft, DemoPostfach.KontoKennung, DemoPostfach.KontoAdresse, now, DemoUser.Id);
        context.Add(verbindung);
        context.Add(PostfachSammelordner.Create(Guid.CreateVersion7(), verbindung.Id, DemoPostfach.Posteingang, "Posteingang", abholenAb, [sonnenstrom, vermittlung], now, DemoUser.Id));
        await context.SaveChangesAsync(cancellationToken);

        (Guid MandantId, string Kennung, string Pfad)[] ordner =
        [
            (sonnenstrom, DemoPostfach.OrdnerSonnenstrom, "Posteingang/Sonnenstrom"),
            (vermittlung, DemoPostfach.OrdnerVermittlung, "Posteingang/Vermittlung"),
        ];
        foreach (var (mandantId, kennung, pfad) in ordner)
        {
            // Each Mandant in a scope of its own that opens exactly it, as the administration does.
            await using var eigener = scopeFactory.CreateAsyncScope();
            eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
            var daten = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
            daten.Add(PostfachOrdner.Create(Guid.CreateVersion7(), mandantId, verbindung.Id, kennung, pfad, abholenAb, now, DemoUser.Id));
            await daten.SaveChangesAsync(cancellationToken);
        }

        foreach (var (mandantId, _, _) in ordner)
        {
            await using var eigener = scopeFactory.CreateAsyncScope();
            eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
            var import = eigener.ServiceProvider.GetRequiredService<IPostfachImportService>();
            var abgeholt = await import.AbholenAsync(cancellationToken);
            if (abgeholt.Failure is { } failure)
            {
                throw new InvalidOperationException($"The demo mailbox could not be fetched for Mandant {mandantId}: {failure}.");
            }

            // At once rather than in the background: the demo starts with the Vorschläge in the Eingang.
            await import.ErkennungenNachholenAsync(cancellationToken);
        }
    }
}
