using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Which day decides where a Buchung counts (docs/WELCHER-TAG-ZAEHLT.md): the Buchung and the form say it in one sentence, and
/// the payments around the turn of the year that a person may still assign are listed together. Clock fixed to 20 January 2027;
/// all values fictitious.
/// </summary>
[TestClass]
public sealed class WelcherTagZaehltTests
{
    private static readonly DateTimeOffset Today = new(2027, 1, 20, 9, 0, 0, TimeSpan.Zero);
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

    [TestMethod]
    public async Task Buchung_PaidInTheNextYear_SaysThatThePaymentDecides()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        var bezahlt = await books.BuchungAsync("Einnahme", "GS-2026-11", "2026-11-30", "2027-01-12", books.Gutschrift(150.00m), leistungsdatum: "2026-11-30");
        var unbezahlt = await books.BuchungAsync("Einnahme", "GS-2026-12", "2026-12-31", null, books.Gutschrift(120.00m), leistungsdatum: "2026-12-31");

        var zaehlt = (await BuchungAsync(books, bezahlt)).GetProperty("zaehlt");
        var offen = (await BuchungAsync(books, unbezahlt)).GetProperty("zaehlt");

        Assert.AreEqual(("2027-Q1", "1. Quartal 2027", "Zahlungsdatum", "2027-01-12"), (Text(zaehlt, "uvaZeitraum"), Text(zaehlt, "uvaBezeichnung"), Text(zaehlt, "uvaNach"), Text(zaehlt, "uvaTag")));
        Assert.AreEqual((2027, "Zahlungsdatum", false, true), (zaehlt.GetProperty("eaJahr").GetInt32(), Text(zaehlt, "eaNach"), zaehlt.GetProperty("eaJahrZugeordnet").GetBoolean(), zaehlt.GetProperty("belegdatumWoanders").GetBoolean()));
        Assert.AreEqual("Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – UVA 1. Quartal 2027, Einnahmen-Ausgaben-Rechnung 2027.", Text(zaehlt, "satz"));
        Assert.AreEqual(("Unbezahlt", "Unbezahlt"), (Text(offen, "uvaNicht"), Text(offen, "eaNicht")));
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("uvaZeitraum").ValueKind);
        Assert.AreEqual("Noch unbezahlt: zählt erst mit der Zahlung, in dem Zeitraum, in dem sie bezahlt wird.", Text(offen, "satz"));
    }

    [TestMethod]
    public async Task Buchung_OfAMandantWithoutSteuerprofil_CountsOnlyInTheEinnahmenAusgabenRechnung()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: null);
        var id = await books.BuchungAsync("Ausgabe", "WR-2026-040", "2026-04-02", "2026-04-09", books.Reparatur(80.00m, 16.00m));

        var zaehlt = (await BuchungAsync(books, id)).GetProperty("zaehlt");

        Assert.AreEqual("KeineUva", Text(zaehlt, "uvaNicht"));
        Assert.AreEqual(2026, zaehlt.GetProperty("eaJahr").GetInt32());
        Assert.AreEqual("Zählt nach dem Zahlungstag 09.04.2026: Einnahmen-Ausgaben-Rechnung 2026.", Text(zaehlt, "satz"));
    }

    [TestMethod]
    public async Task Einordnung_WhileTyping_NamesBelegdatumAndPayment()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");

        var einordnung = await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/einordnung", new
        {
            art = "Einnahme",
            belegdatum = "2026-11-30",
            leistungsdatum = "2026-11-30",
            zahlungsdatum = "2027-01-12",
            positionen = new[] { new { netto = 150.00m, steuerschluessel = "RC", umsatzsteuer = 0m } },
        }));
        var ohneZahlung = await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/einordnung", new { art = "Einnahme", belegdatum = "2026-11-30" }));

        var zaehlt = einordnung.GetProperty("zaehlt");
        Assert.AreEqual(("2027-Q1", "Zahlungsdatum", 2027), (Text(zaehlt, "uvaZeitraum"), Text(zaehlt, "uvaNach"), zaehlt.GetProperty("eaJahr").GetInt32()));
        Assert.IsTrue(zaehlt.GetProperty("belegdatumWoanders").GetBoolean());
        Assert.AreEqual("Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – UVA 1. Quartal 2027, Einnahmen-Ausgaben-Rechnung 2027.", Text(zaehlt, "satz"));
        Assert.AreEqual("Noch unbezahlt: zählt erst mit der Zahlung, in dem Zeitraum, in dem sie bezahlt wird.", Text(ohneZahlung.GetProperty("zaehlt"), "satz"));
    }

    [TestMethod]
    public async Task Jahreswechsel_ListsExactlyThePaymentsNobodyDecidedAbout()
    {
        // Arrange: grid fees for December 2026 (a recurring Kategorie) paid in January in four ways, and a repair.
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        var netz = await StartBooks.CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Netzkosten", kind = "Ausgabe", isActive = true, regelmaessigWiederkehrend = true });
        object Netzentgelt(decimal netto) => new { bezeichnung = "Netzentgelt Dezember", kategorieId = netz, steuerschluessel = "VSt20", netto, umsatzsteuer = decimal.Round(netto * 0.2m, 2), brutto = netto + decimal.Round(netto * 0.2m, 2) };
        var offen = await books.BuchungAsync("Ausgabe", "NB-2026-12-A", "2026-12-28", "2027-01-04", Netzentgelt(40.00m), leistungsdatum: "2026-12-31");
        var tag16 = await books.BuchungAsync("Ausgabe", "NB-2026-12-B", "2026-12-28", "2027-01-16", Netzentgelt(41.00m), leistungsdatum: "2026-12-31");
        var zugeordnet = await books.BuchungAsync("Ausgabe", "NB-2026-12-C", "2026-12-28", "2027-01-10", Netzentgelt(42.00m), leistungsdatum: "2026-12-31");
        var bewusst = await books.BuchungAsync("Ausgabe", "NB-2026-12-D", "2026-12-28", "2027-01-08", Netzentgelt(43.00m), leistungsdatum: "2026-12-31");
        await books.BuchungAsync("Ausgabe", "WR-2026-12", "2026-12-28", "2027-01-05", books.Reparatur(300.00m, 60.00m), leistungsdatum: "2026-12-31");

        var version = (await BuchungAsync(books, zugeordnet)).GetProperty("version").GetInt32();
        await StartBooks.OkAsync(await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{zugeordnet}/ea-jahr", new { jahr = 2026, version }));
        var lauf = await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/pruefung/laeufe", new { jahr = 2027 }));
        var hinweis = lauf.GetProperty("offen").EnumerateArray().Single(entry =>
            entry.GetProperty("regel").GetString() == "Jahreswechsel"
            && entry.GetProperty("verweise").EnumerateArray().Any(verweis => verweis.GetProperty("kennung").GetString() == bewusst.ToString()));
        await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/pruefung/entscheidungen", new { jahr = 2027, schluessel = new[] { hinweis.GetProperty("schluessel").GetString() }, begruendung = "Bleibt wie immer im Jahr der Zahlung." }));

        // Act
        var liste2027 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/jahreswechsel?jahr=2027");
        var liste2026 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/jahreswechsel?jahr=2026");
        var liste2025 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/jahreswechsel?jahr=2025");
        var start = await books.OffenePunkteAsync(2027);
        var start2025 = await books.OffenePunkteAsync(2025);

        // Assert: only the undecided one, from both sides of the turn of the year; each Buchung says its own state.
        CollectionAssert.AreEqual(new[] { offen }, Ids(liste2027));
        CollectionAssert.AreEqual(new[] { offen }, Ids(liste2026));
        Assert.AreEqual(0, liste2025.GetProperty("buchungen").GetArrayLength());
        Assert.AreEqual(1, start.GetProperty("jahreswechsel").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, start2025.GetProperty("jahreswechsel").ValueKind);

        var wechsel = liste2027.GetProperty("buchungen")[0].GetProperty("zaehlt").GetProperty("jahreswechsel");
        Assert.AreEqual((2027, 2026, "Offen"), (wechsel.GetProperty("zahlungsjahr").GetInt32(), wechsel.GetProperty("zieljahr").GetInt32(), Text(wechsel, "entscheidung")));
        Assert.AreEqual("Regelmäßig wiederkehrende Zahlung kurz nach dem Jahreswechsel: Sie kann in der Einnahmen-Ausgaben-Rechnung 2026 zählen; ohne Entscheidung zählt sie 2027. Für die UVA bleibt der Zahlungstag maßgeblich.", Text(wechsel, "satz"));
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, tag16)).GetProperty("zaehlt").GetProperty("jahreswechsel").ValueKind, "Paid on the 16th day: no turn of the year.");

        var zugeordnetZaehlt = (await BuchungAsync(books, zugeordnet)).GetProperty("zaehlt");
        Assert.AreEqual(("Zugeordnet", 2026, "Zuordnung"), (Text(zugeordnetZaehlt.GetProperty("jahreswechsel"), "entscheidung"), zugeordnetZaehlt.GetProperty("eaJahr").GetInt32(), Text(zugeordnetZaehlt, "eaNach")));
        Assert.AreEqual("UVA 1. Quartal 2027 nach dem Zahlungstag 10.01.2027, Einnahmen-Ausgaben-Rechnung 2026 durch die Zuordnung zum Jahreswechsel.", Text(zugeordnetZaehlt, "satz"));
        Assert.AreEqual("ImZahlungsjahr", Text((await BuchungAsync(books, bewusst)).GetProperty("zaehlt").GetProperty("jahreswechsel"), "entscheidung"));
    }

    [TestMethod]
    public async Task Jahreswechsel_OfAnotherMandant_IsNotFound_AlsoForAnAdministrator()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        using var stranger = await StartBooks.NewAsync(s_factory, uva: "Quartal", name: "Fremder Mandant");
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var path = $"{books.Path}/buchungen/jahreswechsel?jahr=2027";

        using var foreign = await stranger.Client.GetAsync(path);
        using var asAdmin = await admin.GetAsync(path);
        using var ohneJahr = await books.Client.GetAsync($"{books.Path}/buchungen/jahreswechsel");
        using var zuFrueh = await books.Client.GetAsync($"{books.Path}/buchungen/jahreswechsel?jahr=1999");

        Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, "The administrator right gives no access to a Mandant's data.");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, zuFrueh.StatusCode);
    }

    [TestMethod]
    public async Task Jahreswechsel_ShowsNoBuchungOfAnotherMandant()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        using var stranger = await StartBooks.NewAsync(s_factory, uva: "Quartal", name: "Fremder Mandant");
        var netz = await StartBooks.CreateAsync(stranger.Client, $"{stranger.Path}/kategorien", new { name = "Netzkosten", kind = "Ausgabe", isActive = true, regelmaessigWiederkehrend = true });
        await stranger.BuchungAsync("Ausgabe", "NB-2026-12", "2026-12-28", "2027-01-04", new { bezeichnung = "Netzentgelt", kategorieId = netz, steuerschluessel = "VSt20", netto = 40.00m, umsatzsteuer = 8.00m, brutto = 48.00m }, leistungsdatum: "2026-12-31");

        var eigene = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/jahreswechsel?jahr=2027");
        var fremde = await StartBooks.GetOkAsync(stranger.Client, $"{stranger.Path}/buchungen/jahreswechsel?jahr=2027");

        Assert.AreEqual(0, eigene.GetProperty("buchungen").GetArrayLength());
        Assert.AreEqual(1, fremde.GetProperty("buchungen").GetArrayLength());
    }

    [TestMethod]
    public async Task DemoMode_ShowsTheCreditForDecember2025_AsAPaymentAroundTheTurnOfTheYear()
    {
        await using var factory = new ApiFactory(("App:Mode", "Demo")) { ConfigureTestServices = FixTheClock };
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandanten = await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten");
        var sonnenstrom = $"/api/mandanten/{mandanten!.Single(mandant => mandant.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid()}";

        var liste = await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/buchungen/jahreswechsel?jahr=2026");
        var start = await StartBooks.GetOkAsync(demo, $"{sonnenstrom}/offene-punkte?jahr=2026");

        var gutschrift = liste.GetProperty("buchungen").EnumerateArray().Single(buchung => buchung.GetProperty("belegnummer").GetString() == "GS-2025-1201");
        var zaehlt = gutschrift.GetProperty("zaehlt");
        Assert.AreEqual(("2026-Q1", 2026), (Text(zaehlt, "uvaZeitraum"), zaehlt.GetProperty("eaJahr").GetInt32()));
        Assert.AreEqual((2026, 2025, "Offen"), (zaehlt.GetProperty("jahreswechsel").GetProperty("zahlungsjahr").GetInt32(), zaehlt.GetProperty("jahreswechsel").GetProperty("zieljahr").GetInt32(), Text(zaehlt.GetProperty("jahreswechsel"), "entscheidung")));
        Assert.IsGreaterThanOrEqualTo(1, start.GetProperty("jahreswechsel").GetInt32());
    }

    private static Task<JsonElement> BuchungAsync(StartBooks books, Guid id) => StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen/{id}");

    private static Guid[] Ids(JsonElement liste) => [.. liste.GetProperty("buchungen").EnumerateArray().Select(buchung => buchung.GetProperty("id").GetGuid())];

    private static string? Text(JsonElement element, string name) =>
        element.GetProperty(name) is { ValueKind: JsonValueKind.Number } zahl ? zahl.GetRawText() : element.GetProperty(name).GetString();
}
