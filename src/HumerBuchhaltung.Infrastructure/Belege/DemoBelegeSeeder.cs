using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HumerBuchhaltung.Infrastructure.Belege.DemoBelegDocuments;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// Demo mode only: a handful of obviously fictitious Belege for the demo Mandant, stored through
/// the same <see cref="IBelegService"/> as a real upload. Four invoices and credit notes as PDF and two till
/// receipts as photos wait for the Belegprüfung; one more receipt, a private one, is discarded.
/// None is laid to a Buchung. Runs while the Mandant has no Beleg yet, so what a demo user
/// changed stays as it is.
/// </summary>
internal static class DemoBelegeSeeder
{
    public const string MandantName = "Sonnenstrom Muster GesbR";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        // A scope of its own: the Mandant opened here must not be the one some other seeding step works in.
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten.Where(mandant => mandant.Name == MandantName).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
        if (mandantId is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId.Value);
        if (await context.Set<Beleg>().AnyAsync(cancellationToken))
        {
            return;
        }

        var belege = scope.ServiceProvider.GetRequiredService<IBelegService>();
        foreach (var (fileName, herkunft, content) in Documents())
        {
            await belege.UploadAsync(new BelegUpload(new MemoryStream(content), fileName, herkunft, BuchungId: null), cancellationToken);
        }

