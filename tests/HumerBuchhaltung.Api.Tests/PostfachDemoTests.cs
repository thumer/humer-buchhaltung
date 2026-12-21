using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Postfachimport in demo mode (docs/POSTFACH.md): the invented mailbox counts as set up and connected, both firms have
/// their folder, and what the seeding fetched came through the real import – Belege per E-Mail, and under „Nicht
/// übernommen“ what is not one. The demo sign-in leads back to the return page; „Jetzt abholen“ finds the one invoice that
/// arrived after the seeding. The run in the background is switched off here, so it cannot fetch that invoice first.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PostfachDemoTests
{
    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("App:Mode", "Demo"), ("Postfach:AbholenAlleMinuten", "0"));
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Guid> MandantAsync(HttpClient client, string name) =>
        (await client.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

    private static IEnumerable<JsonElement> Anhaenge(JsonElement nachrichten) =>
        nachrichten.EnumerateArray().SelectMany(nachricht => nachricht.GetProperty("anhaenge").EnumerateArray());

    [TestMethod]
    public async Task Verwaltung_ReportsTheMailboxAsConnected_WithTheFolderOfBothFirms()
    {
        using var client = s_factory.CreateWebClient();

        var uebersicht = await client.GetFromJsonAsync<JsonElement>("/api/admin/postfach");

        Assert.IsTrue(uebersicht.GetProperty("verfuegbar").GetBoolean(), uebersicht.GetProperty("hinweis").ToString());
        var anbieter = uebersicht.GetProperty("anbieter").EnumerateArray().ToDictionary(entry => entry.GetProperty("anbieter").GetString()!, entry => entry.GetProperty("eingerichtet").GetBoolean());
        Assert.IsTrue(anbieter["Microsoft"]);
        Assert.IsFalse(anbieter["Google"]);
        var verbindung = uebersicht.GetProperty("verbindungen").EnumerateArray().Single();
        Assert.AreEqual(DemoPostfach.KontoAdresse, verbindung.GetProperty("konto").GetString());
        Assert.AreEqual("Verbunden", verbindung.GetProperty("stand").GetString());
        var ordner = uebersicht.GetProperty("mandanten").EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("name").GetString()!, entry => entry.GetProperty("ordner").EnumerateArray().Select(eintrag => eintrag.GetProperty("pfad").GetString()).ToList());
        CollectionAssert.AreEqual(new[] { "Posteingang/Sonnenstrom" }, ordner["Sonnenstrom Muster GesbR"]);
        CollectionAssert.AreEqual(new[] { "Posteingang/Vermittlung" }, ordner["Bernd Beispiel Vermittlung"]);
        Assert.IsEmpty(ordner["Anna Muster privat"]);
    }

    [TestMethod]
    public async Task Seeding_FetchedTheInvoicesAsBelegePerEmail_AndListsWhatWasNotTakenOver()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vermittlung = await MandantAsync(client, "Bernd Beispiel Vermittlung");

        var postfach = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom}/postfach");
        var perEmail = await PerEmailAsync(sonnenstrom);

        // Some of them went with a Vorschlag of the recognition into the Eingang; all are Belege of the Mandant.
        CollectionAssert.IsSubsetOf(
            new[] { DemoPostfachDokumente.Modulreinigung, DemoPostfachDokumente.Monitoring, DemoPostfachDokumente.Druckerei },
            perEmail);
        CollectionAssert.DoesNotContain(perEmail, DemoPostfachDokumente.MonitoringAgb, "Held back by the judgement.");
        CollectionAssert.DoesNotContain(perEmail, DemoPostfachDokumente.Angebot);
        CollectionAssert.IsSubsetOf(new[] { DemoPostfachDokumente.Autoservice, DemoPostfachDokumente.Bahnreisen }, await PerEmailAsync(vermittlung));

        Assert.IsTrue(postfach.GetProperty("eingerichtet").GetBoolean());
        var zuKlaeren = postfach.GetProperty("zuKlaeren");
        var ergebnisse = Anhaenge(zuKlaeren).ToDictionary(anhang => anhang.GetProperty("dateiname").GetString()!, anhang => anhang.GetProperty("ergebnis").GetString());
        Assert.AreEqual(nameof(PostfachAnhangErgebnis.KeinBeleg), ergebnisse[DemoPostfachDokumente.MonitoringAgb]);
        Assert.AreEqual(nameof(PostfachAnhangErgebnis.NichtUnterstuetzt), ergebnisse[DemoPostfachDokumente.Angebot]);
        Assert.IsTrue(zuKlaeren.EnumerateArray().Any(nachricht =>
            nachricht.GetProperty("betreff").GetString() == "Bestätigung Ihrer Zählerstandsmeldung" && nachricht.GetProperty("anhaenge").GetArrayLength() == 0));
        Assert.IsTrue(Anhaenge(zuKlaeren).Single(anhang => anhang.GetProperty("dateiname").GetString() == DemoPostfachDokumente.MonitoringAgb).GetProperty("kannUebernommenWerden").GetBoolean());
    }

    [TestMethod]
    public async Task DemoSignIn_LeadsToTheReturnPage_AndCompletesOnce()
    {
        using var client = s_factory.CreateWebClient();

        var beginn = await client.PostAsJsonAsync("/api/admin/postfach/verbindungen", new { anbieter = "Microsoft" });
        Assert.AreEqual(HttpStatusCode.OK, beginn.StatusCode, await beginn.Content.ReadAsStringAsync());
        var adresse = (await beginn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("adresse").GetString()!;
        StringAssert.StartsWith(adresse, "/verwaltung/postfach/verbunden#code=");
        var fragment = adresse[(adresse.IndexOf('#', StringComparison.Ordinal) + 1)..].Split('&').Select(teil => teil.Split('=', 2)).ToDictionary(teil => teil[0], teil => teil[1]);

        var abschluss = await client.PostAsJsonAsync("/api/admin/postfach/verbindungen/abschluss", new { state = fragment["state"], code = fragment["code"] });
        var nochmals = await client.PostAsJsonAsync("/api/admin/postfach/verbindungen/abschluss", new { state = fragment["state"], code = fragment["code"] });

        Assert.AreEqual(HttpStatusCode.OK, abschluss.StatusCode, await abschluss.Content.ReadAsStringAsync());
        var verbindung = await abschluss.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(DemoPostfach.KontoAdresse, verbindung.GetProperty("konto").GetString());
        Assert.AreEqual("Verbunden", verbindung.GetProperty("stand").GetString());
        Assert.IsGreaterThanOrEqualTo(2, verbindung.GetProperty("ordner").GetInt32(), "The same account again: its connection and folders continue.");
        Assert.AreNotEqual(HttpStatusCode.OK, nochmals.StatusCode, "Once.");
        beginn.Dispose();
        abschluss.Dispose();
        nochmals.Dispose();
    }

    [TestMethod]
    public async Task SecondSeeding_ChangesNothing_AndJetztAbholen_BringsExactlyTheLaterInvoice()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vorher = await ZaehlenAsync();
        var gelesen = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom}/postfach");

        await DemoPostfachSeeder.SeedAsync(s_factory.Services.GetRequiredService<IServiceScopeFactory>(), DateTimeOffset.UtcNow, CancellationToken.None);
        var danach = await ZaehlenAsync();
        using var abholen = await client.PostAsync($"/api/mandanten/{sonnenstrom}/postfach/abholen", null);
        var ergebnis = await abholen.Content.ReadFromJsonAsync<JsonElement>();
        using var nochmals = await client.PostAsync($"/api/mandanten/{sonnenstrom}/postfach/abholen", null);
        var belege = await PerEmailAsync(sonnenstrom);

        Assert.AreEqual(0, gelesen.GetProperty("erkennungAusstehend").GetInt32(), "The seeding let the recognition read what it fetched.");
        Assert.AreEqual(vorher, danach, "A second seeding changes nothing.");
        Assert.AreEqual(HttpStatusCode.OK, abholen.StatusCode, ergebnis.ToString());
        Assert.AreEqual(1, ergebnis.GetProperty("nachrichten").GetInt32(), ergebnis.ToString());
        Assert.AreEqual(1, ergebnis.GetProperty("belege").GetInt32());
        Assert.AreEqual(0, ergebnis.GetProperty("nichtUebernommen").GetInt32());
        Assert.AreEqual(0, (await nochmals.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("nachrichten").GetInt32(), "Nothing new after that.");
        CollectionAssert.Contains(belege, DemoPostfachDokumente.Mobilfunk);
    }

    /// <summary>The file names of the Belege of one Mandant that came per E-Mail.</summary>
    private static async Task<List<string?>> PerEmailAsync(Guid mandantId)
    {
        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return await daten.Set<Beleg>().IgnoreQueryFilters()
            .Where(beleg => beleg.MandantId == mandantId && beleg.Herkunft == Herkunft.Email)
            .Select(beleg => beleg.FileName)
            .ToListAsync();
    }

    /// <summary>The rows of the Postfachimport and the Belege of every Mandant.</summary>
    private static async Task<(int Verbindungen, int Ordner, int Sammelordner, int Nachrichten, int Anhaenge, int Belege)> ZaehlenAsync()
    {
        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return (
            await daten.Set<PostfachVerbindung>().CountAsync(),
            await daten.Set<PostfachOrdner>().IgnoreQueryFilters().CountAsync(),
            await daten.Set<PostfachSammelordner>().CountAsync(),
            await daten.Set<PostfachNachricht>().IgnoreQueryFilters().CountAsync(),
            await daten.Set<PostfachAnhang>().IgnoreQueryFilters().CountAsync(),
            await daten.Set<Beleg>().IgnoreQueryFilters().CountAsync());
    }
}
