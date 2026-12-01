using System.Globalization;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Demo mode only: gives the fictitious „Sonnenstrom Muster GesbR“ a believable business year 2026 –
/// monthly feed-in credit notes and grid invoices, insurance, phone, bank, a repair, a new inverter,
/// a cancelled and replaced invoice and a few cash receipts. The same Buchungen the accepted prototype
/// showed; every name, number and amount is invented. Runs once: a Mandant with Buchungen is left alone.
/// </summary>
/// <remarks>
/// All Buchungen are confirmed by the demo user (Geprueft). The prototype showed the first three
/// quarters as reported; reporting is the next stage, so nothing is reported here. Cash receipts
/// count as paid on their day; one phone bill is still open, to show an unpaid Buchung.
/// </remarks>
internal static class DemoBuchungenSeeder
{
    public const string MandantName = "Sonnenstrom Muster GesbR";

    private static readonly string[] Monatsnamen =
        ["Jänner", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    // Fed-in kWh per month (Jänner … September) at the two meters and the price per kWh.
    private static readonly int[] KwhWiese = [520, 980, 1890, 2560, 2980, 3120, 3210, 2840, 2010];
    private static readonly int[] KwhHaus = [90, 210, 480, 690, 820, 860, 900, 780, 540];
    private static readonly decimal[] PreisJeKwh = [0.1012m, 0.0954m, 0.0821m, 0.0698m, 0.0612m, 0.0587m, 0.0645m, 0.0703m, 0.0789m];

    public static async Task SeedAsync(IServiceProvider services, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandant = await context.Mandanten.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Name == MandantName, cancellationToken);
        if (mandant is null)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant.Id);
        if (await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(cancellationToken))
        {
            return;
        }

