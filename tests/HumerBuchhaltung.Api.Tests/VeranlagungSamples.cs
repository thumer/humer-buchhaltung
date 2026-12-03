using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Records of the Arbeitnehmerveranlagung in the states that matter. Fictitious.</summary>
internal static class VeranlagungSamples
{
    /// <summary>
    /// Fictitious Lohnzettel figures of one employer for a whole year: the Kennzahlen 210 to 260, Pendlerpauschale,
    /// Pendlereuro and Homeoffice days with the Pauschale of the employer.
    /// </summary>
    public static LohnzettelData Arbeitgeber(int jahr = 2025, Guid? belegId = null, string stelle = "Beispiel Werkstätten GmbH") =>
        new(
            jahr,
            stelle,
            LohnzettelArt.Arbeitgeber,
            new DateOnly(jahr, 1, 1),
            new DateOnly(jahr, 12, 31),
            Bruttobezuege: 41_250.00m,
            SteuerfreieBezuege: 310.00m,
            SonstigeBezuege: 5_890.00m,
            SvBeitraegeSonstigeBezuege: 1_006.19m,
            SvBeitraegeLaufendeBezuege: 6_040.52m,
            UebrigeAbzuege: 372.00m,
            SteuerpflichtigeBezuege: 28_637.48m,
            AnrechenbareLohnsteuer: 3_871.25m,
            Pendlerpauschale: 372.00m,
            Pendlereuro: 24.00m,
            HomeofficeTage: 42,
            HomeofficePauschaleArbeitgeber: 126.00m,
            BelegId: belegId,
            Notiz: "Ausdruck vom Februar.");

    /// <summary>
    /// A Lohnzettel with its PDF (a Beleg that waited in the Belegprüfung and is zugeordnet now) and one of a health
    /// insurance without a PDF, both in <paramref name="mandantId"/>; the settings of 2025, its Einreichung and a correction
    /// that was taken back.
    /// </summary>
    public static async Task AddAsync(AppDbContext context, Guid mandantId)
    {
        var pdf = Beleg.Create(
            Guid.CreateVersion7(),
            mandantId,
            Guid.NewGuid().ToString("N"),
            "Lohnzettel 2025.pdf",
            "application/pdf",
            31_408,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())),
            Herkunft.Upload,
            null,
            BuchhaltungSamples.ByTester.At);
        var mitPdf = Lohnzettel.Create(Guid.CreateVersion7(), mandantId, Arbeitgeber(belegId: pdf.Id), BuchhaltungSamples.ByTester.At);
        var krankengeld = Lohnzettel.Create(
            Guid.CreateVersion7(),
            mandantId,
            new LohnzettelData(
                2025,
                "Muster-Krankenkasse",
                LohnzettelArt.Krankenkasse,
                new DateOnly(2025, 10, 6),
                new DateOnly(2025, 10, 31),
                812.44m,
                null,
                null,
                null,
                null,
                null,
                812.44m,
                61.10m,
                null,
                null,
                null,
                null,
                null,
                null),
            BuchhaltungSamples.ByTester.At);
        context.AddRange(pdf, mitPdf, krankengeld);

        // The settings of a year, and the year marked as submitted with a correction that was taken back again.
        var einstellungen = VeranlagungJahr.Create(Guid.CreateVersion7(), mandantId, 2025, new VeranlagungJahrData(120.00m, false, "Vortrag laut Bescheid 2024"));
        einstellungen.Change(new VeranlagungJahrData(120.00m, true, "Vortrag laut Bescheid 2024"));
        var summen = new LohnzettelSummen(2, 29_449.92m, 3_932.35m, 372.00m, 24.00m);
        var eingereicht = VeranlagungEinreichung.Create(
            Guid.CreateVersion7(),
            mandantId,
            2025,
            new DateOnly(2026, 3, 20),
            [
                new VeranlagungEinreichungZeile(nameof(Domain.Regelwerk.VeranlagungZeile.DigitaleArbeitsmittel), "169", 167.40m, 41.40m),
                new VeranlagungEinreichungZeile(nameof(Domain.Regelwerk.VeranlagungZeile.Spenden), null, 0m, 100.00m),
            ],
            summen,
            189.00m,
            null,
            BuchhaltungSamples.ByTester);
        var berichtigung = VeranlagungEinreichung.Create(
            Guid.CreateVersion7(),
            mandantId,
            2025,
            new DateOnly(2026, 4, 2),
            [new VeranlagungEinreichungZeile(nameof(Domain.Regelwerk.VeranlagungZeile.Fachliteratur), "720", 49.90m, 49.90m)],
            summen,
            189.00m,
            eingereicht,
            BuchhaltungSamples.ByTester);
        berichtigung.Zuruecknehmen("Berichtigung nicht abgeschickt.", BuchhaltungSamples.ByTester);
        context.AddRange(einstellungen, eingereicht, berichtigung);
        await context.SaveChangesAsync();
    }
}
