using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Rechnungen;

/// <summary>
/// Demo mode only: invoices and Vermittlungsfälle with fictitious data, made through the same services as in real operation,
/// as the demo user. For „Bernd Beispiel Vermittlung“ (Kleinunternehmer since 1 September 2026): an installer as
/// Auftraggeber, six cases in every state, the first invoice of the year written outside the application and taken over,
/// one issued and paid, one issued and overdue, a draft collecting two cases, and a credit note of the installer booked as an Einnahme that waits to be assigned to a seventh case. For „Sonnenstrom Muster GesbR“ one invoice
/// with 20 %. Every date is fixed in 2026 and lies before the day the demo first ran, so that the demo looks the same in
/// December 2026 and in 2027. Runs once per Mandant: nothing happens when it has an invoice already, or when its Steuerprofil
/// does not reach back far enough (a demo database seeded before invoices existed; recreate it to see them).
/// </summary>
internal static class DemoRechnungenSeeder
{
    private const string Vermittlung = "Bernd Beispiel Vermittlung";
    private const string PvFirma = "Sonnenstrom Muster GesbR";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await SeedVermittlungAsync(scopeFactory, cancellationToken);
        await SeedPvFirmaAsync(scopeFactory, cancellationToken);
    }

    private static async Task SeedVermittlungAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (await OpenAsync(scope.ServiceProvider, Vermittlung, new DateOnly(2026, 9, 1), cancellationToken) is not { } context)
        {
            return;
        }

        var services = scope.ServiceProvider;
        var stammdaten = services.GetRequiredService<IStammdatenService>();
        var kategorie = await context.Set<Kategorie>().AsNoTracking().SingleAsync(entry => entry.Name == "Provision", cancellationToken);
        var konto = await context.Set<Bankkonto>().AsNoTracking().SingleAsync(entry => entry.Label == "Privatkonto", cancellationToken);
        var anlagenbau = await context.Set<Geschaeftspartner>().AsNoTracking().SingleAsync(entry => entry.Name == "Anlagenbau Muster GmbH", cancellationToken);
        await stammdaten.SaveRechnungseinstellungenAsync(
            _ => new RechnungseinstellungenData("{Jahr}-{Nummer}", 3, 14, kategorie.Id, konto.Id, "Vielen Dank für die gute Zusammenarbeit."),
            cancellationToken);

        var faelle = services.GetRequiredService<IVermittlungsfallService>();
        var rechnungen = Rechnungen(services);
        async Task<VermittlungsfallView> FallAsync(string bezeichnung, string endkunde, string ort, VermittlungsfallStand stand, string? auftrag = null, DateOnly? am = null, decimal? summe = null, decimal? satz = null, string? notiz = null) =>
            Erwartet(await faelle.CreateAsync(new VermittlungsfallEingabe(bezeichnung, endkunde, ort, stand == VermittlungsfallStand.Beraten ? null : anlagenbau.Id, auftrag, am, summe, satz, null, stand, notiz), cancellationToken));

        await FallAsync("PV-Anlage am Wohnhaus Probe", "Paula Probe", "Musterau", VermittlungsfallStand.Beraten, notiz: "Erstgespräch geführt, Angebot des Anlagenbauers abwarten.");
        await FallAsync("Speichernachrüstung Beispielhof", "Hanna Beispielhof", "Beispielort", VermittlungsfallStand.AuftragErteilt, "AB-2026-118", new DateOnly(2026, 11, 25), 14_800m, 2.5m);
        var musterhof = await FallAsync("PV-Dach Musterhof", "Erika Muster", "Musterhof", VermittlungsfallStand.AuftragErteilt, "AB-2026-131", new DateOnly(2026, 11, 12), 20_000m, 3m);
        var carport = await FallAsync("PV-Carport Lindenau", "Lena Lindenbaum", "Lindenau", VermittlungsfallStand.AuftragErteilt, "AB-2026-140", new DateOnly(2026, 11, 19), 11_250m, 2m);
        var gartenweg = await FallAsync("PV-Anlage Gartenweg", "Gerd Garten", "Gartenstadt", VermittlungsfallStand.AuftragErteilt, "AB-2026-097", new DateOnly(2026, 10, 21), 16_400m, 3m);
        var feldblick = await FallAsync("PV-Anlage Feldblick", "Franz Feld", "Feldkirchen bei Muster", VermittlungsfallStand.AuftragErteilt, "AB-2026-085", new DateOnly(2026, 9, 28), 18_600m, 2.5m);

        // The first invoice of the business was written before the application, in the same pattern; the range continues after it.
        Erwartet(await rechnungen.UebernehmenAsync(
            new RechnungUebernahmeEingabe(
                "2026-001",
                new DateOnly(2026, 9, 30),
                new DateOnly(2026, 10, 14),
                anlagenbau.Id,
                new DateOnly(2026, 9, 1),
                new DateOnly(2026, 9, 30),
                "Vermittlungsprovision September 2026",
                null,
                [new RechnungPositionEingabe("Vermittlungsprovision Beratungspauschale September 2026", 1m, null, 450m, null, null, null)],
                new DateOnly(2026, 10, 12),
                Zahlungsweg.Bank,
                null),
            cancellationToken));

        var bezahlt = await IssueAsync(rechnungen, anlagenbau.Id, [feldblick], "Vermittlungsprovision Oktober 2026", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 20), cancellationToken);
        Erwartet(await rechnungen.ZahlungAsync(bezahlt.Id, new ZahlungEingabe(new DateOnly(2026, 11, 3), Zahlungsweg.Bank, bezahlt.Version), cancellationToken));
        await IssueAsync(rechnungen, anlagenbau.Id, [gartenweg], "Vermittlungsprovision Oktober 2026", new DateOnly(2026, 10, 21), new DateOnly(2026, 11, 10), cancellationToken);

        // A draft that collects two cases of the same installer, ready to be issued.
        Erwartet(await rechnungen.CreateAsync(
            new RechnungEingabe(
                anlagenbau.Id,
                new DateOnly(2026, 11, 1),
                new DateOnly(2026, 11, 30),
                "Vermittlungsprovision November 2026",
                null,
                [new(null, null, null, null, null, null, musterhof.Id), new(null, null, null, null, null, null, carport.Id)]),
            cancellationToken));

        // The installer settled one order with its own credit note instead of waiting for an invoice; it is booked as an
        // Einnahme and waits to be assigned to its case (the way „Mit Gutschrift des Auftraggebers abgerechnet“ shows).
        await FallAsync("PV-Anlage Wiesengrund", "Wilma Wiese", "Wiesenau", VermittlungsfallStand.AuftragErteilt, "AB-2026-126", new DateOnly(2026, 11, 5), 12_000m, 2.5m);
        var gutschrift = await ActivatorUtilities.CreateInstance<BuchungService>(services, new DemoAkteur()).CreateAsync(
            new BuchungEingabe(
                BuchungArt.Einnahme,
                anlagenbau.Id,
                "GS-2026-0412",
                new DateOnly(2026, 11, 26),
                new DateOnly(2026, 11, 5),
                new DateOnly(2026, 11, 30),
                Zahlungsweg.Bank,
                null,
                null,
                [new BuchungPositionData("Gutschrift Provision Auftrag AB-2026-126", kategorie.Id, "KU", 300m, 0m, 300m, null)]),
            cancellationToken);
        if (gutschrift.Value is null)
        {
            throw new InvalidOperationException($"The demo credit note could not be booked: {gutschrift.Failure} {string.Join(", ", gutschrift.Errors.Select(error => $"{error.Field}:{error.Code}"))}");
        }
    }

    private static async Task SeedPvFirmaAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (await OpenAsync(scope.ServiceProvider, PvFirma, new DateOnly(2026, 11, 18), cancellationToken) is not { } context)
        {
            return;
        }

        var services = scope.ServiceProvider;
        var kategorie = await context.Set<Kategorie>().AsNoTracking().SingleAsync(entry => entry.Name == "Sonstige Erlöse", cancellationToken);
        var konto = await context.Set<Bankkonto>().AsNoTracking().SingleAsync(entry => entry.Label == "Firmenkonto", cancellationToken);
        var kunde = await context.Set<Geschaeftspartner>().AsNoTracking().SingleAsync(entry => entry.Name == "Elektro Probe", cancellationToken);
        if (kunde.Street is null)
        {
            // A demo database seeded before invoices existed; recreate it to see them.
            return;
        }

        // The PV business has always numbered the year followed by the number: 202601, 202602 …
        await services.GetRequiredService<IStammdatenService>().SaveRechnungseinstellungenAsync(
            _ => new RechnungseinstellungenData("{Jahr}{Nummer}", 2, 14, kategorie.Id, konto.Id, null),
            cancellationToken);
        var rechnungen = Rechnungen(services);
        var entwurf = Erwartet(await rechnungen.CreateAsync(
            new RechnungEingabe(
                kunde.Id,
                null,
                new DateOnly(2026, 11, 14),
                "Verkauf eines gebrauchten Wechselrichters",
                null,
                [new("Wechselrichter 5 kW, gebraucht, geprüft", 1m, "Stück", 380m, "USt20", null, null)]),
            cancellationToken));
        Erwartet(await rechnungen.AusstellenAsync(entwurf.Id, new AusstellenEingabe(new DateOnly(2026, 11, 18), null, entwurf.Version), cancellationToken));
    }

    private static async Task<RechnungView> IssueAsync(RechnungService rechnungen, Guid kunde, IReadOnlyList<VermittlungsfallView> faelle, string betreff, DateOnly von, DateOnly datum, CancellationToken cancellationToken)
    {
        var entwurf = Erwartet(await rechnungen.CreateAsync(
            new RechnungEingabe(kunde, von, datum, betreff, null, [.. faelle.Select(fall => new RechnungPositionEingabe(null, null, null, null, null, null, fall.Id))]),
            cancellationToken));
        return Erwartet(await rechnungen.AusstellenAsync(entwurf.Id, new AusstellenEingabe(datum, null, entwurf.Version), cancellationToken));
    }

    /// <summary>Opens the Mandant when it exists, has no invoice yet and is taxed on <paramref name="ab"/>.</summary>
    private static async Task<AppDbContext?> OpenAsync(IServiceProvider services, string name, DateOnly ab, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten.Where(mandant => mandant.Name == name).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
        if (mandantId is not { } id)
        {
            return null;
        }

        services.GetRequiredService<MandantScope>().Open(id);
        var bereit = !await context.Set<Rechnung>().AnyAsync(cancellationToken)
            && Steuerprofil.ValidOn(await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken), ab) is not null;
        return bereit ? context : null;
    }

    /// <summary>The services as the demo user uses them: issuing is done by a person.</summary>
    private static RechnungService Rechnungen(IServiceProvider services)
    {
        var demo = new DemoAkteur();
        var buchungen = ActivatorUtilities.CreateInstance<BuchungService>(services, demo);
        return ActivatorUtilities.CreateInstance<RechnungService>(services, buchungen, demo);
    }

    private static T Erwartet<T>(RechnungResult<T> result)
        where T : class =>
        result.Value ?? throw new InvalidOperationException($"The demo invoices could not be made: {result.Failure} {string.Join(", ", result.Errors.Select(error => $"{error.Field}:{error.Code}"))} {string.Join(", ", result.Pflichtangaben.Select(befund => befund.Code))} {result.Buchung?.Failure}");

    private static T Erwartet<T>(VermittlungsfallResult<T> result)
        where T : class =>
        result.Value ?? throw new InvalidOperationException($"The demo cases could not be made: {result.Failure} {string.Join(", ", result.Errors.Select(error => $"{error.Field}:{error.Code}"))}");

    private sealed class DemoAkteur : IActorProvider
    {
        public Actor Current { get; } = new(AuditActorKind.User, DemoUser.Id, DemoUser.DisplayName);
    }
}