        var books = new Builder(
            mandant.Id,
            await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(partner => partner.Name, partner => partner.Id, cancellationToken),
            await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Name, kategorie => kategorie.Id, cancellationToken),
            await context.Set<TechnischeAnlage>().AsNoTracking().ToDictionaryAsync(anlage => anlage.Name, anlage => anlage.Id, cancellationToken),
            new Confirmation(DemoUser.Id, now));

        Fill(books);
        context.AddRange(books.Buchungen);
        await context.SaveChangesAsync(cancellationToken);
    }

    private static void Fill(Builder books)
    {
        // The credit for December 2025, paid on 12 January: a recurring payment within 15 days of the turn of the year.
        // It counts in 2026, the year of payment, until someone assigns it to 2025 on the page of the
        // Einnahmen-Ausgaben-Rechnung.
        books.Einnahme("Stromabnehmer Muster AG", "GS-2025-1201", Day(1, 5), leistung: new DateOnly(2025, 12, 31), zahlung: Day(1, 12), anlage: "PV Tracker")
            .Position("Einspeisung Dezember 2025, Musterwiese", "Einspeisung", 48.96m, "RC")
            .Book();

        for (var monat = 1; monat <= 9; monat++)
        {
            Gutschrift(books, monat, wiese: true);
            Gutschrift(books, monat, wiese: false);
            Netzrechnung(books, monat);
        }

        books.Ausgabe("Versicherung Muster AG", "POL-47-0815/2026", Day(1, 15), zahlung: Day(2, 1), herkunft: Herkunft.Upload)
            .Position("Allgefahrenversicherung PV-Anlagen 2026", "Versicherung", 486.20m, "VSt0")
            .Book();
        DateOnly[] quartalsbeginn = [Day(1, 2), Day(4, 1), Day(7, 1)];
        DateOnly[] quartalsende = [Day(3, 31), Day(6, 30), Day(9, 30)];
        for (var quartal = 1; quartal <= 3; quartal++)
        {
            var beginn = quartalsbeginn[quartal - 1];
            var ende = quartalsende[quartal - 1];
            books.Ausgabe("Versicherung Muster AG", Text($"HP-2026-{quartal}"), beginn, zahlung: beginn, herkunft: Herkunft.Bank)
                .Position(Text($"Betriebshaftpflicht {quartal}. Quartal 2026"), "Versicherung", 89.40m, "VSt0")
                .Book();

            // The last phone bill is still open: the debit comes with the next statement.
            books.Ausgabe("Mobilfunk Muster AG", Text($"MF-{7711 + quartal}"), ende, zahlung: quartal < 3 ? ende.AddDays(14) : null)
                .Begruendung("Das Handy wird auch privat genutzt; geschätzter Privatanteil 40 %.")
                .Position(Text($"Mobilfunk und Datentarif {quartal}. Quartal 2026"), "Telefon und Internet", 59.85m, "VSt20", privatanteil: 40m)
                .Book();
            books.Ausgabe("Musterbank AG", Text($"KA-2026-{quartal}"), ende, zahlung: ende, herkunft: Herkunft.Bank)
                .Position(Text($"Kontoführung {quartal}. Quartal 2026"), "Bankspesen", 18.60m, "VSt0")
                .Book();
        }

        books.Ausgabe("Monitoring Muster GmbH", "MM-2026-0117", Day(1, 20), zahlung: Day(1, 20), zahlungsweg: Zahlungsweg.PrivatAusgelegt, anlage: "PV Tracker")
            .Begruendung("Mit der privaten Kreditkarte von Anna Muster bezahlt.")
            .Position("Monitoring-Portal Jahreslizenz 2026", "Büro und Verwaltung", 99m, "VSt20")
            .Book();
        books.Ausgabe("Steuerberatung Muster KG", "SB-2026-031", Day(3, 18), zahlung: Day(3, 30))
            .Position("Jahresabschluss und Erklärungen 2025", "Steuerberatung", 1150m, "VSt20")
            .Book();
        books.Ausgabe("Modulreinigung Beispiel e.U.", "MR-26-014", Day(5, 22), leistung: Day(5, 20), zahlung: Day(6, 2), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Reinigung Trackermodule", "Wartung und Reinigung", 380m, "VSt20")
            .Book();
        books.Ausgabe("Elektro Probe", "RE-2026-0142", Day(6, 18), leistung: Day(6, 12), zahlung: Day(6, 30), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Überspannungsableiter Typ 2, 2 Stück", "Instandhaltung", 184m, "VSt20")
            .Position("Arbeitszeit 2,5 Stunden", "Instandhaltung", 162.50m, "VSt20")
            .Book();
        books.Ausgabe("Solartechnik Muster GmbH", "SM-2026-1088", Day(8, 18), zahlung: Day(8, 28), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Wechselrichter 15 kW, Ersatz für den Tracker", "Anlagenzugang", 2890m, "VSt20")
            .Book();
        books.Einnahme("Elektro Probe", "AR-2026-001", Day(9, 2), zahlung: Day(9, 9), herkunft: Herkunft.Manuell)
            .Position("Verkauf Altgerät Wechselrichter", "Sonstige Erlöse", 150m, "USt20")
            .Book();
        var falsch = books.Ausgabe("Elektro Probe", "RE-2026-0231", Day(9, 24), leistung: Day(9, 22), zahlung: Day(10, 2), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Fehlersuche Stringausfall, 4 Stunden", "Instandhaltung", 260m, "VSt20")
            .Position("Steckverbinder MC4, 10 Paar", "Instandhaltung", 48m, "VSt20")
            .Book();

        // The invoice with the wrong hourly rate is cancelled and replaced; the original stays as it was.
        books.Storno(falsch, Day(10, 14), "Falscher Stundensatz verrechnet; ersetzt durch RE-2026-0262.");
        books.Ausgabe("Elektro Probe", "RE-2026-0262", Day(10, 14), zahlung: Day(10, 20), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Fehlersuche Stringausfall, 4 Stunden", "Instandhaltung", 232m, "VSt20")
            .Position("Steckverbinder MC4, 10 Paar", "Instandhaltung", 48m, "VSt20")
            .Book();
        books.Ausgabe("Gasthaus Zur Musterlinde", "Bon 2026-1008-17", Day(10, 8), zahlung: Day(10, 8), zahlungsweg: Zahlungsweg.Bar, herkunft: Herkunft.Foto)
            .Begruendung("Arbeitsessen mit dem Elektriker nach der Herbstwartung.")
            .Position("Speisen", "Bewirtung", 38.18m, "VSt10")
            .Position("Getränke", "Bewirtung", 10.25m, "VSt20")
            .Book();
        books.Ausgabe("Modulreinigung Beispiel e.U.", "MR-26-031", Day(10, 21), zahlung: Day(10, 21), zahlungsweg: Zahlungsweg.Bar, herkunft: Herkunft.Manuell, anlage: "PV Dach")
            .Begruendung("Rechnung folgt per Post.")
            .Position("Reinigung Dachmodule", "Wartung und Reinigung", 160m, "VSt20")
            .Book();
        books.Ausgabe("Baumarkt Beispiel GmbH", "Kassenbon 4411-0611", Day(11, 6), zahlung: Day(11, 6), zahlungsweg: Zahlungsweg.Bar, herkunft: Herkunft.Foto, anlage: "PV Tracker")
            .Position("Kabelbinder UV-beständig, Schrauben", "Kleinmaterial", 24.90m, "VSt20")
            .Book();

        // An innergemeinschaftlicher Erwerb: parts from a supplier in Germany, invoiced without Umsatzsteuer to the UID of the
        // business. The Erwerbsteuer is reported in 072 and deducted again in 065; the Zahllast does not change.
        books.Ausgabe("Solarteile Muster GmbH", "SM-DE-2026-4471", Day(10, 19), leistung: Day(10, 16), zahlung: Day(11, 3), herkunft: Herkunft.Upload, anlage: "PV Tracker")
            .Position("Steckverbinder und Solarkabel 6 mm²", "Kleinmaterial", 640.00m, "IGE20")
            .Book();

        // A geringwertiges Wirtschaftsgut: below 1.000 € net, so an expense of the year in its own line.
        books.Ausgabe("Baumarkt Beispiel GmbH", "Kassenbon 4411-0583", Day(10, 27), zahlung: Day(10, 27), zahlungsweg: Zahlungsweg.Bar, herkunft: Herkunft.Foto)
            .Position("Akku-Bohrschrauber mit zwei Akkus", "Geringwertige Wirtschaftsgüter", 289.90m, "VSt20")
            .Book();

        // Own work of the partners, kept for information only: no Vorsteuer, in no result, listed under „Nicht angesetzt“.
        books.Ausgabe("Beteiligte (privat bezahlt)", "EL-2026-08", Day(8, 22), zahlung: Day(8, 22), zahlungsweg: Zahlungsweg.PrivatAusgelegt, herkunft: Herkunft.Manuell, anlage: "PV Tracker")
            .Begruendung("Trackerreinigung in Eigenleistung, 8 Stunden zu 20 € – zur Information.")
            .Position("Trackerreinigung in Eigenleistung", "Eigenleistung der Beteiligten", 160.00m, "VSt0")
            .Book();
    }

    private static void Gutschrift(Builder books, int monat, bool wiese)
    {
        var kwh = (wiese ? KwhWiese : KwhHaus)[monat - 1];
        var netto = MoneyRounding.ToCents(kwh * PreisJeKwh[monat - 1]);
        books.Einnahme(
                "Stromabnehmer Muster AG",
                Text($"GS-2026-{monat:D2}{(wiese ? "01" : "02")}"),
                Day(monat + 1, 5),
                leistung: LastDay(monat),
                zahlung: Day(monat + 1, 12),
                anlage: wiese ? "PV Tracker" : "PV Dach")
            .Position(Text($"Einspeisung {Monatsnamen[monat - 1]} 2026, {(wiese ? "Musterwiese" : "Wohnhaus")}"), "Einspeisung", netto, "RC")
            .Book();
    }

    private static void Netzrechnung(Builder books, int monat)
    {
        var kwh = KwhWiese[monat - 1] + KwhHaus[monat - 1];
        books.Ausgabe("Netzbetreiber Beispiel GmbH", Text($"NB-2026-{100 + monat}"), Day(monat + 1, 3), leistung: LastDay(monat), zahlung: Day(monat + 1, 17))
            .Position(Text($"Messentgelt Einspeisung {Monatsnamen[monat - 1]} 2026"), "Netzkosten", 4.80m, "VSt20")
            .Position(Text($"Netzverlustentgelt {kwh} kWh"), "Netzkosten", MoneyRounding.ToCents(kwh * 0.0021m), "VSt20")
            .Book();
    }

    private static DateOnly Day(int month, int day) => new(2026, month, day);

    private static DateOnly LastDay(int month) => new(2026, month, DateTime.DaysInMonth(2026, month));

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>Collects the Buchungen; names of partners, Kategorien and Anlagen are those of the demo Stammdaten.</summary>
    private sealed class Builder(
        Guid mandantId,
        IReadOnlyDictionary<string, Guid> partner,
        IReadOnlyDictionary<string, Guid> kategorien,
        IReadOnlyDictionary<string, Guid> anlagen,
        Confirmation confirmation)
    {
        private static readonly Jahresregelwerk Regelwerk = Regelwerke.ForJahr(2026);

        public List<Buchung> Buchungen { get; } = [];

        public Entry Einnahme(string partnerName, string belegnummer, DateOnly beleg, DateOnly? leistung = null, DateOnly? zahlung = null, Herkunft herkunft = Herkunft.Email, string? anlage = null) =>
            new(this, BuchungArt.Einnahme, partnerName, belegnummer, beleg, leistung, zahlung, Zahlungsweg.Bank, herkunft, anlage);

        public Entry Ausgabe(
            string partnerName,
            string belegnummer,
            DateOnly beleg,
            DateOnly? leistung = null,
            DateOnly? zahlung = null,
            Zahlungsweg zahlungsweg = Zahlungsweg.Bank,
            Herkunft herkunft = Herkunft.Email,
            string? anlage = null) =>
            new(this, BuchungArt.Ausgabe, partnerName, belegnummer, beleg, leistung, zahlung, zahlungsweg, herkunft, anlage);

        public void Storno(Buchung original, DateOnly datum, string begruendung) =>
            Buchungen.Add(Buchung.Storno(Guid.CreateVersion7(), original, datum, original.Zahlungsdatum is null ? null : datum, begruendung, confirmation));

        internal Buchung Add(BuchungData data, Herkunft herkunft)
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, data, herkunft, confirmation);
            Buchungen.Add(buchung);
            return buchung;
        }

        internal Guid Partner(string name) => partner[name];

        internal Guid Kategorie(string name) => kategorien[name];

        internal Guid? Anlage(string? name) => name is null ? null : anlagen[name];

        /// <summary>Tax as calculated from the net amount, as the demo receipts print it.</summary>
        internal static decimal Steuer(string code, decimal netto) => Regelwerk.GetSteuerschluessel(code).CalculateUmsatzsteuer(netto);
    }

    private sealed class Entry(
        Builder books,
        BuchungArt art,
        string partnerName,
        string belegnummer,
        DateOnly beleg,
        DateOnly? leistung,
        DateOnly? zahlung,
        Zahlungsweg zahlungsweg,
        Herkunft herkunft,
        string? anlage)
    {
        private readonly List<BuchungPositionData> _positionen = [];
        private string? _begruendung;

        public Entry Begruendung(string text)
        {
            _begruendung = text;
            return this;
        }

        public Entry Position(string bezeichnung, string kategorie, decimal netto, string steuerschluessel, decimal? privatanteil = null)
        {
            var steuer = Builder.Steuer(steuerschluessel, netto);
            _positionen.Add(new BuchungPositionData(bezeichnung, books.Kategorie(kategorie), steuerschluessel, netto, steuer, netto + steuer, privatanteil));
            return this;
        }

        public Buchung Book() =>
            books.Add(
                new BuchungData(art, books.Partner(partnerName), belegnummer, beleg, leistung, zahlung, zahlungsweg, books.Anlage(anlage), _begruendung, _positionen),
                herkunft);
    }
}
