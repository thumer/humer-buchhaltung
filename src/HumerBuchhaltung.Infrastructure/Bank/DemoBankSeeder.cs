using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>
/// Demo mode only: the „Firmenkonto“ of „Sonnenstrom Muster GesbR“ gets an invented statement of October and November 2026
/// (an embedded CSV in the format of Mein ELBA), read by the same reader as an uploaded file. It fits the demo Buchungen: two
/// lines are cleared already by the demo user (the grid invoice of September, a repair), the others wait – a collective credit
/// of both feed-in credit notes of September, the phone bill still unpaid in the books, a purchase from Germany, a returned
/// debit with its retry (no Buchung yet), a private withdrawal with a learned rule „kein Geschäftsfall“, and the grid invoice of
/// October that has no Buchung. Every name, IBAN and amount is invented. Runs once: an account with an import is left alone.
/// </summary>
internal static class DemoBankSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";
    private const string ResourceName = "HumerBuchhaltung.Infrastructure.Bank.demo-auszug.csv";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandant = await context.Mandanten.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Name == MandantName, cancellationToken);
        if (mandant is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant.Id);
        var konto = await context.Set<Bankkonto>().AsNoTracking().OrderBy(entry => entry.Label).FirstOrDefaultAsync(cancellationToken);
        if (konto is null || await context.Set<Bankimport>().AnyAsync(cancellationToken) || !await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(cancellationToken))
        {
            return;
        }

        await using var stream = typeof(DemoBankSeeder).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var puffer = new MemoryStream();
        await stream.CopyToAsync(puffer, cancellationToken);
        var inhalt = puffer.ToArray();
        var auszug = ElbaCsv.Lesen(inhalt);
        if (!auszug.Gelesen)
        {
            throw new InvalidOperationException("The demo statement is not readable; see the test of the demo data.");
        }

        var durch = new Confirmation(DemoUser.Id, now);
        var fingerabdruecke = Bankfingerabdruck.Berechnen(auszug.Zeilen);
        var import = Bankimport.Create(
            Guid.CreateVersion7(),
            mandant.Id,
            konto.Id,
            BankauszugArt.Csv,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(inhalt)),
            auszug.Von!.Value,
            auszug.Bis!.Value,
            auszug.Zeilen.Count,
            auszug.Zeilen.Count,
            0,
            0,
            0,
            durch);
        context.Add(import);
        var zeilen = auszug.Zeilen.Select((zeile, index) => Bankbewegung.Erfassen(Guid.CreateVersion7(), mandant.Id, konto.Id, import.Id, zeile, fingerabdruecke[index])).ToList();
        context.AddRange(zeilen);

        // Cleared already: the lines that pay a Buchung on its very day of payment (nothing to change in the books).
        var buchungen = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => (buchung.Belegnummer == "NB-2026-109" || buchung.Belegnummer == "RE-2026-0262")
                && buchung.Status != BuchungStatus.Vorschlag && buchung.StornoVonId == null && buchung.Zahlungsweg == Zahlungsweg.Bank)
            .Select(buchung => new { buchung.Id, buchung.Belegnummer, buchung.Zahlungsdatum, buchung.Zahlungsweg })
            .ToListAsync(cancellationToken);
        foreach (var buchung in buchungen)
        {
            var zeile = zeilen.FirstOrDefault(entry => entry.Stand == BankbewegungStand.Offen && entry.Zahlungsreferenz == buchung.Belegnummer && entry.Buchungsdatum == buchung.Zahlungsdatum);
            if (zeile is null)
            {
                continue;
            }

            context.Add(Bankzuordnung.Create(Guid.CreateVersion7(), mandant.Id, zeile.Id, buchung.Id, null, zeile.Betrag, false, null, null, durch));
            zeile.Zuordnen(durch);
        }

        // Learned earlier: the private account of a partner is no business transaction.
        if (zeilen.FirstOrDefault(entry => entry.Zahlungsreferenz?.StartsWith("Privatentnahme", StringComparison.Ordinal) == true) is { } privat
            && Bankregel.MerkmalVon(privat.Teile) is { } merkmal)
        {
            context.Add(Bankregel.FuerKeinenGeschaeftsfall(Guid.CreateVersion7(), mandant.Id, merkmal.Merkmal, merkmal.Wert, KeinGeschaeftsfallGrund.Privat, durch));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
