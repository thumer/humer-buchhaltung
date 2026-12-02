using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// Demo mode only: a handful of Vorschläge in the Eingang of the fictitious „Sonnenstrom Muster GesbR“,
/// handed in through <see cref="IVorschlagService"/> as the takeover of the business year will hand in
/// its Vorschläge. As the accepted prototype showed them: the two October feed-in credit notes (alike,
/// to confirm together), a supplier invoice, an invoice that is booked already (duplicate hint), one
/// that falls into a reported quarter (refused on confirming), and a small one without Beleg. Where a
/// demo document fits (<see cref="Belege.DemoBelegeSeeder"/>), it goes along. Every name, number and
/// amount is invented.
/// </summary>
/// <remarks>
/// Runs once, on a fresh demo database: before the quarters are reported by <see cref="Uva.DemoUvaSeeder"/>,
/// which runs after it. A Mandant that has a report or a taken-over Buchung is left alone, so what a demo
/// user confirmed or rejected stays as it is.
/// </remarks>
internal static class DemoVorschlaegeSeeder
{
    public const string Bezeichnung = "Übernahme Geschäftsjahr 2026 (Beispieltabelle)";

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
        if (await context.Set<UvaMeldung>().AnyAsync(cancellationToken)
            || await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(buchung => buchung.Herkunft == Herkunft.Uebernahme, cancellationToken))
        {
            return;
        }

        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(entry => entry.Name, entry => entry.Id, cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(entry => entry.Name, entry => entry.Id, cancellationToken);
        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().ToDictionaryAsync(entry => entry.Name, entry => entry.Id, cancellationToken);
        var belege = await context.Set<Beleg>().AsNoTracking()
            .Wartend(context)
            .Where(beleg => beleg.FileName != null)
            .ToDictionaryAsync(beleg => beleg.FileName!, beleg => beleg.Id, cancellationToken);
        var regelwerk = Regelwerke.ForJahr(2026);

        BuchungPositionData Position(string bezeichnung, string kategorie, decimal netto, string steuerschluessel)
        {
            var steuer = regelwerk.GetSteuerschluessel(steuerschluessel).CalculateUmsatzsteuer(netto);
            return new BuchungPositionData(bezeichnung, kategorien[kategorie], steuerschluessel, netto, steuer, netto + steuer, null);
        }

        VorschlagEingabe Vorschlag(
            BuchungArt art,
            string partnerName,
            string belegnummer,
            DateOnly belegdatum,
            DateOnly? leistung,
            DateOnly? zahlung,
            string? anlage,
            string? beleg,
            params BuchungPositionData[] positionen) =>
            new(
                new BuchungData(art, partner[partnerName], belegnummer, belegdatum, leistung, zahlung, Zahlungsweg.Bank, anlage is null ? null : anlagen[anlage], null, positionen),
                beleg is not null && belege.TryGetValue(beleg, out var belegId) ? [belegId] : null);

        // Alike: same partner, Kategorie and Steuerschlüssel, nothing to look at – confirmed together with Shift+Enter.
        var wiese = Vorschlag(
            BuchungArt.Einnahme, "Stromabnehmer Muster AG", "GS-2026-10-0077", Day(11, 4), Day(10, 31), Day(11, 12), "PV Tracker", "Gutschrift-Einspeisung-Oktober.pdf",
            Position("Einspeisung Oktober 2026, Musterwiese", "Einspeisung", 312.31m, "RC"));
        var haus = Vorschlag(
            BuchungArt.Einnahme, "Stromabnehmer Muster AG", "GS-2026-10-0078", Day(11, 4), Day(10, 31), Day(11, 12), "PV Dach", null,
            Position("Einspeisung Oktober 2026, Wohnhaus", "Einspeisung", 77.22m, "RC"));

        // A supplier invoice of the running quarter, with its document.
        var netz = Vorschlag(
            BuchungArt.Ausgabe, "Netzbetreiber Beispiel GmbH", "NB-2026-30418", Day(10, 5), Day(9, 30), Day(10, 15), "PV Tracker", "Netzrechnung-2026-Q3.pdf",
            Position("Netznutzung Einspeisepunkt Musterwiese", "Netzkosten", 84.20m, "VSt20"),
            Position("Messentgelt Zähler", "Netzkosten", 12.60m, "VSt20"));

        // Booked already in October: the same partner and Belegnummer – most likely the same document again.
        var doppelt = Vorschlag(
            BuchungArt.Ausgabe, "Elektro Probe", "RE-2026-0262", Day(10, 14), null, Day(10, 20), "PV Tracker", null,
            Position("Fehlersuche Stringausfall, 4 Stunden", "Instandhaltung", 232m, "VSt20"),
            Position("Steckverbinder MC4, 10 Paar", "Instandhaltung", 48m, "VSt20"));

        // Paid in August: it belongs to the third quarter, which is reported. Confirming it is refused.
        var gemeldet = Vorschlag(
            BuchungArt.Ausgabe, "Elektro Probe", "EP-2026-117", Day(8, 14), Day(8, 10), Day(8, 20), "PV Tracker", "Wartung-Wechselrichter.pdf",
            Position("Wartung Wechselrichter, Sichtprüfung", "Instandhaltung", 250m, "VSt20"),
            Position("Kleinmaterial", "Instandhaltung", 18.50m, "VSt20"));

        // A small one without document.
        var monitoring = Vorschlag(
            BuchungArt.Ausgabe, "Monitoring Muster GmbH", "MM-2026-1031", Day(11, 2), Day(10, 31), Day(11, 2), "PV Tracker", null,
            Position("SIM-Datentarif Gateway Oktober 2026", "Büro und Verwaltung", 4.90m, "VSt20"));

        var service = scope.ServiceProvider.GetRequiredService<IVorschlagService>();
        var result = await service.ProposeAsync(new VorschlaegeEinreichen(Herkunft.Uebernahme, Bezeichnung, [wiese, haus, netz, doppelt, gemeldet, monitoring]), cancellationToken);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("The demo Vorschläge could not be handed in; see the test of the demo data.");
        }
    }

    private static DateOnly Day(int month, int day) => new(2026, month, day);
}
