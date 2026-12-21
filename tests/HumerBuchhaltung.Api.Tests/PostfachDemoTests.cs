using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Postfach;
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
        var gemeinsam = uebersicht.GetProperty("sammelordner").EnumerateArray().Single();
        Assert.AreEqual("Posteingang", gemeinsam.GetProperty("pfad").GetString());
        CollectionAssert.AreEqual(
            new[] { "Sonnenstrom Muster GesbR", "Bernd Beispiel Vermittlung" },
            gemeinsam.GetProperty("mandanten").EnumerateArray().Select(mandant => mandant.GetProperty("name").GetString()).ToList(),
            "Both firms, the PV firm first.");
        Assert.IsTrue(uebersicht.GetProperty("sammelordnerMoeglich").GetBoolean());
        Assert.AreEqual(2, gemeinsam.GetProperty("wartend").GetInt32(), "The photo of a receipt and the invoice to a customer.");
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

    [TestMethod]
    public async Task SharedFolder_AnInvoiceThatNamesItsFirm_LiesThere_AssignedByTheModel()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vermittlung = await MandantAsync(client, "Bernd Beispiel Vermittlung");

        var baumarkt = await PostfachDesBelegsAsync(client, sonnenstrom, DemoPostfachDokumente.Baumarkt);
        var buerobedarf = await PostfachDesBelegsAsync(client, vermittlung, DemoPostfachDokumente.Buerobedarf);

        foreach (var postfach in new[] { baumarkt, buerobedarf })
        {
            Assert.AreEqual(nameof(PostfachZuordnungsart.Modell), postfach.GetProperty("zuordnung").GetString());
            Assert.AreEqual(JsonValueKind.Null, postfach.GetProperty("hinweisMandantId").ValueKind);
        }

        CollectionAssert.DoesNotContain(await PerEmailAsync(vermittlung), DemoPostfachDokumente.Baumarkt, "Only with the firm it names.");
        CollectionAssert.DoesNotContain(await PerEmailAsync(sonnenstrom), DemoPostfachDokumente.Buerobedarf);

        // The office supplies have no partner in the Stammdaten of the sole proprietorship, so the recognition makes no
        // Vorschlag: the Beleg waits in the Belegprüfung and asks for a look at its firm.
        Assert.IsNull(await StatusDerBuchungAsync(vermittlung, DemoPostfachDokumente.Buerobedarf));
        Assert.AreEqual(PostfachTexte.VomModellZugeordnet, buerobedarf.GetProperty("hinweis").GetString());

        // The invoice of the hardware store lies at a Vorschlag of the recognition, like every fetched Beleg it can read.
        // A Vorschlag is not booked: the look at the firm is still asked for, until a person confirms.
        Assert.AreEqual(BuchungStatus.Vorschlag, await StatusDerBuchungAsync(sonnenstrom, DemoPostfachDokumente.Baumarkt));
        Assert.AreEqual(PostfachTexte.VomModellZugeordnet, baumarkt.GetProperty("hinweis").GetString());
    }

    private static async Task<BuchungStatus?> StatusDerBuchungAsync(Guid mandantId, string dateiname)
    {
        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return await daten.Set<Beleg>().IgnoreQueryFilters()
            .Where(beleg => beleg.MandantId == mandantId && beleg.FileName == dateiname)
            .Join(daten.Set<Buchung>().IgnoreQueryFilters(), beleg => beleg.BuchungId, buchung => (Guid?)buchung.Id, (_, buchung) => (BuchungStatus?)buchung.Status)
            .SingleOrDefaultAsync();
    }

    [TestMethod]
    public async Task OwnFolder_AnInvoiceOfTheOtherFirm_StaysHere_WithAHintThatNamesIt()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vermittlung = await MandantAsync(client, "Bernd Beispiel Vermittlung");

        var druckerei = await PostfachDesBelegsAsync(client, sonnenstrom, DemoPostfachDokumente.Druckerei);
        var modulreinigung = await PostfachDesBelegsAsync(client, sonnenstrom, DemoPostfachDokumente.Modulreinigung);

        Assert.AreEqual(nameof(PostfachZuordnungsart.Ordner), druckerei.GetProperty("zuordnung").GetString());
        Assert.AreEqual(PostfachTexte.AndereFirma("Bernd Beispiel Vermittlung"), druckerei.GetProperty("hinweis").GetString());
        Assert.AreEqual(vermittlung, druckerei.GetProperty("hinweisMandantId").GetGuid(), "The demo user works there too, so moving can be offered.");
        Assert.AreEqual(JsonValueKind.Null, modulreinigung.GetProperty("hinweis").ValueKind, "Its own invoice needs no hint.");
    }

    [TestMethod]
    public async Task SharedFolder_WhatNamesNoFirm_WaitsUnderZuordnen_ForSomeoneInBothFirms()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vermittlung = await MandantAsync(client, "Bernd Beispiel Vermittlung");

        var ueberSonnenstrom = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom}/postfach");
        var ueberVermittlung = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{vermittlung}/postfach");

        foreach (var uebersicht in new[] { ueberSonnenstrom, ueberVermittlung })
        {
            var zuordnen = uebersicht.GetProperty("zuordnen").EnumerateArray().ToList();
            CollectionAssert.AreEquivalent(
                new[] { DemoPostfachDokumente.Kassenbon, DemoPostfachDokumente.Elektrohandel },
                zuordnen.Select(zeile => zeile.GetProperty("dateiname").GetString()).ToList());
            Assert.AreEqual(0, uebersicht.GetProperty("zuordnenVerborgen").GetInt32());
            foreach (var zeile in zuordnen)
            {
                CollectionAssert.AreEqual(new[] { sonnenstrom, vermittlung }, zeile.GetProperty("mandanten").EnumerateArray().Select(mandant => mandant.GetProperty("mandantId").GetGuid()).ToList());
                Assert.IsFalse(string.IsNullOrWhiteSpace(zeile.GetProperty("text").GetString()));
            }

            Assert.IsTrue(uebersicht.GetProperty("ordner").EnumerateArray().Any(ordner => ordner.GetProperty("gemeinsam").GetBoolean() && ordner.GetProperty("pfad").GetString() == "Posteingang"));
        }

        foreach (var mandantId in new[] { sonnenstrom, vermittlung })
        {
            var perEmail = await PerEmailAsync(mandantId);
            CollectionAssert.DoesNotContain(perEmail, DemoPostfachDokumente.Kassenbon, "Not stored before a person decides.");
            CollectionAssert.DoesNotContain(perEmail, DemoPostfachDokumente.Elektrohandel);
        }
    }

    [TestMethod]
    public async Task SharedFolder_PrivateMailAndMailWithoutAttachment_LeaveOnlyTheLineThatTheyWereSeen()
    {
        using var client = s_factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        string[] nichts = ["demo-nachricht-posteingang-5", "demo-nachricht-posteingang-6", "demo-nachricht-posteingang-7"];

        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var gesichtet = await daten.Set<PostfachSichtung>()
            .Where(sichtung => nichts.Contains(sichtung.NachrichtKennung))
            .ToDictionaryAsync(sichtung => sichtung.NachrichtKennung, sichtung => sichtung.Ergebnis);
        var zuordnungen = await daten.Set<PostfachZuordnung>().IgnoreQueryFilters().Where(zuordnung => nichts.Contains(zuordnung.NachrichtKennung)).CountAsync();
        var nachrichten = await daten.Set<PostfachNachricht>().IgnoreQueryFilters().Where(nachricht => nichts.Contains(nachricht.NachrichtKennung)).CountAsync();
        var belege = await daten.Set<Beleg>().IgnoreQueryFilters()
            .Where(beleg => beleg.FileName == DemoPostfachDokumente.Arztbrief || beleg.FileName == DemoPostfachDokumente.Gruss)
            .CountAsync();
        var uebersicht = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom}/postfach");

        Assert.AreEqual(PostfachSichtungErgebnis.KeinBeleg, gesichtet["demo-nachricht-posteingang-5"], "The doctor's letter is no Beleg.");
        Assert.AreEqual(PostfachSichtungErgebnis.OhneAnhang, gesichtet["demo-nachricht-posteingang-6"], "The newsletter has no attachment.");
        Assert.AreEqual(PostfachSichtungErgebnis.OhneAnhang, gesichtet["demo-nachricht-posteingang-7"], "A picture in the text is no attachment.");
        Assert.AreEqual(0, zuordnungen);
        Assert.AreEqual(0, nachrichten, "Nothing under „Nicht übernommen“ either.");
        Assert.AreEqual(0, belege);
        var betreffe = uebersicht.GetProperty("zuKlaeren").EnumerateArray().Concat(uebersicht.GetProperty("zuletztAbgeholt").EnumerateArray())
            .Select(nachricht => nachricht.GetProperty("betreff").GetString()).ToList();
        CollectionAssert.DoesNotContain(betreffe, "Ihr Befund");
        CollectionAssert.DoesNotContain(betreffe, "Frohe Weihnachten");
    }

    [TestMethod]
    public async Task SharedFolder_Zuordnen_StoresTheBelegInTheChosenFirm_AndVerwerfen_StoresNothing()
    {
        // On a demo of its own: this test decides what the others expect to wait.
        await using var factory = new ApiFactory(("App:Mode", "Demo"), ("Postfach:AbholenAlleMinuten", "0"));
        await factory.InitializeAsync();
        using var client = factory.CreateWebClient();
        var sonnenstrom = await MandantAsync(client, "Sonnenstrom Muster GesbR");
        var vermittlung = await MandantAsync(client, "Bernd Beispiel Vermittlung");
        var wartend = (await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom}/postfach")).GetProperty("zuordnen").EnumerateArray()
            .ToDictionary(zeile => zeile.GetProperty("dateiname").GetString()!, zeile => zeile.GetProperty("id").GetGuid());

        using var zuordnen = await client.PostAsJsonAsync(
            $"/api/mandanten/{vermittlung}/postfach/zuordnungen/{wartend[DemoPostfachDokumente.Kassenbon]}/zuordnen", new { mandantId = sonnenstrom });
        var zugeordnet = await zuordnen.Content.ReadFromJsonAsync<JsonElement>();
        using var verwerfen = await client.PostAsync($"/api/mandanten/{sonnenstrom}/postfach/zuordnungen/{wartend[DemoPostfachDokumente.Elektrohandel]}/verwerfen", null);
        using var nochmals = await client.PostAsync($"/api/mandanten/{sonnenstrom}/postfach/zuordnungen/{wartend[DemoPostfachDokumente.Elektrohandel]}/verwerfen", null);
        var danach = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{vermittlung}/postfach");
        using var beleg = await client.GetAsync($"/api/mandanten/{sonnenstrom}/belege/{zugeordnet.GetProperty("belegId").GetGuid()}");
        var belegInfo = await beleg.Content.ReadFromJsonAsync<JsonElement>();

        Assert.AreEqual(HttpStatusCode.OK, zuordnen.StatusCode, zugeordnet.ToString());
        Assert.AreEqual(sonnenstrom, zugeordnet.GetProperty("mandantId").GetGuid(), "Asked through one firm, stored in the one chosen.");
        Assert.AreEqual(HttpStatusCode.NoContent, verwerfen.StatusCode);
        Assert.AreNotEqual(HttpStatusCode.NoContent, nochmals.StatusCode, "Decided once.");
        Assert.IsEmpty(danach.GetProperty("zuordnen").EnumerateArray().ToList());
        Assert.AreEqual(HttpStatusCode.OK, beleg.StatusCode);
        Assert.AreEqual(DemoPostfachDokumente.Kassenbon, belegInfo.GetProperty("fileName").GetString());
        Assert.AreEqual(nameof(Herkunft.Email), belegInfo.GetProperty("herkunft").GetString());
        Assert.AreEqual(nameof(PostfachZuordnungsart.Person), belegInfo.GetProperty("postfach").GetProperty("zuordnung").GetString());
        Assert.IsEmpty(await PerEmailAsync(factory, vermittlung, DemoPostfachDokumente.Kassenbon));
        Assert.IsEmpty(await PerEmailAsync(factory, sonnenstrom, DemoPostfachDokumente.Elektrohandel));
        Assert.IsEmpty(await PerEmailAsync(factory, vermittlung, DemoPostfachDokumente.Elektrohandel));
    }

    /// <summary>What a Beleg of the Mandant that came per E-Mail says about its mail, read as the page reads it.</summary>
    private static async Task<JsonElement> PostfachDesBelegsAsync(HttpClient client, Guid mandantId, string dateiname)
    {
        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var belegId = await daten.Set<Beleg>().IgnoreQueryFilters()
            .Where(beleg => beleg.MandantId == mandantId && beleg.Herkunft == Herkunft.Email && beleg.FileName == dateiname)
            .Select(beleg => beleg.Id)
            .SingleAsync();
        var info = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{mandantId}/belege/{belegId}");
        return info.GetProperty("postfach");
    }

    private static async Task<List<string?>> PerEmailAsync(ApiFactory factory, Guid mandantId, string dateiname)
    {
        await using var daten = StandaloneAppDbContext.Create(factory.ConnectionString);
        return await daten.Set<Beleg>().IgnoreQueryFilters()
            .Where(beleg => beleg.MandantId == mandantId && beleg.FileName == dateiname)
            .Select(beleg => beleg.FileName)
            .ToListAsync();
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
