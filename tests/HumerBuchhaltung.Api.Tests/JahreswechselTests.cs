using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The paths that run for the first time after the turn of the year 2026/2027, with the clock fixed to Monday, 4 January 2027:
/// the start page with the fourth quarter of 2026 still open and the first of 2027 running, a Buchung of January 2027, a
/// payment in January for a December Beleg (entered and from the Eingang), Fahrten and Eigenverbrauch of the new year, the
/// Eigenverbrauch of 2026 that can now be taken over, and the demo data. All values fictitious.
/// </summary>
[TestClass]
public sealed class JahreswechselTests
{
    private static readonly DateTimeOffset Today = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory { ConfigureTestServices = FixTheClock };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static void FixTheClock(IServiceCollection services)
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(new OffenePunkteTests.FixedTime(Today));
    }

    private static string?[] Fristen(JsonElement offen) =>
        [.. offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString())];

    [TestMethod]
    public async Task Startseite_AfterNewYear_ShowsTheFourthQuarterDueOn15February_AndTheFirstOf2027Running()
    {
        // Arrange: quarterly UVA from July 2026, the third quarter reported, a repair paid in November.
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" }));
        await books.BuchungAsync("Ausgabe", "WR-2026-130", "2026-11-10", "2026-11-12", books.Reparatur(380.00m, 76.00m));

        // Act
        var offen = await books.OffenePunkteAsync(2027);
        var jahr2027 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva?jahr=2027");
        var q1 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva/2027-Q1");
        var q4 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva/2026-Q4");

        // Assert: the old quarter is due on 15 February, not overdue; the new year has its rule set and its periods.
        CollectionAssert.AreEqual(new[] { "2026-Q4", "2027-Q1" }, Fristen(offen));
        Assert.AreEqual(("Uva", "UVA 4. Quartal 2026", "2027-02-15", 42, false, 2026, "2026-Q4"), OffenePunkteTests.Frist(offen.GetProperty("fristen")[0]));
        Assert.IsTrue(offen.GetProperty("fristen").EnumerateArray().All(frist => !frist.GetProperty("ueberfaellig").GetBoolean()), "Nothing is overdue on 4 January.");
        Assert.AreEqual("2027-Q1", offen.GetProperty("laufend").GetProperty("uva").GetProperty("kennung").GetString());
        Assert.AreNotEqual(JsonValueKind.Null, offen.GetProperty("laufend").GetProperty("uva").GetProperty("ergebnis").ValueKind, "The first quarter of 2027 is calculated with the rule set 2027.");
        Assert.IsTrue(jahr2027.GetProperty("regelwerk").GetBoolean());
        CollectionAssert.AreEqual(
            new[] { "2027-05-18", "2027-08-16", "2027-11-15", "2028-02-15" },
            jahr2027.GetProperty("zeitraeume").EnumerateArray().Select(zeitraum => zeitraum.GetProperty("faelligAm").GetString()).ToArray(),
            "Moved past Pfingstmontag, past Mariä Himmelfahrt on a Sunday.");
        Assert.AreEqual(76.00m, OffenePunkteTests.Ergebnis(q4.GetProperty("zeitraum")).Item2);
        Assert.Contains("U 30 für 2027", q1.GetProperty("vorlaeufig").EnumerateArray().Single().GetString()!);
        Assert.AreEqual(0, q4.GetProperty("vorlaeufig").GetArrayLength(), "The rule set 2026 is not provisional.");
    }

    [TestMethod]
    public async Task Buchung_Of2January2027_IsBookedInTheFirstQuarter()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");

        var id = await books.BuchungAsync("Ausgabe", "WR-2027-001", "2027-01-02", "2027-01-02", books.Reparatur(150.00m, 30.00m));
        var buchung = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/{id}");
        var q1 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva/2027-Q1");

        Assert.AreEqual(("2027-01-02", "2027-Q1"), (buchung.GetProperty("stichtag").GetString(), buchung.GetProperty("zeitraum").GetString()));
        Assert.AreEqual(("Guthaben", 30.00m), OffenePunkteTests.Ergebnis(q1.GetProperty("zeitraum")));
    }

    [TestMethod]
    public async Task PaymentInJanuary_ForADecemberBeleg_CountsInTheFirstQuarter_AndMayBeAssignedTo2026()
    {
        // Arrange: a recurring grid invoice for December 2026, entered unpaid in December.
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        var netz = (await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/kategorien", new { name = "Netzkosten", kind = "Ausgabe", isActive = true, regelmaessigWiederkehrend = true }))).GetProperty("id").GetGuid();
        var lieferant = (await StartBooks.GetOkAsync(books.Client, $"{books.Path}/geschaeftspartner")).EnumerateArray().Single(partner => partner.GetProperty("data").GetProperty("name").GetString() == "Elektro Probe").GetProperty("id").GetGuid();
        Dictionary<string, object?> Eingabe(string? zahlungsdatum) => new()
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = lieferant,
            ["belegnummer"] = "NB-2026-12",
            ["belegdatum"] = "2026-12-28",
            ["leistungsdatum"] = "2026-12-31",
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = "Bank",
            ["positionen"] = new[] { new { bezeichnung = "Netzentgelt Dezember", kategorieId = netz, steuerschluessel = "VSt20", netto = 38.90m, umsatzsteuer = 7.78m, brutto = 46.68m } },
        };
        var offen = await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", Eingabe(null)));
        var id = offen.GetProperty("id").GetGuid();

        // Act: paid on 4 January 2027.
        var bezahlt = Eingabe("2027-01-04");
        bezahlt["version"] = offen.GetProperty("version").GetInt32();
        var gebucht = await StartBooks.OkAsync(await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{id}", bezahlt));
        var einordnung = await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/einordnung", new { art = "Ausgabe", belegdatum = "2026-12-28", leistungsdatum = "2026-12-31", zahlungsdatum = "2027-01-04", exceptBuchungId = id, positionen = new[] { new { kategorieId = netz, netto = 38.90m, steuerschluessel = "VSt20", umsatzsteuer = 7.78m } } }));
        var ea2027 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2027");
        var zugeordnet = await StartBooks.OkAsync(await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{id}/ea-jahr", new { jahr = 2026, version = gebucht.GetProperty("version").GetInt32() }));
        var ea2026 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2026");

        // Assert: the payment decides the quarter (Istbesteuerung), the E/A year is that of the payment until assigned.
        Assert.AreEqual(("2027-01-04", "2027-Q1"), (gebucht.GetProperty("stichtag").GetString(), gebucht.GetProperty("zeitraum").GetString()));
        var wechsel = einordnung.GetProperty("jahreswechsel");
        Assert.AreEqual((2027, 2026, false), (wechsel.GetProperty("zahlungsjahr").GetInt32(), wechsel.GetProperty("zieljahr").GetInt32(), wechsel.GetProperty("zugeordnet").GetBoolean()));
        Assert.IsTrue(ea2027.GetProperty("jahreswechsel").EnumerateArray().Any(posten => posten.GetProperty("buchungId").GetGuid() == id), "Listed in the year of payment as a candidate.");
        Assert.AreEqual(2026, zugeordnet.GetProperty("eaJahr").GetInt32());
        Assert.IsTrue(ea2026.GetProperty("jahreswechsel").EnumerateArray().Single(posten => posten.GetProperty("buchungId").GetGuid() == id).GetProperty("zugeordnet").GetBoolean());
    }

    [TestMethod]
    public async Task Vorschlag_OfDecember_PaidInJanuary_IsConfirmedIntoTheFirstQuarter()
    {
        // Arrange: the credit note for December 2026, paid on 4 January 2027, waits in the Eingang.
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        var abnehmer = (await StartBooks.GetOkAsync(books.Client, $"{books.Path}/geschaeftspartner")).EnumerateArray().Single(partner => partner.GetProperty("data").GetProperty("name").GetString() == "Stromabnehmer Muster AG").GetProperty("id").GetGuid();
        var einspeisung = (await StartBooks.GetOkAsync(books.Client, $"{books.Path}/kategorien")).EnumerateArray().Single(kategorie => kategorie.GetProperty("data").GetProperty("name").GetString() == "Einspeisung").GetProperty("id").GetGuid();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var data = new BuchungData(BuchungArt.Einnahme, abnehmer, "GS-2026-12", new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 4), Zahlungsweg.Bank, null, null,
                [new BuchungPositionData("Einspeisung Dezember 2026", einspeisung, "RC", 98.15m, 0m, 98.15m, null)]);
            context.Add(Buchung.Propose(Guid.CreateVersion7(), books.MandantId, data, Herkunft.Email, "Testimport", Today));
            await context.SaveChangesAsync();
        }

        var vorschlag = (await StartBooks.GetOkAsync(books.Client, $"{books.Path}/vorschlaege")).EnumerateArray().Single();

        // Act
        await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new
        {
            vorschlaege = new[] { new { id = vorschlag.GetProperty("buchung").GetProperty("id").GetGuid(), version = vorschlag.GetProperty("buchung").GetProperty("version").GetInt32() } },
        }));
        var q1 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva/2027-Q1");

        // Assert
        Assert.AreEqual("1. Quartal 2027", vorschlag.GetProperty("zeitraum").GetString());
        Assert.AreEqual(98.15m, q1.GetProperty("kennzahlen").EnumerateArray().Single(kennzahl => kennzahl.GetProperty("nummer").GetString() == "021").GetProperty("betrag").GetDecimal());
    }

    [TestMethod]
    public async Task FahrtenAndEigenverbrauch_Of2027_HaveTheirRules_AndTheEigenverbrauchOf2026_CanBeTakenOver()
    {
        using var books = await EigenverbrauchTests.NewBooksAsync(factory: s_factory);
        await EigenverbrauchTests.WorkedYearAsync(books);

        var fahrten = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/fahrten?jahr=2027");
        var eigenverbrauch2026 = await EigenverbrauchTests.JahrAsync(books, 2026);
        var eigenverbrauch2027 = await EigenverbrauchTests.JahrAsync(books, 2027);

        var saetze = fahrten.GetProperty("saetze");
        Assert.AreEqual((0.50m, 0.15m, 30_000), (saetze.GetProperty("ratePerKm").GetDecimal(), saetze.GetProperty("mitfahrerSurchargePerKm").GetDecimal(), saetze.GetProperty("maxKmPerJahr").GetInt32()));
        var fehlt2026 = eigenverbrauch2026.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray();
        CollectionAssert.DoesNotContain(fehlt2026, "JahrLaeuftNoch", "2026 is over: its Eigenverbrauch can be taken over.");
        Assert.AreEqual(JsonValueKind.Object, eigenverbrauch2026.GetProperty("berechnung").GetProperty("ergebnis").ValueKind);
        CollectionAssert.Contains(eigenverbrauch2027.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray(), "JahrLaeuftNoch");
    }

    [TestMethod]
    public async Task Exports_Of2027_SayCalmlyThatTheRuleSetIsProvisional_ThoseOf2026_DoNot()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await books.BuchungAsync("Ausgabe", "WR-2027-002", "2027-01-02", "2027-01-02", books.Reparatur(150.00m, 30.00m));

        using var excel2027 = await books.Client.GetAsync($"{books.Path}/export/excel?jahr=2027");
        using var mappe2027 = await ExportTests.WorkbookAsync(excel2027);
        using var excel2026 = await books.Client.GetAsync($"{books.Path}/export/excel?jahr=2026");
        using var mappe2026 = await ExportTests.WorkbookAsync(excel2026);
        using var pdf = await books.Client.GetAsync($"{books.Path}/export/pdf/uva?jahr=2027&zeitraum=2027-Q1");
        var pdfText = await ExportTests.PdfTextAsync(pdf, "Sonnenstrom Muster UVA 1. Quartal 2027.pdf");

        static bool SagtVorlaeufig(ClosedXML.Excel.IXLWorksheet blatt) =>
            blatt.CellsUsed().Any(cell => cell.GetString().StartsWith("Regelwerk 2027 vorläufig:", StringComparison.Ordinal));
        Assert.IsTrue(SagtVorlaeufig(mappe2027.Worksheet("Übersicht")), "Once for the whole Mappe.");
        Assert.IsTrue(SagtVorlaeufig(mappe2027.Worksheet("UVA 1. Quartal")), "Beside the figures it concerns.");
        Assert.IsFalse(SagtVorlaeufig(mappe2027.Worksheet("Einnahmen-Ausgaben")), "Only where it matters.");
        Assert.IsFalse(mappe2026.Worksheets.Any(SagtVorlaeufig));
        Assert.Contains("Regelwerk 2027 vorläufig", pdfText);
    }

    [TestMethod]
    public async Task DemoMode_InJanuary2027_ClaimsNothingOverdue_AndEveryPageOf2027Answers()
    {
        await using var factory = new ApiFactory(("App:Mode", "Demo")) { ConfigureTestServices = FixTheClock };
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandanten = await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten");

        foreach (var mandant in mandanten!)
        {
            var path = $"/api/mandanten/{mandant.GetProperty("id").GetGuid()}";
            foreach (var jahr in new[] { 2026, 2027 })
            {
                var offen = await StartBooks.GetOkAsync(demo, $"{path}/offene-punkte?jahr={jahr}");
                Assert.IsTrue(
                    offen.GetProperty("fristen").EnumerateArray().All(frist => !frist.GetProperty("ueberfaellig").GetBoolean()),
                    $"{mandant.GetProperty("name").GetString()} {jahr}: {offen.GetProperty("fristen")}");
                await StartBooks.GetOkAsync(demo, $"{path}/buchungen?jahr={jahr}");
                await StartBooks.GetOkAsync(demo, $"{path}/belege");
            }
        }

        var sonnenstrom = $"/api/mandanten/{mandanten!.Single(mandant => mandant.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid()}";
        var uva2027 = await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/uva?jahr=2027");
        var start = await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/offene-punkte?jahr=2027");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/uva/2027-Q1");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/einnahmen-ausgaben?jahr=2027");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/fahrten?jahr=2027");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/eigenverbrauch?jahr=2027");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/wirtschaftsgueter?jahr=2027");
        await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/export/jahresmappe/umfang?jahr=2027");

        Assert.AreEqual(4, uva2027.GetProperty("zeitraeume").GetArrayLength());
        CollectionAssert.AreEqual(new[] { "2026-Q4", "2027-Q1" }, Fristen(start), "Q1 to Q3 of 2026 are reported in the demo; Q4 is due on 15 February.");
    }
}
