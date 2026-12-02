using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>The Prüflauf through the API (I-04, I-05): a run with its hints, decisions „bewusst so“ and their end, and who may do it. All values fictitious.</summary>
[TestClass]
public sealed class PruefungTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with a supplier, a Kategorie of the year, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Partner, Guid Kategorie) : IDisposable
    {
        public string Pruefung => $"{Path}/pruefung";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster", AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        var kategorie = await CreateAsync(client, $"{path}/kategorien", new
        {
            name = "Instandhaltung",
            kind = "Ausgabe",
            isActive = true,
            auswertungszeilen = new[] { new { jahr = 2026, zeile = "Instandhaltung" } },
        });
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true });
        return new Books(client, user, mandantId, path, partner.Id, kategorie.Id);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>An invoice of the electrician; the same number twice is a duplicate the books only take when told so.</summary>
    private static Dictionary<string, object?> Rechnung(Books books, decimal netto = 200m, string belegdatum = "2026-06-18") =>
        new()
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = books.Partner,
            ["belegnummer"] = "RE-2026-0142",
            ["belegdatum"] = belegdatum,
            ["zahlungsdatum"] = "2026-06-30",
            ["zahlungsweg"] = "Bank",
            ["trotzdemSpeichern"] = true,
            ["positionen"] = new object[] { new { bezeichnung = "Überspannungsableiter", kategorieId = books.Kategorie, steuerschluessel = "VSt20", netto, umsatzsteuer = netto / 5m, brutto = netto * 1.2m } },
        };

    private static Task<JsonElement> LaufAsync(Books books, int jahr = 2026, string? zeitraum = null) =>
        PostOkAsync(books.Client, $"{books.Pruefung}/laeufe", new { jahr, zeitraum });

    private static JsonElement? Hinweis(JsonElement lauf, string liste, string regel) =>
        lauf.GetProperty(liste).EnumerateArray().Where(hinweis => hinweis.GetProperty("regel").GetString() == regel).Select(hinweis => (JsonElement?)hinweis).FirstOrDefault();

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    [TestMethod]
    public async Task Lauf_FindsTheDuplicate_RecordsTheRun_AndADecisionHoldsUntilTheBuchungChanges()
    {
        using var books = await NewBooksAsync();
        var erste = await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books, belegdatum: "2026-06-19"));

        var lauf = await LaufAsync(books);
        var dublette = Hinweis(lauf, "offen", "DubletteBelegnummer")!.Value;
        var schluessel = dublette.GetProperty("schluessel").GetString()!;
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Pruefung}/stand?jahr=2026");

        Assert.AreEqual(("Fehler", "Belegnummer doppelt", "Offen"), (dublette.GetProperty("schwere").GetString(), dublette.GetProperty("titel").GetString(), dublette.GetProperty("zustand").GetString()));
        Assert.HasCount(2, dublette.GetProperty("verweise").EnumerateArray());
        Assert.IsGreaterThanOrEqualTo(1, lauf.GetProperty("zahlen").GetProperty("fehler").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, lauf.GetProperty("vorherigerLauf").ValueKind, "The first run has none before it.");
        Assert.IsFalse(stand.GetProperty("sauber").GetBoolean());
        Assert.AreEqual(books.User.DisplayName, stand.GetProperty("letzterLauf").GetProperty("von").GetString());

        var entschieden = await PostOkAsync(books.Client, $"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Zwei Teilrechnungen mit derselben Nummer, vom Lieferanten bestätigt." });
        var danach = await LaufAsync(books);

        Assert.AreEqual(schluessel, entschieden[0].GetProperty("schluessel").GetString());
        Assert.IsNull(Hinweis(danach, "offen", "DubletteBelegnummer"));
        Assert.AreEqual("Entschieden", Hinweis(danach, "entschieden", "DubletteBelegnummer")!.Value.GetProperty("zustand").GetString());
        Assert.AreEqual(1, danach.GetProperty("zahlen").GetProperty("entschieden").GetInt32());
        Assert.AreNotEqual(JsonValueKind.Null, danach.GetProperty("vorherigerLauf").ValueKind);

        // A change of one of the Buchungen: the decision no longer holds, the hint is open again with the old decision beside it.
        var change = Rechnung(books, netto: 210m);
        change["version"] = erste.GetProperty("version").GetInt32();
        using var update = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{erste.GetProperty("id").GetGuid()}", change);
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode, await update.Content.ReadAsStringAsync());
        var geaendert = Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value;

        Assert.AreEqual("GeaendertSeitEntscheidung", geaendert.GetProperty("zustand").GetString());
        Assert.AreEqual("Zwei Teilrechnungen mit derselben Nummer, vom Lieferanten bestätigt.", geaendert.GetProperty("entscheidung").GetProperty("begruendung").GetString());

        // Taking the decision back.
        var entscheidung = geaendert.GetProperty("entscheidung");
        using var zurueck = await books.Client.DeleteAsync($"{books.Pruefung}/entscheidungen/{entscheidung.GetProperty("id").GetGuid()}?version={entscheidung.GetProperty("version").GetInt32()}");
        using var nochmal = await books.Client.DeleteAsync($"{books.Pruefung}/entscheidungen/{entscheidung.GetProperty("id").GetGuid()}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual("Entscheidung nicht gefunden", (await ProblemAsync(nochmal, HttpStatusCode.NotFound)).Title);
        Assert.AreEqual("Offen", Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value.GetProperty("zustand").GetString());

        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=200");
        var entries = log!.Entries.Where(entry => entry.EntityType == "Pruefentscheidung").Select(entry => entry.Action).ToList();
        CollectionAssert.AreEquivalent(new[] { "Created", "Deleted" }, entries, "Decisions are in the change log; runs are not.");
        Assert.IsFalse(log.Entries.Any(entry => entry.EntityType == "Prueflauf"));
    }

    [TestMethod]
    public async Task Entscheiden_NeedsAReasonAndAScope_AndOnlyTakesHintsFoundNow()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        var schluessel = Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value.GetProperty("schluessel").GetString();

        using var ohneGrund = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = " " });
        using var ohneJahr = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { schluessel = new[] { schluessel }, begruendung = "Grund." });
        using var ohneHinweis = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = Array.Empty<string>(), begruendung = "Grund." });
        using var unbekannt = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel, "DubletteBelegnummer|Buchung:erfunden" }, begruendung = "Grund." });
        using var falscherZeitraum = await books.Client.PostAsJsonAsync($"{books.Pruefung}/laeufe", new { jahr = 2026, zeitraum = "2026-Q9" });
        using var keinUvaZeitraum = await books.Client.GetAsync($"{books.Pruefung}/stand?jahr=2026&zeitraum=2026-Q2");
        using var ohneJahrLauf = await books.Client.PostAsJsonAsync($"{books.Pruefung}/laeufe", new { zeitraum = (string?)null });

        Assert.AreEqual(HttpStatusCode.BadRequest, ohneGrund.StatusCode);
        StringAssert.Contains(await ohneGrund.Content.ReadAsStringAsync(), "begruendung");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
        StringAssert.Contains(await ohneJahr.Content.ReadAsStringAsync(), "jahr");
        StringAssert.Contains(await ohneHinweis.Content.ReadAsStringAsync(), "schluessel");
        Assert.AreEqual("Nicht mehr aktuell", (await ProblemAsync(unbekannt, HttpStatusCode.Conflict)).Title);
        StringAssert.Contains((await ProblemAsync(falscherZeitraum, HttpStatusCode.BadRequest)).Title, "nicht übernommen");
        Assert.AreEqual(HttpStatusCode.BadRequest, keinUvaZeitraum.StatusCode, "A Mandant without UVA has no periods to choose.");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahrLauf.StatusCode);
        Assert.AreEqual(0, (await LaufAsync(books)).GetProperty("zahlen").GetProperty("entschieden").GetInt32(), "Nothing was decided.");
    }

    [TestMethod]
    public async Task Pruefung_OfAnotherMandant_CanNeitherBeRunNorDecidedNorTakenBack()
    {
        using var first = await NewBooksAsync("Mandant mit Prüfung");
        using var second = await NewBooksAsync("Mandant ohne Prüfung", alsoFor: first.User);
        using var stranger = await NewBooksAsync("Fremder Mandant");
        await PostOkAsync(first.Client, $"{first.Path}/buchungen", Rechnung(first));
        await PostOkAsync(first.Client, $"{first.Path}/buchungen", Rechnung(first));
        var schluessel = Hinweis(await LaufAsync(first), "offen", "DubletteBelegnummer")!.Value.GetProperty("schluessel").GetString();
        var entscheidung = (await PostOkAsync(first.Client, $"{first.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Bewusst so." }))[0];
        var id = entscheidung.GetProperty("id").GetGuid();

        // The user of both Mandanten sees in each address only that Mandant: the key is not a hint there, the decision unknown.
        using var decideViaSecond = await first.Client.PostAsJsonAsync($"{second.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Bewusst so." });
        using var deleteViaSecond = await first.Client.DeleteAsync($"{second.Pruefung}/entscheidungen/{id}");
        var laufSecond = await PostOkAsync(first.Client, $"{second.Pruefung}/laeufe", new { jahr = 2026 });

        // Someone without access to the first Mandant gets nothing at all.
        using var foreignRun = await stranger.Client.PostAsJsonAsync($"{first.Pruefung}/laeufe", new { jahr = 2026 });
        using var foreignStand = await stranger.Client.GetAsync($"{first.Pruefung}/stand?jahr=2026");
        using var foreignDecide = await stranger.Client.PostAsJsonAsync($"{first.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Fremd." });
        using var foreignDelete = await stranger.Client.DeleteAsync($"{first.Pruefung}/entscheidungen/{id}");

        Assert.AreEqual(HttpStatusCode.Conflict, decideViaSecond.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deleteViaSecond.StatusCode);
        Assert.AreEqual(0, laufSecond.GetProperty("offen").GetArrayLength() + laufSecond.GetProperty("entschieden").GetArrayLength());
        foreach (var response in new[] { foreignRun, foreignStand, foreignDecide, foreignDelete })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
        }

        Assert.AreEqual(1, (await LaufAsync(first)).GetProperty("zahlen").GetProperty("entschieden").GetInt32(), "The decision of the first Mandant stays.");
    }

    [TestMethod]
    public async Task DemoMode_ShowsADuplicate_AHundredfoldAmount_AndANearlyEqualPartner_ButNoErrorOfTheFirstQuarter()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var sonnenstrom = (await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten"))!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");
        var path = $"/api/mandanten/{sonnenstrom.Id}/pruefung";

        var jahr = await PostOkAsync(demo, $"{path}/laeufe", new { jahr = 2026 });
        var q1 = await demo.GetFromJsonAsync<JsonElement>($"{path}/stand?jahr=2026&zeitraum=2026-Q1");

        var regeln = jahr.GetProperty("offen").EnumerateArray().Select(hinweis => hinweis.GetProperty("regel").GetString()).ToList();
        CollectionAssert.IsSubsetOf(new[] { "DubletteBelegnummer", "BetragFaktor", "PartnerAehnlich" }, regeln, string.Join(", ", regeln));
        StringAssert.Contains(Hinweis(jahr, "offen", "BetragFaktor")!.Value.GetProperty("text").GetString(), "415,80 €");
        Assert.HasCount(4, jahr.GetProperty("zeitraeume").EnumerateArray(), "The quarters of the year to choose from.");
        Assert.AreEqual(0, q1.GetProperty("zahlen").GetProperty("fehler").GetInt32(), "The reported first quarter is in order.");
    }

    [TestMethod]
    public async Task Pruefung_IsClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var stand = $"{books.Pruefung}/stand?jahr=2026";
        var lauf = $"{books.Pruefung}/laeufe";

        using var standAdmin = await admin.GetAsync(stand);
        using var standPasswordOnly = await passwordOnly.GetAsync(stand);
        using var standAnonymous = await anonymous.GetAsync(stand);
        using var laufAdmin = await admin.PostAsJsonAsync(lauf, new { jahr = 2026 });
        using var laufPasswordOnly = await passwordOnly.PostAsJsonAsync(lauf, new { jahr = 2026 });
        using var laufAnonymous = await anonymous.PostAsJsonAsync(lauf, new { jahr = 2026 });

        Assert.AreEqual(HttpStatusCode.NotFound, standAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, standPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, standAnonymous.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, laufAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, laufPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, laufAnonymous.StatusCode);
    }
}
