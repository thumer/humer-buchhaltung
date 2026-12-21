using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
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
/// unreported in it; then one Buchung of the second quarter is changed, so the UVA shows a difference.
/// Runs once: a Mandant with a report is left alone.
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

        await GeaendertNachMeldungAsync(scope.ServiceProvider, context, cancellationToken);
    }

    /// <summary>
    /// One small difference to a report (docs/AENDERN-STATT-STORNO.md): the invoice „MR-26-014“ of the module cleaning was
    /// typed 12 € too low; it is corrected after the second quarter was reported, through the same step a person takes in
    /// the Buchungsliste. The report keeps its figures; the UVA page shows reported, by the books and the difference.
    /// </summary>
    private static async Task GeaendertNachMeldungAsync(IServiceProvider services, AppDbContext context, CancellationToken cancellationToken)
    {
        var buchungId = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Belegnummer == GeaenderteBelegnummer && buchung.Status == BuchungStatus.Gemeldet)
            .Select(buchung => (Guid?)buchung.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (buchungId is null)
        {
            return;
        }

        var buchungen = ActivatorUtilities.CreateInstance<BuchungService>(services, new DemoAkteur());
        var view = await buchungen.GetAsync(buchungId.Value, cancellationToken)
            ?? throw new InvalidOperationException("The demo Buchung changed after its report is missing.");
        var regelwerk = Regelwerke.ForJahr(view.Belegdatum.Year);
        List<BuchungPositionData> positionen =
        [
            .. view.Positionen.Select((position, index) =>
            {
                var netto = index == 0 ? position.Netto + 12.00m : position.Netto;
                var steuer = index == 0 ? regelwerk.GetSteuerschluessel(position.Steuerschluessel).CalculateUmsatzsteuer(netto) : position.Umsatzsteuer;
                return new BuchungPositionData(position.Bezeichnung, position.KategorieId, position.Steuerschluessel, netto, steuer, netto + steuer, position.PrivatanteilProzent);
            }),
        ];
        var eingabe = new BuchungEingabe(
            view.Art,
            view.GeschaeftspartnerId,
            view.Belegnummer,
            view.Belegdatum,
            view.Leistungsdatum,
            view.Zahlungsdatum,
            view.Zahlungsweg,
            view.TechnischeAnlageId,
            "Betrag laut Rechnung nach der Meldung des 2. Quartals richtiggestellt.",
            positionen,
            Version: view.Version);
        var result = await buchungen.UpdateAsync(view.Id, eingabe, cancellationToken);
        if (result.Value is null)
        {
            throw new InvalidOperationException($"The demo Buchung could not be changed after its report: {result.Failure}.");
        }
    }

    /// <summary>The Buchung of the demo that is changed after its quarter was reported.</summary>
    internal const string GeaenderteBelegnummer = "MR-26-014";

    /// <summary>The demo user, who changes the Buchung like a person would.</summary>
    private sealed class DemoAkteur : IActorProvider
    {
        public Actor Current { get; } = new(AuditActorKind.User, DemoUser.Id, DemoUser.DisplayName);
    }
}