        var privat = await belege.UploadAsync(new BelegUpload(new MemoryStream(Tankstelle()), "IMG_4711.png", Herkunft.Foto, BuchungId: null), cancellationToken);
        await belege.DiscardAsync(privat.Beleg!.Id, cancellationToken);
    }

    /// <summary>The demo documents that wait for the Belegprüfung, in the order they are uploaded.</summary>
    internal static IEnumerable<(string FileName, Herkunft Herkunft, byte[] Content)> Documents()
    {
        yield return ("Netzrechnung-2026-Q3.pdf", Herkunft.Upload, Invoice(
            "Netzbetreiber Beispiel GmbH",
            "Musterplatz 3, 4020 Linz",
            "Rechnung NB-2026-30418",
            "Rechnungsdatum 05.10.2026 · Leistung 01.07.–30.09.2026",
            [("Netznutzung Einspeisepunkt Musterwiese", "84,20"), ("Messentgelt Zähler", "12,60")],
            "96,80",
            "19,36",
            "116,16"));
        yield return ("Gutschrift-Einspeisung-Oktober.pdf", Herkunft.Upload, Invoice(
            "Stromabnehmer Muster AG",
            "Abnehmerstraße 5, 1010 Wien",
            "Gutschrift GS-2026-10-0077",
            "Datum 04.11.2026 · Leistung 01.10.–31.10.2026",
            [("Einspeisung 2.184 kWh à 0,1430 €", "312,31")],
            "312,31",
            "0,00",
            "312,31"));
        yield return ("Wartung-Wechselrichter.pdf", Herkunft.Upload, Invoice(
            "Elektro Probe",
            "Werkstattgasse 2, 4600 Wels",
            "Rechnung EP-2026-117",
            "Rechnungsdatum 14.08.2026 · Leistung 10.08.2026",
            [("Wartung Wechselrichter, Sichtprüfung", "250,00"), ("Kleinmaterial", "18,50")],
            "268,50",
            "53,70",
            "322,20"));
        // Waits in the Belegprüfung to show the recognition of a monthly credit note with Übergang der Steuerschuld.
        yield return ("Gutschrift-Einspeisung-November.pdf", Herkunft.Upload, Invoice(
            "Stromabnehmer Muster AG",
            "Abnehmerstraße 5, 1010 Wien · UID ATU87654321",
            "Gutschrift GS-2026-11-0077",
            "Datum 30.11.2026 · Leistung 01.11.–30.11.2026 · Anlage Musterwiese",
            [("Einspeisung Musterwiese 1.391 kWh à 0,1390 €", "193,35")],
            "193,35",
            "0,00",
            "193,35",
            "Die Steuerschuld geht auf den Leistungsempfänger über. Ihre UID: ATU12345678"));
        yield return ("IMG_4702.png", Herkunft.Foto, ReceiptPhoto(
        [
            "#BAUMARKT BEISPIEL",
            "MUSTERSTRASSE 1",
            "4000 MUSTERDORF",
            "--------------------------",
            "KABELBINDER 100 ST    6,90",
            "ISOLIERBAND 2 ST      5,80",
            "SICHERUNG 16A         4,20",
            "--------------------------",
            "SUMME EUR            16,90",
            "DARIN 20% MWST        2,82",
            "03.11.2026  14:22",
            string.Empty,
            "*** BEISPIELBELEG ***",
            "ERFUNDENE DATEN",
        ]));
        yield return ("IMG_4705.png", Herkunft.Foto, ReceiptPhoto(
        [
            "#ELEKTROHANDEL MUSTER",
            "BEISPIELGASSE 12",
            "4020 BEISPIELSTADT",
            "--------------------------",
            "MC4 STECKER 4 ST     23,60",
            "SOLARKABEL 10 M      29,90",
            "--------------------------",
            "SUMME EUR            53,50",
            "DARIN 20% MWST        8,92",
            "18.11.2026  09:47",
            string.Empty,
            "*** BEISPIELBELEG ***",
            "ERFUNDENE DATEN",
        ]));
    }

    /// <summary>The private receipt that is discarded right after upload.</summary>
    internal static byte[] Tankstelle() => ReceiptPhoto(
    [
        "#TANKSTELLE MUSTER",
        "BEISPIELWEG 7",
        "4020 BEISPIELSTADT",
        "--------------------------",
        "SUPER 95  32,15 L",
        "1,689 EUR/L          54,30",
        "--------------------------",
        "SUMME EUR            54,30",
        "DARIN 20% MWST        9,05",
        "21.11.2026  17:05",
        string.Empty,
        "*** BEISPIELBELEG ***",
        "ERFUNDENE DATEN",
    ]);

    /// <summary>
    /// An invoice or credit note on one A4 page, marked as an example all over. Addressed to <paramref name="empfaenger"/>
    /// (one line each, at most three), by default to the demo Mandant.
    /// </summary>
    internal static byte[] Invoice(
        string aussteller,
        string anschrift,
        string titel,
        string daten,
        IReadOnlyList<(string Text, string Netto)> zeilen,
        string netto,
        string umsatzsteuer,
        string brutto,
        string? hinweis = null,
        IReadOnlyList<string>? empfaenger = null)
    {
        empfaenger ??= [MandantName, "Musterweg 1, 4000 Musterdorf"];
        if (empfaenger.Count is 0 or > 3)
        {
            throw new ArgumentException("An invoice is addressed in one to three lines.", nameof(empfaenger));
        }

        var lines = new List<PdfLine>
        {
            new(56, 780, 18, aussteller, Bold: true),
            new(56, 762, 10, anschrift),
            new(56, 700, 10, "An"),
        };
        lines.AddRange(empfaenger.Select((zeile, index) => new PdfLine(56, 686 - (index * 14), 11, zeile)));
        lines.AddRange(
        [
            new(56, 620, 16, titel, Bold: true),
            new(56, 602, 10, daten),
            new(56, 560, 10, "Bezeichnung", Bold: true),
            new(470, 560, 10, "Netto €", Bold: true),
        ]);
        var y = 538f;
        foreach (var (text, betrag) in zeilen)
        {
            lines.Add(new PdfLine(56, y, 11, text));
            lines.Add(new PdfLine(470, y, 11, betrag));
            y -= 20;
        }

        y -= 16;
        lines.Add(new PdfLine(330, y, 11, "Summe netto"));
        lines.Add(new PdfLine(470, y, 11, netto));
        lines.Add(new PdfLine(330, y - 18, 11, "Umsatzsteuer"));
        lines.Add(new PdfLine(470, y - 18, 11, umsatzsteuer));
        lines.Add(new PdfLine(330, y - 40, 12, "Gesamt €", Bold: true));
        lines.Add(new PdfLine(470, y - 40, 12, brutto, Bold: true));
        if (hinweis is not null)
        {
            lines.Add(new PdfLine(56, y - 80, 10, hinweis));
        }

        lines.Add(new PdfLine(56, 120, 14, "BEISPIELBELEG – erfundene Daten, keine echte Rechnung", Bold: true));
        lines.Add(new PdfLine(56, 102, 9, "Erzeugt vom Demo-Modus der Humer Buchhaltung."));
        return Pdf(lines, [574, 552, y + 14, y - 26]);
    }
}
