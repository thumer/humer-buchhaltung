using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Master data of a Mandant that the books refer to. Fictitious, like everything in the tests.</summary>
internal sealed record SampleStammdaten(Guid MandantId, Geschaeftspartner Partner, Kategorie Ausgabe, Kategorie Einnahme, TechnischeAnlage Anlage);

/// <summary>One record of every kind of the books, in the states that matter: reported, cancelled, taken over, disposed, corrected.</summary>
internal sealed record SampleBooks(
    SampleStammdaten Stammdaten,
    Buchung Reported,
    Buchung Storno,
    Buchung Open,
    Beleg Beleg,
    Wirtschaftsgut Wirtschaftsgut,
    UvaMeldung Meldung,
    UvaMeldung Berichtigung,
    Vorlage Vorlage);

internal static class BuchhaltungSamples
{
    public static readonly Confirmation ByTester = new(Guid.Parse("0193a5f0-0000-7000-8000-00000000c0de"), new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero));

    public static async Task<SampleStammdaten> AddStammdatenAsync(AppDbContext context, Guid mandantId)
    {
        var partner = Geschaeftspartner.Create(
            Guid.CreateVersion7(),
            mandantId,
            new GeschaeftspartnerData("Sonnendach Muster GmbH", null, "Beispielweg 1", "1010", "Wien", "AT", false, true, null, [], [], null, null));
        var ausgabe = Kategorie.Create(Guid.CreateVersion7(), mandantId, new KategorieData("Wartung", KategorieKind.Ausgabe, true, 10, [], null));
        var einnahme = Kategorie.Create(Guid.CreateVersion7(), mandantId, new KategorieData("Einspeisung", KategorieKind.Einnahme, true, 1, [], null));
        var standort = Standort.Create(Guid.CreateVersion7(), mandantId, new StandortData("Musterwiese", null, null, null, null));
        var anlage = TechnischeAnlage.Create(
            Guid.CreateVersion7(),
            mandantId,
            new TechnischeAnlageData(standort.Id, "Tracker Musterwiese", AnlageKind.Photovoltaik, 9.9m, null, Einspeisung.Volleinspeisung, new DateOnly(2023, 4, 1), null));
        context.AddRange(partner, ausgabe, einnahme, standort, anlage);
        await context.SaveChangesAsync();
        return new SampleStammdaten(mandantId, partner, ausgabe, einnahme, anlage);
    }

    public static BuchungData Wartung(SampleStammdaten stammdaten, string belegnummer = "WR-2026-117") =>
        new(
            BuchungArt.Ausgabe,
            stammdaten.Partner.Id,
            belegnummer,
            new DateOnly(2026, 8, 14),
            new DateOnly(2026, 8, 10),
            new DateOnly(2026, 8, 20),
            Zahlungsweg.Bank,
            stammdaten.Anlage.Id,
            "Jährliche Wartung",
            [
                new BuchungPositionData("Wartung Wechselrichter", stammdaten.Ausgabe.Id, "VSt20", 250.00m, 50.00m, 300.00m, null),
                new BuchungPositionData(null, stammdaten.Ausgabe.Id, "VSt10", 40.00m, 4.00m, 44.00m, 12.5m),
            ]);

    /// <summary>Adds one record of each kind; the reported Buchung belongs to the first report.</summary>
    public static async Task<SampleBooks> AddBooksAsync(AppDbContext context, SampleStammdaten stammdaten)
    {
        var mandantId = stammdaten.MandantId;
        var reported = Buchung.Record(Guid.CreateVersion7(), mandantId, Wartung(stammdaten), Herkunft.Manuell, ByTester);
        var open = Buchung.Propose(
            Guid.CreateVersion7(),
            mandantId,
            Wartung(stammdaten, "WR-2026-201") with { Art = BuchungArt.Einnahme, Positionen = [new BuchungPositionData("Einspeisung Oktober", stammdaten.Einnahme.Id, "RC", 312.40m, 0m, 312.40m, null)] },
            Herkunft.Email,
            "Postfach-Import",
            ByTester.At);
        var meldung = UvaMeldung.Create(
            Guid.CreateVersion7(),
            mandantId,
            2026,
            MeldezeitraumArt.Quartal,
            3,
            new DateOnly(2026, 11, 14),
            [new("000", 0m), new("060", 54.00m), new("095", -54.00m)],
            -54.00m,
            "2026.1",
            ByTester);
        context.AddRange(reported, open, meldung);
        await context.SaveChangesAsync();

        reported.MarkGemeldet(meldung.Id);
        var berichtigung = UvaMeldung.Berichtigung(
            Guid.CreateVersion7(),
            meldung,
            new DateOnly(2026, 11, 28),
            [new("000", 0m), new("060", 54.01m), new("095", -54.01m)],
            -54.01m,
            "2026.1",
            ByTester);
        var storno = Buchung.Storno(Guid.CreateVersion7(), reported, new DateOnly(2026, 11, 29), null, "Doppelt verrechnet", ByTester);
        var beleg = Beleg.Create(
            Guid.CreateVersion7(),
            mandantId,
            Guid.NewGuid().ToString("N"),
            "Rechnung Wartung.pdf",
            "application/pdf",
            48_213,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())),
            Herkunft.Upload,
            null,
            ByTester.At);
        beleg.LinkTo(reported);
        var wirtschaftsgut = Wirtschaftsgut.Create(
            Guid.CreateVersion7(),
            mandantId,
            new WirtschaftsgutData(
                "Wechselrichter Musterwiese",
                stammdaten.Anlage.Id,
                stammdaten.Partner.Id,
                new DateOnly(2023, 3, 20),
                new DateOnly(2023, 4, 1),
                12_000.00m,
                10,
                null,
                new UebernahmeData(new DateOnly(2025, 12, 31), 8_400.00m, 3_600.00m),
                "Seriennummer am Gerät"));
        wirtschaftsgut.RecordAbgang(new AbgangData(new DateOnly(2026, 9, 30), AbgangArt.Verkauf, 1_500.00m, null));
        var vorlage = Vorlage.Create(
            Guid.CreateVersion7(),
            mandantId,
            new VorlageData("Gutschrift Einspeisung", BuchungArt.Einnahme, stammdaten.Partner.Id, stammdaten.Einnahme.Id, "RC", Rhythmus.Monatlich, 312.40m, Zahlungsweg.Bank, stammdaten.Anlage.Id, null, new DateOnly(2026, 1, 1), true, null));
        context.AddRange(berichtigung, storno, beleg, wirtschaftsgut, vorlage);
        await context.SaveChangesAsync();

        return new SampleBooks(stammdaten, reported, storno, open, beleg, wirtschaftsgut, meldung, berichtigung, vorlage);
    }
}
