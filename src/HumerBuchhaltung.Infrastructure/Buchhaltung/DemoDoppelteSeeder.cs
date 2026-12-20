using System.Text;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// Demo mode only: one business case booked twice in „Sonnenstrom Muster GesbR“ (docs/DOPPELTE.md). A repair of „Elektro
/// Probe“ was paid in November and booked from its bank line first, with the payment reference 482915 as its number; its
/// invoice arrived later and was booked from the document as „0000482915“ – not paid, with its Beleg. The pair appears among
/// the possible duplicates of 2026, ready to be merged. The bank line comes in as a statement of its own, read by the same
/// reader as an uploaded file. Every name, IBAN, number and amount is invented.
/// </summary>
/// <remarks>
/// Runs after <see cref="Bank.DemoBankSeeder"/>, while the account has its demo statement and no line with this reference,
/// so a demo database that exists already receives it once, and what a demo user did with it stays as it is.
/// </remarks>
internal static class DemoDoppelteSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";
    private const string Partner = "Elektro Probe";
    private const string Referenz = "482915";
    private const string Belegnummer = "0000482915";
    private const decimal Netto = 108.25m;

    private const string Zeile =
        "24.11.2026;\"Online Banking vom 24.11 um 07:12 Empfänger: Elektro Probe Zahlungsreferenz: 482915 IBAN Empfänger: AT680000000000007733 BIC Empfänger: BSPLATW1XXX\";24.11.2026;-129,90;EUR;24.11.2026 07:12:44:118";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten.Where(mandant => mandant.Name == MandantName).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
        if (mandantId is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId.Value);
        var konto = await context.Set<Bankkonto>().AsNoTracking().OrderBy(entry => entry.Label).FirstOrDefaultAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().FirstOrDefaultAsync(entry => entry.Name == Partner, cancellationToken);
        var kategorie = await context.Set<Kategorie>().AsNoTracking().FirstOrDefaultAsync(entry => entry.Name == "Instandhaltung", cancellationToken);
        var anlage = await context.Set<TechnischeAnlage>().AsNoTracking().FirstOrDefaultAsync(entry => entry.Name == "PV Tracker", cancellationToken);
        if (konto is null || partner is null || kategorie is null
            || !await context.Set<Bankimport>().AnyAsync(cancellationToken)
            || await context.Set<Bankbewegung>().AnyAsync(zeile => zeile.Zahlungsreferenz == Referenz, cancellationToken))
        {
            return;
        }

        // The statement of the one line, as a file of the bank would be read.
        byte[] inhalt = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Zeile + "\n")];
        var auszug = ElbaCsv.Lesen(inhalt);
        if (!auszug.Gelesen || auszug.Zeilen.Count != 1)
        {
            throw new InvalidOperationException("The demo line of the duplicate pair is not readable; see the test of the demo data.");
        }

        var durch = new Confirmation(DemoUser.Id, now);
        var import = Bankimport.Create(
            Guid.CreateVersion7(),
            mandantId.Value,
            konto.Id,
            BankauszugArt.Csv,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(inhalt)),
            auszug.Von!.Value,
            auszug.Bis!.Value,
            1,
            1,
            0,
            0,
            0,
            durch);
        var zeile = Bankbewegung.Erfassen(Guid.CreateVersion7(), mandantId.Value, konto.Id, import.Id, auszug.Zeilen[0], Bankfingerabdruck.Berechnen(auszug.Zeilen)[0]);
        context.AddRange(import, zeile);

        var steuer = Regelwerke.ForJahr(2026).GetSteuerschluessel("VSt20").CalculateUmsatzsteuer(Netto);
        BuchungData Data(string belegnummer, DateOnly belegdatum, DateOnly? zahlung) =>
            new(BuchungArt.Ausgabe, partner.Id, belegnummer, belegdatum, null, zahlung, Zahlungsweg.Bank, anlage?.Id, null,
                [new BuchungPositionData("Fehlersuche Wechselrichter, Ersatzsicherung", kategorie.Id, "VSt20", Netto, steuer, Netto + steuer, null)]);

        // First: booked on the bank page from the line, paid on its day.
        var ausBank = Buchung.Record(Guid.CreateVersion7(), mandantId.Value, Data(Referenz, zeile.Buchungsdatum, zeile.Buchungsdatum), Herkunft.Bank, durch);
        context.Add(ausBank);
        context.Add(Bankzuordnung.Create(Guid.CreateVersion7(), mandantId.Value, zeile.Id, ausBank.Id, null, zeile.Betrag, false, null, null, durch));
        zeile.Zuordnen(durch);

        // Later: the invoice from its document, its number with leading zeros, not paid – the second Buchung of the same case.
        var ausBeleg = Buchung.Record(Guid.CreateVersion7(), mandantId.Value, Data(Belegnummer, new DateOnly(2026, 11, 17), null), Herkunft.Upload, durch);
        context.Add(ausBeleg);
        await context.SaveChangesAsync(cancellationToken);

        var dokument = DemoBelegeSeeder.Invoice(
            Partner,
            "Werkstattgasse 2, 4600 Wels",
            $"Rechnung {Belegnummer}",
            "Rechnungsdatum 17.11.2026 · zahlbar binnen 14 Tagen",
            [("Fehlersuche Wechselrichter, Ersatzsicherung", "108,25")],
            "108,25",
            "21,65",
            "129,90");
        var hochgeladen = await scope.ServiceProvider.GetRequiredService<IBelegService>()
            .UploadAsync(new BelegUpload(new MemoryStream(dokument), "Rechnung-0000482915.pdf", Herkunft.Upload, ausBeleg.Id), cancellationToken);
        if (hochgeladen.Beleg is null)
        {
            throw new InvalidOperationException("The demo document of the duplicate pair was not stored; see the test of the demo data.");
        }
    }
}
