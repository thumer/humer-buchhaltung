using System.Globalization;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static HumerBuchhaltung.Infrastructure.Belege.DemoBelegDocuments;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <summary>
/// Demo mode only: what „Anna Muster privat“ paid for her work in 2025 and 2026, so that the Ausfüllhilfe of the
/// Arbeitnehmerveranlagung has something to show – the standard Kategorien, books and a course, union fees, Kirchenbeitrag and
/// donations, a monitor below the limit with a private share, an office chair above the yearly maximum (carried into 2026), a
/// small fee besides the wage, a refund of course fees, and a laptop above the limit in the Anlagenverzeichnis with a private
/// share, depreciated over three years. Every name and amount is invented. Nothing is marked as submitted: 2025 stays open.
/// </summary>
/// <remarks>
/// The standard Kategorien come from <see cref="IVeranlagungService.StandardkategorienAsync"/>, the Belege through
/// <see cref="IBelegService"/> as a real upload; one donation of 2025 has none. Runs once per demo database: once the
/// change log names a Buchung of the Mandant, nothing is added, also after everything was deleted.
/// </remarks>
internal static class DemoVeranlagungSeeder
{
    private const string Steuerfrei = "VSt0";

    // A person without Unternehmer status has no key of its own for an Einnahme; 20 % with 0,00 € Umsatzsteuer feeds no UVA,
    // since a Privatperson makes none.
    private const string Einnahme = "USt20";

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten
            .Where(mandant => mandant.Name == DemoLohnzettelSeeder.MandantName)
            .Select(mandant => (Guid?)mandant.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (mandantId is not { } id)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(id);
        if (await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(Buchung), cancellationToken)
            || await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(cancellationToken))
        {
            return;
        }

        await scope.ServiceProvider.GetRequiredService<IVeranlagungService>().StandardkategorienAsync(cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Name, kategorie => kategorie.Id, cancellationToken);
        var books = new Builder(id, kategorien, new Confirmation(DemoUser.Id, now));

        // 2025: a whole year with Telearbeit (80 days on the Lohnzettel).
        books.Ausgabe("Buchhandlung Beispiel", "BB-2025-0314", Day(2025, 3, 14), "Fachbuch Projektmanagement", "Fachliteratur", 49.90m);
        books.Ausgabe("Bildungsinstitut Muster", "BI-2025-118", Day(2025, 5, 20), "Online-Kurs Datenanalyse", "Fortbildung", 390.00m);
        books.Ausgabe("Gewerkschaft Beispiel", "GB-2025-MB", Day(2025, 1, 31), "Mitgliedsbeitrag 2025", "Gewerkschaft und Berufsverbände", 156.00m);
        books.Ausgabe("Pfarre Musterdorf", "KB-2025", Day(2025, 4, 30), "Kirchenbeitrag 2025", "Kirchenbeitrag", 280.00m);
        books.Ausgabe("Hilfswerk Beispiel", "SP-2025-12", Day(2025, 12, 12), "Spende Winterhilfe", "Spenden", 100.00m, beleg: false);
        books.Ausgabe("Elektronikmarkt Beispiel GmbH", "EM-2025-0211", Day(2025, 2, 11), "Bildschirm 27 Zoll", "Digitale Arbeitsmittel", 279.00m, privatanteil: 40m);
        books.Ausgabe("Möbelhaus Muster", "MM-2025-0403", Day(2025, 4, 3), "Bürodrehstuhl ergonomisch", "Ergonomisches Mobiliar", 489.00m);
        books.Einnahme("Verlag Muster", "VM-H-2025-07", Day(2025, 7, 15), "Honorar Fachartikel", "Nebeneinkünfte", 450.00m);
        var laptop = books.Ausgabe("Elektronikmarkt Beispiel GmbH", "EM-2025-0908", Day(2025, 9, 8), "Notebook 14 Zoll", VeranlagungStandardkategorien.AnschaffungArbeitsmittel, 1_349.00m);

