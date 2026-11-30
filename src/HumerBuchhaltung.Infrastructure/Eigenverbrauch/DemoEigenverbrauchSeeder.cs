using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Eigenverbrauch;

/// <summary>
/// Demo mode only: the fictitious Eigenverbrauch 2026 of „Sonnenstrom Muster GesbR“ at the house so far –
/// valued with an own value per kWh, the three quantities (Zukauf from two sources that differ slightly), and for
/// comparison three invoices of the household's electricity across a change of supplier in June, the first
/// reaching back into 2025. Not yet taken over:
/// that is the step at the end of the year the demo shows. The two suppliers are added as Geschäftspartner
/// when missing. Runs once per demo database: once the change log names an Eigenverbrauch of the Mandant,
/// it is left alone, also after everything was deleted.
/// </summary>
internal static class DemoEigenverbrauchSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";
    private const string Haus = "Wohnhaus";
    private const string AlterLieferant = "Strom Muster AG";
    private const string NeuerLieferant = "Energie Beispiel GmbH";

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
        if (await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(EigenverbrauchJahr), cancellationToken))
        {
            return;
        }

        var haus = await context.Set<Standort>().AsNoTracking().FirstOrDefaultAsync(standort => standort.Name == Haus, cancellationToken);
        if (haus is null)
        {
            return;
        }

        var alt = await LieferantAsync(context, id, AlterLieferant, "Bis Mai 2026 Stromlieferant des Wohnhauses.", cancellationToken);
        var neu = await LieferantAsync(context, id, NeuerLieferant, "Seit Juni 2026 Stromlieferant des Wohnhauses.", cancellationToken);

        // Valued as the family does it, with an own value per kWh (invented); the invoices stay for the comparison.
        var jahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), id, 2026, haus.Id, EigenverbrauchJahrData.Standard with
        {
            EigenerWertCent = 3.4m,
            EigenerWertQuelle = "Durchschnittlicher Einspeisepreis laut Portal",
        });
        var netz = jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Netzbetreiber, 2_391m, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 27), "Smart-Meter-Portal des Netzbetreibers"));
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 2_377.6m, 41_250m, 43_627.6m, new DateOnly(2026, 1, 2), new DateOnly(2026, 11, 27), "Selbst abgelesen"));
        jahr.WaehleQuelle(netz.Id);
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_412m, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 27), "PV Dach"));
        jahr.AddQuelle(Guid.CreateVersion7(), new(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_298m, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 27), "Einspeisezähler Haus"));
        jahr.AddRechnungszeile(Guid.CreateVersion7(), new(new DateOnly(2025, 11, 1), new DateOnly(2026, 2, 28), alt, 960m, 57.60m, null, null, "Teilrechnung Winter"));
        jahr.AddRechnungszeile(Guid.CreateVersion7(), new(new DateOnly(2026, 3, 1), new DateOnly(2026, 5, 31), alt, 540m, 31.86m, null, null, "Schlussrechnung nach dem Wechsel"));
        jahr.AddRechnungszeile(Guid.CreateVersion7(), new(new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31), neu, 520m, 30.16m, null, null, null));
        context.Add(jahr);
        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task<Guid> LieferantAsync(AppDbContext context, Guid mandantId, string name, string note, CancellationToken cancellationToken)
    {
        if (await context.Set<Geschaeftspartner>().Where(partner => partner.Name == name).Select(partner => (Guid?)partner.Id).FirstOrDefaultAsync(cancellationToken) is { } existing)
        {
            return existing;
        }

        var partner = Geschaeftspartner.Create(
            Guid.CreateVersion7(),
            mandantId,
            new GeschaeftspartnerData(name, null, null, null, null, "AT", false, true, null, null, null, null, note));
        context.Add(partner);
        await context.SaveChangesAsync(cancellationToken);
        return partner.Id;
    }
}
