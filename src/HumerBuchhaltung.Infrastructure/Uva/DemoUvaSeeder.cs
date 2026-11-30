using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Uva;

/// <summary>
/// Demo mode only: the fictitious „Sonnenstrom Muster GesbR“ has reported the first three quarters
/// of 2026, each a few days before it was due, as the accepted prototype showed; the fourth quarter
/// is running. Reported through the same step a person takes on the UVA page, as the demo user.
/// Runs after every other demo step that adds Buchungen, so that a reported quarter has nothing
/// unreported in it. Runs once: a Mandant with a report is left alone.
/// </summary>
internal static class DemoUvaSeeder
{
    private static readonly (int Quartal, DateOnly GemeldetAm)[] Meldungen =
    [
        (1, new DateOnly(2026, 5, 12)),
        (2, new DateOnly(2026, 8, 11)),
        (3, new DateOnly(2026, 11, 10)),
    ];

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandant = await context.Mandanten.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Name == DemoBuchungenSeeder.MandantName, cancellationToken);
        if (mandant is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant.Id);
        if (await context.Set<UvaMeldung>().AnyAsync(cancellationToken)
            || !await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(cancellationToken))
        {
            return;
        }

        var uva = ActivatorUtilities.CreateInstance<UvaService>(scope.ServiceProvider);
        foreach (var (quartal, gemeldetAm) in Meldungen)
        {
            var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
            var recordedAt = new DateTimeOffset(gemeldetAm.ToDateTime(new TimeOnly(18, 40)), TimeSpan.Zero);
            var refused = await uva.ReportAsync(
                Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, quartal),
                gemeldetAm,
                perioden,
                berichtigt: null,
                new Confirmation(DemoUser.Id, recordedAt),
                cancellationToken);
            if (refused is not null)
            {
                throw new InvalidOperationException($"The demo UVA of quarter {quartal} could not be reported: {refused.Failure}.");
            }
        }
    }
}