        // 2026: the chair of 2025 is carried forward; the employer refunds part of a course.
        books.Ausgabe("Buchhandlung Beispiel", "BB-2026-0122", Day(2026, 1, 22), "Fachbuch Datenbanken", "Fachliteratur", 64.50m);
        books.Ausgabe("Bildungsinstitut Muster", "BI-2026-044", Day(2026, 3, 2), "Abendkurs Englisch für den Beruf", "Fortbildung", 480.00m);
        books.Einnahme("Muster Software GmbH", "MS-ERST-2026-03", Day(2026, 4, 10), "Kostenersatz Abendkurs", "Erstattung Fortbildung", 200.00m);
        books.Ausgabe("Gewerkschaft Beispiel", "GB-2026-MB", Day(2026, 1, 30), "Mitgliedsbeitrag 2026", "Gewerkschaft und Berufsverbände", 156.00m);
        books.Ausgabe("Pfarre Musterdorf", "KB-2026", Day(2026, 4, 30), "Kirchenbeitrag 2026", "Kirchenbeitrag", 290.00m);
        books.Ausgabe("Hilfswerk Beispiel", "SP-2026-06", Day(2026, 6, 6), "Spende Hochwasserhilfe", "Spenden", 120.00m);
        books.Einnahme("Verlag Muster", "VM-H-2026-05", Day(2026, 5, 18), "Honorar Fachartikel", "Nebeneinkünfte", 380.00m);
        // Not paid yet: it counts in no year until the Zahlungsdatum is entered, and the page says so.
        books.Ausgabe("Buchhandlung Beispiel", "BB-2026-1120", Day(2026, 11, 20), "Fachzeitschrift Jahresabo", "Fachliteratur", 89.00m, bezahlt: false);
        // Under the limit for geringwertige Wirtschaftsgüter, but kept as work equipment: deducted at once instead of by a plan,
        // and its Buchung does not count a second time.
        var headset = books.Ausgabe("Elektronikmarkt Beispiel GmbH", "EM-2026-0915", Day(2026, 9, 15), "Headset mit Mikrofon", "Digitale Arbeitsmittel", 129.00m);

        context.AddRange(books.Partner.Values);
        context.AddRange(books.Buchungen.Select(entry => entry.Buchung));
        context.Add(Wirtschaftsgut.Create(
            Guid.CreateVersion7(),
            id,
            new WirtschaftsgutData(
                "Notebook 14 Zoll",
                TechnischeAnlageId: null,
                LieferantId: laptop.Buchung.GeschaeftspartnerId,
                Anschaffungsdatum: Day(2025, 9, 8),
                Inbetriebnahme: Day(2025, 9, 8),
                Anschaffungskosten: 1_349.00m,
                NutzungsdauerJahre: 3,
                BuchungId: laptop.Buchung.Id,
                Uebernahme: null,
                Note: "Auch privat genutzt; geschätzter Privatanteil 20 %.",
                PrivatanteilProzent: 20m,
                VeranlagungZeile: Domain.Regelwerk.VeranlagungZeile.DigitaleArbeitsmittel.ToString())));
        context.Add(Wirtschaftsgut.Create(
            Guid.CreateVersion7(),
            id,
            new WirtschaftsgutData(
                "Headset mit Mikrofon",
                TechnischeAnlageId: null,
                LieferantId: headset.Buchung.GeschaeftspartnerId,
                Anschaffungsdatum: Day(2026, 9, 15),
                Inbetriebnahme: Day(2026, 9, 15),
                Anschaffungskosten: 129.00m,
                NutzungsdauerJahre: 3,
                BuchungId: headset.Buchung.Id,
                Uebernahme: null,
                Note: null,
                PrivatanteilProzent: 0m,
                VeranlagungZeile: Domain.Regelwerk.VeranlagungZeile.DigitaleArbeitsmittel.ToString())));
        await context.SaveChangesAsync(cancellationToken);

