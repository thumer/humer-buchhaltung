using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>
/// Demo mode only: what the Prüflauf of the fictitious „Sonnenstrom Muster GesbR“ has to say beside the Vorschlag of the Eingang
/// that is booked already (a duplicate from <c>DemoVorschlaegeSeeder</c>): the cleaning firm entered a second time under a slightly
/// other name, and a grid bill of November in the Eingang whose fee per kWh was typed in cent as euro. Nothing confirmed is added,
/// so every figure of the demo stays as it was. Every name, number and amount is invented.
/// </summary>
/// <remarks>Runs once, on a fresh demo database, before the quarters are reported (like the other Vorschläge).</remarks>
internal static class DemoPruefungSeeder
{
    public const string ZweiterPartner = "Modul-Reinigung Beispiel e.U.";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten.Where(mandant => mandant.Name == DemoBuchungenSeeder.MandantName).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
        if (mandantId is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId.Value);
        if (await context.Set<UvaMeldung>().AnyAsync(cancellationToken) || await context.Set<Geschaeftspartner>().AnyAsync(partner => partner.Name == ZweiterPartner, cancellationToken))
        {
            return;
        }

        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(entry => entry.Name, entry => entry.Id, cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(entry => entry.Name, entry => entry.Id, cancellationToken);
        if (!partner.TryGetValue("Netzbetreiber Beispiel GmbH", out var netz) || !kategorien.TryGetValue("Netzkosten", out var netzkosten))
        {
            return;
        }

        // The cleaning firm once more, as it happens when a name is typed a little differently.
        context.Add(Geschaeftspartner.Create(
            Guid.CreateVersion7(),
            mandantId.Value,
            new GeschaeftspartnerData(ZweiterPartner, null, null, null, "Wels", "AT", false, true, null, [], [], null, null)));
        await context.SaveChangesAsync(cancellationToken);

        // The grid bill of November as a row of the takeover of the workbook: the fee per kWh 4,16 € typed as 415,80 €.
        var regelwerk = Regelwerke.ForJahr(2026);
        BuchungPositionData Position(string bezeichnung, decimal netto)
        {
            var steuer = regelwerk.GetSteuerschluessel("VSt20").CalculateUmsatzsteuer(netto);
            return new BuchungPositionData(bezeichnung, netzkosten, "VSt20", netto, steuer, netto + steuer, null);
        }

        var november = new BuchungData(
            BuchungArt.Ausgabe,
            netz,
            "NB-2026-111",
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 11, 30),
            null,
            Zahlungsweg.Bank,
            null,
            null,
            [Position("Messentgelt Einspeisung November 2026", 4.80m), Position("Netzverlustentgelt 1980 kWh", 415.80m)]);
        var result = await scope.ServiceProvider.GetRequiredService<IVorschlagService>()
            .ProposeAsync(new VorschlaegeEinreichen(Herkunft.Uebernahme, Buchhaltung.DemoVorschlaegeSeeder.Bezeichnung, [new VorschlagEingabe(november)]), cancellationToken);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("The demo Vorschlag of the Prüflauf could not be handed in; see the test of the demo data.");
        }
    }
}
