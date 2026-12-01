using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>One record of every kind of the Fahrtenliste and the Eigenverbrauch, in the states that matter. Fictitious.</summary>
internal sealed record SampleFahrten(
    Person Fahrer,
    Strecke Strecke,
    Fahrt Offen,
    Fahrt Uebernommen,
    FahrtenJahresuebernahme Uebernahme,
    EigenverbrauchJahr Eigenverbrauch);

internal static class FahrtenSamples
{
    /// <summary>
    /// A route and a trip of 2026 (open), a trip of 2025 with the transfer of 2025 and its Buchung, and the
    /// Eigenverbrauch 2026 of the site of the sample plant, taken over with its Buchung: two sources for
    /// Zukauf (the second chosen), Erzeugung, Verkauf, and two invoices of the supplier, one with its Beleg.
    /// </summary>
    public static async Task<SampleFahrten> AddAsync(AppDbContext context, SampleBooks books)
    {
        var stammdaten = books.Stammdaten;
        var mandantId = stammdaten.MandantId;
        var fahrer = Person.Create(Guid.CreateVersion7(), mandantId, new PersonData("Anna", "Probe", null, null, null, null, null, null, null, null));
        var strecke = Strecke.Create(Guid.CreateVersion7(), mandantId, new StreckeData("Wohnhaus – Musterwiese", "Musterweg 1, 4000 Musterdorf", "Feldweg, 4001 Beispielort", 8.4m, true, "Zu den Trackern"));
        var offen = Fahrt.Create(
            Guid.CreateVersion7(),
            mandantId,
            Fahrt.MitStrecke(new FahrtData(new DateOnly(2026, 6, 12), null, null, null, null, false, "Überspannungsableiter eingebaut", fahrer.Id, 1, "Bernd Beispiel", "Mit dem Elektriker"), strecke, false),
            BuchhaltungSamples.ByTester.At);
        var uebernommen = Fahrt.Create(
            Guid.CreateVersion7(),
            mandantId,
            new FahrtData(new DateOnly(2025, 11, 20), null, "Musterweg 1", "Gewerbepark 7", 6.3m, true, "Schrauben gekauft", fahrer.Id, 0, null, null),
            BuchhaltungSamples.ByTester.At);
        context.AddRange(fahrer, strecke, offen, uebernommen);
        await context.SaveChangesAsync();

        var auswertung = Fahrtenliste.Auswerten(2025, Regelwerke.ForJahr(2025).Kilometergeld, [FahrtPosten.Of(uebernommen)]);
        var fahrtenBuchung = Buchung.Record(
            Guid.CreateVersion7(),
            mandantId,
            new BuchungData(
                BuchungArt.Ausgabe,
                stammdaten.Partner.Id,
                FahrtenJahresuebernahme.Belegnummer(2025),
                new DateOnly(2025, 12, 31),
                new DateOnly(2025, 12, 31),
                new DateOnly(2025, 12, 31),
                Zahlungsweg.PrivatAusgelegt,
                null,
                "Aus der Fahrtenliste 2025 übernommen",
                [new BuchungPositionData("Kilometergeld laut Fahrtenliste 2025", stammdaten.Ausgabe.Id, "VSt0", auswertung.Summe.Betrag, 0m, auswertung.Summe.Betrag, null)]),
            Herkunft.Manuell,
            BuchhaltungSamples.ByTester);
        var eigenverbrauchBuchung = Buchung.Record(
            Guid.CreateVersion7(),
            mandantId,
            new BuchungData(
                BuchungArt.Einnahme,
                stammdaten.Partner.Id,
                "Eigenverbrauch 2026",
                new DateOnly(2026, 12, 31),
                new DateOnly(2026, 12, 31),
                new DateOnly(2026, 12, 31),
                Zahlungsweg.PrivatAusgelegt,
                null,
                null,
                [new BuchungPositionData("Eigenverbrauch 2026", stammdaten.Einnahme.Id, "RC", 330.00m, 0m, 330.00m, null)]),
            Herkunft.Manuell,
            BuchhaltungSamples.ByTester);

        var eigenverbrauch = EigenverbrauchJahr.Create(
            Guid.CreateVersion7(),
            mandantId,
            2026,
            stammdaten.Anlage.StandortId,
            EigenverbrauchJahrData.Standard with { Note = "Hauszähler" });
        var zaehler = new EigenverbrauchQuelleData(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 3_200m, 41_250.5m, 44_450.5m, new DateOnly(2026, 1, 2), new DateOnly(2027, 1, 2), null);
        eigenverbrauch.AddQuelle(Guid.CreateVersion7(), zaehler);
        var rechnungen = eigenverbrauch.AddQuelle(Guid.CreateVersion7(), zaehler with { Art = EigenverbrauchQuellenArt.Lieferantenrechnungen, Kwh = 3_180m, ZaehlerstandBeginn = null, ZaehlerstandEnde = null, Note = "Summe der Rechnungen" });
        eigenverbrauch.WaehleQuelle(rechnungen.Id);
        eigenverbrauch.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Erzeugung, EigenverbrauchQuellenArt.Wechselrichterportal, 6_100m, null, null, null, null, null));
        eigenverbrauch.AddQuelle(Guid.CreateVersion7(), new EigenverbrauchQuelleData(EigenverbrauchMenge.Verkauf, EigenverbrauchQuellenArt.Netzbetreiber, 3_900m, null, null, null, null, null));
        eigenverbrauch.AddRechnungszeile(Guid.CreateVersion7(), new EigenverbrauchRechnungszeileData(new DateOnly(2025, 11, 1), new DateOnly(2026, 5, 31), stammdaten.Partner.Id, 1_700.5m, 255.08m, null, books.Beleg.Id, "Jahresabrechnung"));
        eigenverbrauch.AddRechnungszeile(Guid.CreateVersion7(), new EigenverbrauchRechnungszeileData(new DateOnly(2026, 6, 1), new DateOnly(2026, 12, 31), stammdaten.Partner.Id, 1_479.5m, 221.92m, books.Reported.Id, null, null));
        context.AddRange(fahrtenBuchung, eigenverbrauchBuchung, eigenverbrauch);
        await context.SaveChangesAsync();

        var uebernahme = FahrtenJahresuebernahme.Create(Guid.CreateVersion7(), mandantId, auswertung, fahrtenBuchung.Id, BuchhaltungSamples.ByTester);
        eigenverbrauch.Uebernehmen(new EigenverbrauchErgebnis(2_200m, 0.15m, 330.00m, 0m, 330.00m), eigenverbrauchBuchung.Id, BuchhaltungSamples.ByTester, "Musterwiese", _ => "Sonnendach Muster GmbH");
        eigenverbrauch.AnhangAblegen("eigenverbrauch-2026-anhang.pdf");
        context.Add(uebernahme);
        await context.SaveChangesAsync();

        return new SampleFahrten(fahrer, strecke, offen, uebernommen, uebernahme, eigenverbrauch);
    }
}