        var belege = scope.ServiceProvider.GetRequiredService<IBelegService>();
        foreach (var entry in books.Buchungen.Where(entry => entry.MitBeleg))
        {
            var buchung = entry.Buchung;
            var datei = Beleg(entry.Partner, buchung.Belegnummer, buchung.Belegdatum, entry.Text, buchung.Positionen.Sum(position => position.Brutto));
            await belege.UploadAsync(new BelegUpload(new MemoryStream(datei), $"{buchung.Belegnummer}.pdf", Herkunft.Upload, buchung.Id), cancellationToken);
        }
    }

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    /// <summary>A receipt on one A4 page, addressed to the fictitious person and marked as an example all over.</summary>
    private static byte[] Beleg(string aussteller, string nummer, DateOnly datum, string text, decimal betrag)
    {
        var euro = betrag.ToString("#,##0.00", CultureInfo.GetCultureInfo("de-AT"));
        return Pdf(
            [
                new PdfLine(56, 780, 18, aussteller, Bold: true),
                new PdfLine(56, 700, 10, "An"),
                new PdfLine(56, 686, 11, "Anna Muster, Musterweg 2, 4000 Musterdorf"),
                new PdfLine(56, 620, 16, $"Beleg {nummer}", Bold: true),
                new PdfLine(56, 602, 10, $"Datum {datum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}"),
                new PdfLine(56, 560, 11, text),
                new PdfLine(400, 560, 11, $"{euro} €"),
                new PdfLine(330, 520, 12, "Gesamt €", Bold: true),
                new PdfLine(470, 520, 12, euro, Bold: true),
                new PdfLine(56, 120, 14, "BEISPIELBELEG – erfundene Daten, keine echte Rechnung", Bold: true),
                new PdfLine(56, 102, 9, "Erzeugt vom Demo-Modus der Humer Buchhaltung."),
            ],
            [574, 552, 534]);
    }

    private sealed record Eintrag(Buchung Buchung, string Partner, string Text, bool MitBeleg);

    /// <summary>Collects partners and Buchungen; every Buchung is confirmed by the demo user and, unless said otherwise, paid on its day.</summary>
    private sealed class Builder(Guid mandantId, IReadOnlyDictionary<string, Guid> kategorien, Confirmation confirmation)
    {
        public Dictionary<string, Geschaeftspartner> Partner { get; } = [];

        public List<Eintrag> Buchungen { get; } = [];

        public Eintrag Ausgabe(string partner, string nummer, DateOnly tag, string text, string kategorie, decimal betrag, decimal? privatanteil = null, bool beleg = true, bool bezahlt = true) =>
            Add(BuchungArt.Ausgabe, partner, nummer, tag, text, kategorie, betrag, Steuerfrei, privatanteil, beleg, bezahlt);

        public Eintrag Einnahme(string partner, string nummer, DateOnly tag, string text, string kategorie, decimal betrag) =>
            Add(BuchungArt.Einnahme, partner, nummer, tag, text, kategorie, betrag, DemoVeranlagungSeeder.Einnahme, null, true, true);

        private Eintrag Add(BuchungArt art, string partner, string nummer, DateOnly tag, string text, string kategorie, decimal betrag, string schluessel, decimal? privatanteil, bool beleg, bool bezahlt)
        {
            var position = new BuchungPositionData(text, kategorien[kategorie], schluessel, betrag, 0m, betrag, privatanteil);
            var data = new BuchungData(art, PartnerId(partner), nummer, tag, null, bezahlt ? tag : null, Zahlungsweg.Bank, null, null, [position]);
            var eintrag = new Eintrag(Buchung.Record(Guid.CreateVersion7(), mandantId, data, Herkunft.Manuell, confirmation), partner, text, beleg);
            Buchungen.Add(eintrag);
            return eintrag;
        }

        private Guid PartnerId(string name)
        {
            if (!Partner.TryGetValue(name, out var partner))
            {
                partner = Geschaeftspartner.Create(
                    Guid.CreateVersion7(),
                    mandantId,
                    new GeschaeftspartnerData(name, null, null, null, null, "AT", IsCustomer: false, IsSupplier: true, null, [], [], null, null));
                Partner[name] = partner;
            }

            return partner.Id;
        }
    }
}
