using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Anlagen;

/// <summary>
/// Demo mode only: the fictitious asset register of „Sonnenstrom Muster GesbR“, the same
/// Wirtschaftsgüter the prototype showed. What was there before the books start on 01.01.2026 is
/// taken over with its book value of 31.12.2025; one is fully depreciated, one ends in 2026, one was
/// bought in 2026, and the roof plant comes with a book value from the old sheet that differs from
/// the calculated one, so that the screen shows that finding. Runs once per demo database: once the
/// change log names a Wirtschaftsgut of the Mandant, it is left alone, also after everything was deleted.
/// </summary>
internal static class DemoAnlagenSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";
    private static readonly DateOnly Stichtag = new(2025, 12, 31);

    private sealed record Eintrag(
        string Bezeichnung,
        string Anlage,
        string Lieferant,
        DateOnly? Anschaffungsdatum,
        DateOnly Inbetriebnahme,
        decimal Anschaffungskosten,
        int NutzungsdauerJahre,
        bool Uebernommen,
        decimal? BuchwertLautAltemBlatt = null,
        string? Note = null,
        string? Kaufbeleg = null);

    private static readonly Eintrag[] Eintraege =
    [
        new("PV-Tracker Musterwiese, 18,40 kWp", "PV Tracker", "Solartechnik Muster GmbH", new DateOnly(2013, 4, 30), new DateOnly(2013, 5, 14), 64_800.00m, 20, Uebernommen: true),
        new("Trackersteuerung (Erstausstattung)", "PV Tracker", "Solartechnik Muster GmbH", new DateOnly(2013, 4, 30), new DateOnly(2013, 5, 14), 4_200.00m, 10, Uebernommen: true),
        new("Monitoring-Gateway", "PV Tracker", "Monitoring Muster GmbH", null, new DateOnly(2022, 3, 10), 1_140.00m, 5, Uebernommen: true),
        new("Stromspeicher 12,8 kWh", "Speicher", "Solartechnik Muster GmbH", new DateOnly(2024, 7, 29), new DateOnly(2024, 8, 12), 9_960.00m, 10, Uebernommen: true),

        // The old sheet gave 2024 the full yearly amount instead of half of it.
        new(
            "PV-Anlage Dach, 6,60 kWp",
            "PV Dach",
            "Solartechnik Muster GmbH",
            new DateOnly(2024, 9, 2),
            new DateOnly(2024, 9, 16),
            12_390.00m,
            20,
            Uebernommen: true,
            BuchwertLautAltemBlatt: 11_151.00m,
            Note: "Buchwert laut Anlagenverzeichnis des Vorjahres übernommen."),
        new("Wechselrichter 15 kW (Ersatz)", "PV Tracker", "Solartechnik Muster GmbH", new DateOnly(2026, 8, 11), new DateOnly(2026, 8, 18), 2_890.00m, 10, Uebernommen: false, Kaufbeleg: "SM-2026-1088"),
    ];

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten
            .Where(mandant => mandant.Name == MandantName)
            .Select(mandant => (Guid?)mandant.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (mandantId is not { } id)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(id);
        if (await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(Wirtschaftsgut), cancellationToken))
        {
            return;
        }

        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken);

        // The purchase of 2026 is booked in these books (DemoBuchungenSeeder runs first); its Wirtschaftsgut names it.
        var kaeufe = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.StornoVonId == null)
            .Select(buchung => new { buchung.Id, buchung.Belegnummer })
            .ToListAsync(cancellationToken);
        foreach (var eintrag in Eintraege)
        {
            var kosten = eintrag.Anschaffungskosten;
            UebernahmeData? uebernahme = null;
            if (eintrag.Uebernommen)
            {
                // What the plan itself says for the end of 2025, unless the old sheet says otherwise.
                var buchwert = eintrag.BuchwertLautAltemBlatt
                    ?? Abschreibungsplan.Berechnen(new AbschreibungInput(kosten, eintrag.Inbetriebnahme, eintrag.NutzungsdauerJahre)).ZeileIm(Stichtag.Year).BuchwertEnde;
                uebernahme = UebernahmeData.MitBuchwert(Stichtag, buchwert, kosten);
            }

            context.Add(Wirtschaftsgut.Create(
                Guid.CreateVersion7(),
                id,
                new WirtschaftsgutData(
                    eintrag.Bezeichnung,
                    anlagen.FirstOrDefault(anlage => anlage.Name == eintrag.Anlage)?.Id,
                    partner.FirstOrDefault(entry => entry.Name == eintrag.Lieferant)?.Id,
                    eintrag.Anschaffungsdatum,
                    eintrag.Inbetriebnahme,
                    kosten,
                    eintrag.NutzungsdauerJahre,
                    eintrag.Kaufbeleg is { } beleg ? kaeufe.FirstOrDefault(kauf => kauf.Belegnummer == beleg)?.Id : null,
                    uebernahme,
                    eintrag.Note)));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
