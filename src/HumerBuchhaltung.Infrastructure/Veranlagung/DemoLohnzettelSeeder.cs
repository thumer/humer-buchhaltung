using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <summary>
/// Demo mode only: the fictitious Lohnzettel of „Anna Muster privat“ for 2025 and 2026 – one employer for the whole year
/// each (with Homeoffice days, the Homeoffice-Pauschale of the employer and the Pendlerpauschale), and in 2025 one month of
/// Krankengeld from the health insurance. All names and amounts are invented.
/// </summary>
/// <remarks>
/// The demo user works in this Mandant too, so that the Arbeitnehmerveranlagung can be shown. A fresh demo database gets
/// that access from the seed file; an older one gets it here, once: once the change log names that access, it is left
/// alone, also after an administrator took it away. The Lohnzettel come once per demo database as well: once the change
/// log names a Lohnzettel of the Mandant, nothing is added, also after everything was deleted.
/// </remarks>
internal static class DemoLohnzettelSeeder
{
    public const string MandantName = "Anna Muster privat";
    private const string Arbeitgeber = "Muster Software GmbH";
    private const string Krankenkasse = "Beispiel-Gesundheitskasse";

    private static readonly LohnzettelData[] Eintraege =
    [
        new(
            2025,
            Arbeitgeber,
            LohnzettelArt.Arbeitgeber,
            new DateOnly(2025, 1, 1),
            new DateOnly(2025, 12, 31),
            Bruttobezuege: 52_400.00m,
            SteuerfreieBezuege: 420.00m,
            SonstigeBezuege: 7_400.00m,
            SvBeitraegeSonstigeBezuege: 1_264.00m,
            SvBeitraegeLaufendeBezuege: 7_663.00m,
            UebrigeAbzuege: 696.00m,
            SteuerpflichtigeBezuege: 36_221.00m,
            AnrechenbareLohnsteuer: 5_912.40m,
            Pendlerpauschale: 696.00m,
            Pendlereuro: 60.00m,
            HomeofficeTage: 80,
            HomeofficePauschaleArbeitgeber: 240.00m,
            BelegId: null,
            Notiz: null),
        new(
            2025,
            Krankenkasse,
            LohnzettelArt.Krankenkasse,
            new DateOnly(2025, 3, 1),
            new DateOnly(2025, 3, 31),
            Bruttobezuege: 1_380.00m,
            SteuerfreieBezuege: null,
            SonstigeBezuege: null,
            SvBeitraegeSonstigeBezuege: null,
            SvBeitraegeLaufendeBezuege: null,
            UebrigeAbzuege: null,
            SteuerpflichtigeBezuege: 1_380.00m,
            AnrechenbareLohnsteuer: 105.60m,
            Pendlerpauschale: null,
            Pendlereuro: null,
            HomeofficeTage: null,
            HomeofficePauschaleArbeitgeber: null,
            BelegId: null,
            Notiz: "Krankengeld im März."),
        new(
            2026,
            Arbeitgeber,
            LohnzettelArt.Arbeitgeber,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            Bruttobezuege: 54_000.00m,
            SteuerfreieBezuege: null,
            SonstigeBezuege: 7_700.00m,
            SvBeitraegeSonstigeBezuege: 1_318.00m,
            SvBeitraegeLaufendeBezuege: 7_890.00m,
            UebrigeAbzuege: 696.00m,
            SteuerpflichtigeBezuege: 37_714.00m,
            AnrechenbareLohnsteuer: 6_150.80m,
            Pendlerpauschale: 696.00m,
            Pendlereuro: 180.00m,
            HomeofficeTage: 80,
            HomeofficePauschaleArbeitgeber: 240.00m,
            BelegId: null,
            Notiz: null),
    ];

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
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

        await GrantDemoUserAsync(context, id, now, cancellationToken);

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(id);
        if (await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(Lohnzettel), cancellationToken)
            || await context.Set<Lohnzettel>().AnyAsync(cancellationToken))
        {
            return;
        }

        foreach (var data in Eintraege)
        {
            // Entered in the spring after the year, when the paying offices have sent them.
            var createdAt = new DateTimeOffset(data.Jahr!.Value + 1, 2, 20, 19, 0, 0, TimeSpan.FromHours(1));
            context.Add(Lohnzettel.Create(Guid.CreateVersion7(), id, data, createdAt));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task GrantDemoUserAsync(AppDbContext context, Guid mandantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var entityId = $"{mandantId}/{DemoUser.Id}";
        if (await context.MandantAccess.AnyAsync(access => access.MandantId == mandantId && access.UserId == DemoUser.Id, cancellationToken)
            || await context.AuditEntries.AnyAsync(entry => entry.EntityType == nameof(MandantAccess) && entry.EntityId == entityId, cancellationToken))
        {
            return;
        }

        context.MandantAccess.Add(MandantAccess.Grant(mandantId, DemoUser.Id, now));
        await context.SaveChangesAsync(cancellationToken);
    }
}
