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

        await NachgeholteAusgabeAsync(context, mandant.Id, cancellationToken);
    }

    /// <summary>
    /// An invoice of September, paid in September, that turned up only after the third quarter was reported: its
    /// Vorsteuer is caught up in the fourth quarter, decided by the same rule as when a person enters it.
    /// </summary>
    private static async Task NachgeholteAusgabeAsync(AppDbContext context, Guid mandantId, CancellationToken cancellationToken)
    {
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().SingleAsync(entry => entry.Name == "Elektro Probe", cancellationToken);
        var kategorie = await context.Set<Kategorie>().AsNoTracking().SingleAsync(entry => entry.Name == "Instandhaltung", cancellationToken);
        var anlage = await context.Set<TechnischeAnlage>().AsNoTracking().SingleAsync(entry => entry.Name == "PV Tracker", cancellationToken);
        var netto = 126.00m;
        var steuer = Regelwerke.ForJahr(2026).GetSteuerschluessel("VSt20").CalculateUmsatzsteuer(netto);
        var data = new BuchungData(
            BuchungArt.Ausgabe,
            partner.Id,
            "RE-2026-0219",
            new DateOnly(2026, 9, 10),
            new DateOnly(2026, 9, 8),
            new DateOnly(2026, 9, 18),
            Zahlungsweg.Bank,
            anlage.Id,
            "Die Rechnung kam erst nach der Meldung des 3. Quartals aus dem Postfach.",
            [new BuchungPositionData("Austausch Sicherungseinsatz Wechselrichter", kategorie.Id, "VSt20", netto, steuer, netto + steuer, null)]);

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var stichtag = perioden.Stichtag(BuchungArt.Ausgabe, data.Belegdatum!.Value, data.Leistungsdatum, data.Zahlungsdatum);
        var (sperre, eingeordnet) = BuchungChecks.Einordnen(BuchungArt.Ausgabe, stichtag, stichtag.Field, perioden);
        if (sperre is not null || eingeordnet.NachgeholtAb is null)
        {
            throw new InvalidOperationException("The demo Ausgabe of September should be caught up in the fourth quarter.");
        }

        var recordedAt = new DateTimeOffset(2026, 11, 20, 8, 15, 0, TimeSpan.Zero);
        context.Add(Buchung.Record(Guid.CreateVersion7(), mandantId, data, Herkunft.Email, new Confirmation(DemoUser.Id, recordedAt), eingeordnet.NachgeholtAb));
        await context.SaveChangesAsync(cancellationToken);
    }
}
