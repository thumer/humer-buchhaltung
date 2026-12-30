using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Belegerkennung through the API, with a stand-in for the service outside that answers per file:
/// a complete result becomes one Vorschlag with the Beleg, never a Buchung; an incomplete one is kept
/// without a Vorschlag; a second run replaces only an unconfirmed Vorschlag and only on request; every
/// failure of the service has a sentence; every forbidden access is refused. All values are invented.
/// </summary>
[TestClass]
public sealed class BelegerkennungTests
{
    private static ApiFactory s_factory = null!;
    private static readonly FakeErkennung s_erkennung = new();

    private sealed record Workspace(HttpClient Client, Guid MandantId, string Path, Guid Partner, Guid Einspeisung) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private sealed record PositionBody(string? Bezeichnung, Guid? KategorieId, string? Steuerschluessel, decimal? Netto, decimal? Umsatzsteuer, decimal? Brutto);

    private sealed record BuchungDataBody(string? Art, Guid? GeschaeftspartnerId, string? Belegnummer, DateOnly? Belegdatum, string? Zahlungsweg, PositionBody[] Positionen);

    private sealed record FeldBody(string Feld, string Label, string? Text, string Sicherheit, double? Konfidenz);

    private sealed record NichtGefundenBody(string Feld, string Label, string? Gelesen);

    private sealed record ErkennungBody(
        Guid BelegId,
        string Quelle,
        int? Seiten,
        Guid? VorschlagId,
        bool VorschlagOffen,
        BuchungDataBody Buchung,
        FeldBody[] Felder,
        NichtGefundenBody[] NichtGefunden,
        string[] Hinweise,
        string[] FehltFuerVorschlag);

    private sealed record StatusBody(bool Verfuegbar, int MaxSeiten);

    private sealed record VorschlagBuchungBody(Guid Id, string Status, string Herkunft, string Belegnummer, int Version);

    private sealed record VorschlagBody(VorschlagBuchungBody Buchung, string? Bezeichnung, string[]? Hinweise);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IBelegErkennung>();
                services.AddSingleton<IBelegErkennung>(s_erkennung);
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Workspace> NewWorkspaceAsync(string name = "Sonnenstrom Muster")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);

            await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            var einspeisung = Kategorie.Create(Guid.CreateVersion7(), mandantId, new KategorieData("Einspeisung", KategorieKind.Einnahme, true, 1, [], null));
            var partner = Geschaeftspartner.Create(
                Guid.CreateVersion7(),
                mandantId,
                new GeschaeftspartnerData("Stromabnehmer Muster AG", "ATU87654321", null, null, "Wien", "AT", true, false, null, [], [], einspeisung.Id, null, "RC"));
            books.AddRange(einspeisung, partner);
            await books.SaveChangesAsync();
            return new Workspace(client, mandantId, $"/api/mandanten/{mandantId}", partner.Id, einspeisung.Id);
        }
    }

    /// <summary>A stored PDF with its own content, and what the stand-in is to read off it.</summary>
    private static async Task<Guid> BelegAsync(Workspace work, Func<ErkannterBeleg, ErkannterBeleg>? change = null, BelegErkennungProblem? problem = null) =>
        (await BelegMitPruefsummeAsync(work, change, problem)).Id;

    private static async Task<(Guid Id, string Sha256)> BelegMitPruefsummeAsync(Workspace work, Func<ErkannterBeleg, ErkannterBeleg>? change = null, BelegErkennungProblem? problem = null)
    {
        var content = TestFiles.Pdf($"Gutschrift {Guid.NewGuid():N}");
        s_erkennung.Answers[Convert.ToHexStringLower(SHA256.HashData(content))] = problem is { } failed
            ? BelegErkennungAntwort.Failed(failed)
            : BelegErkennungAntwort.Ok((change ?? (beleg => beleg))(Gutschrift()));
        using var upload = await BelegeTests.UploadAsync(work.Client, work.Path, content, "gutschrift.pdf");
        Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode, await upload.Content.ReadAsStringAsync());
        var beleg = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg;
        return (beleg.Id, beleg.Sha256);
    }

    private static Erkannt<T> E<T>(T wert, double konfidenz = 0.95) => new(wert, konfidenz, new ErkannteStelle(1));

    private static ErkannterBeleg Gutschrift() => new()
    {
        Quelle = "Stand-in der Tests",
        Seiten = 1,
        Belegart = E(ErkannteBelegart.Gutschrift),
        AusstellerName = E("Stromabnehmer Muster AG"),
        AusstellerUid = E("ATU87654321"),
        Belegnummer = E("GS-2026-11-0042"),
        Belegdatum = E(new DateOnly(2026, 11, 3)),
        LeistungBis = E(new DateOnly(2026, 10, 31)),
        SummeNetto = E(168.56m),
        SummeUmsatzsteuer = E(0m),
        SummeBrutto = E(168.56m),
        UebergangSteuerschuld = E(true),
    };

    private static Task<HttpResponseMessage> ErkennenAsync(Workspace work, Guid belegId, bool? ersetzen = null) =>
        work.Client.PostAsJsonAsync($"{work.Path}/belege/{belegId}/erkennung", new { ersetzen });

    private static async Task<ErkennungBody> ErkennenOkAsync(Workspace work, Guid belegId, bool? ersetzen = null)
    {
        using var response = await ErkennenAsync(work, belegId, ersetzen);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ErkennungBody>())!;
    }

    private static async Task<VorschlagBody[]> VorschlaegeAsync(Workspace work) =>
        (await work.Client.GetFromJsonAsync<VorschlagBody[]>($"{work.Path}/vorschlaege"))!;

    [TestMethod]
    public async Task Status_SaysThatRecognitionIsSetUp()
    {
        using var work = await NewWorkspaceAsync();

        var status = await work.Client.GetFromJsonAsync<StatusBody>($"{work.Path}/belege/erkennung");

        Assert.AreEqual(new StatusBody(true, 7), status);
    }

    [TestMethod]
    public async Task Erkennen_CompleteCreditNote_HandsInOneVorschlagWithTheBeleg_AndBooksNothing()
    {
        using var work = await NewWorkspaceAsync();
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);

        var erkannt = await ErkennenOkAsync(work, belegId);

        Assert.IsNotNull(erkannt.VorschlagId, string.Join(", ", erkannt.FehltFuerVorschlag));
        Assert.IsTrue(erkannt.VorschlagOffen);
        Assert.AreEqual(("Einnahme", work.Partner, "GS-2026-11-0042"), (erkannt.Buchung.Art, erkannt.Buchung.GeschaeftspartnerId, erkannt.Buchung.Belegnummer));
        var position = erkannt.Buchung.Positionen.Single();
        Assert.AreEqual(("RC", work.Einspeisung, 168.56m, 0m, 168.56m), (position.Steuerschluessel, position.KategorieId, position.Netto, position.Umsatzsteuer, position.Brutto));
        Assert.AreEqual("Hoch", erkannt.Felder.Single(feld => feld.Feld == "partnerId").Sicherheit);

        // One Vorschlag in the Eingang, from the recognition, with the Beleg; nothing confirmed.
        var vorschlag = (await VorschlaegeAsync(work)).Single();
        Assert.AreEqual((erkannt.VorschlagId!.Value, "Vorschlag", "Erkennung", "Belegerkennung"), (vorschlag.Buchung.Id, vorschlag.Buchung.Status, vorschlag.Buchung.Herkunft, vorschlag.Bezeichnung));
        var beleg = await work.Client.GetFromJsonAsync<BelegeTests.BelegBody>($"{work.Path}/belege/{belegId}");
        Assert.AreEqual(("Zugeordnet", erkannt.VorschlagId), (beleg!.Zustand, beleg.BuchungId));
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.IsFalse(await books.Set<Buchung>().IgnoreQueryFilters().AnyAsync(buchung => buchung.MandantId == work.MandantId && buchung.Status != BuchungStatus.Vorschlag));

        // The result is kept: shown again without asking the service.
        var kept = await work.Client.GetFromJsonAsync<ErkennungBody>($"{work.Path}/belege/{belegId}/erkennung");
        Assert.AreEqual(erkannt.VorschlagId, kept!.VorschlagId);
        Assert.AreEqual(1, s_erkennung.CallsFor(sha));
    }

    [TestMethod]
    public async Task Erkennen_Again_ReplacesTheWaitingVorschlagOnlyOnRequest()
    {
        using var work = await NewWorkspaceAsync();
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);
        var first = await ErkennenOkAsync(work, belegId);

        using var again = await ErkennenAsync(work, belegId);
        Assert.AreEqual(HttpStatusCode.Conflict, again.StatusCode);
        var problem = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.IsTrue(problem.GetProperty("ersetzbar").GetBoolean());
        Assert.AreEqual(1, s_erkennung.CallsFor(sha), "A refused request costs nothing.");

        var second = await ErkennenOkAsync(work, belegId, ersetzen: true);

        Assert.AreNotEqual(first.VorschlagId, second.VorschlagId);
        var vorschlaege = await VorschlaegeAsync(work);
        Assert.AreEqual(second.VorschlagId, vorschlaege.Single().Buchung.Id, "The earlier Vorschlag is gone.");
    }

    [TestMethod]
    public async Task Erkennen_BelegOfAConfirmedBuchung_IsRefused_AndTheBuchungStays()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work);
        var erkannt = await ErkennenOkAsync(work, belegId);
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var buchung = await books.Set<Buchung>().IgnoreQueryFilters().SingleAsync(entry => entry.Id == erkannt.VorschlagId);
            buchung.Confirm(BuchhaltungSamples.ByTester, null);
            await books.SaveChangesAsync();
        }

        using var response = await ErkennenAsync(work, belegId, ersetzen: true);

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        StringAssert.Contains((await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, "bestätigten Buchung");
        await using var after = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.AreEqual(BuchungStatus.Geprueft, (await after.Set<Buchung>().IgnoreQueryFilters().SingleAsync(entry => entry.Id == erkannt.VorschlagId)).Status);
    }

    [TestMethod]
    public async Task Erkennen_UnknownPartner_KeepsTheResultWithoutVorschlag_AndTheBelegWaits()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work, beleg => beleg with { AusstellerName = E("Unbekannte Energie GmbH"), AusstellerUid = E("ATU00000001") });

        var erkannt = await ErkennenOkAsync(work, belegId);

        Assert.IsNull(erkannt.VorschlagId);
        Assert.IsNull(erkannt.Buchung.GeschaeftspartnerId);
        CollectionAssert.Contains(erkannt.FehltFuerVorschlag, "Geschäftspartner");
        StringAssert.Contains(erkannt.NichtGefunden.Single(feld => feld.Feld == "partnerId").Gelesen, "Unbekannte Energie GmbH");
        Assert.IsEmpty(await VorschlaegeAsync(work));
        var beleg = await work.Client.GetFromJsonAsync<BelegeTests.BelegBody>($"{work.Path}/belege/{belegId}");
        Assert.AreEqual("Offen", beleg!.Zustand);

        // Reading again is charged again: only on request, and the kept result stays meanwhile.
        using var again = await ErkennenAsync(work, belegId);
        Assert.AreEqual(HttpStatusCode.Conflict, again.StatusCode);
        Assert.IsTrue((await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ersetzbar").GetBoolean());
        await ErkennenOkAsync(work, belegId, ersetzen: true);
    }

    [TestMethod]
    public async Task UnknownPartner_CreatedFromWhatWasRead_IsFoundWhenReadingAgain()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(
            work,
            beleg => beleg with { AusstellerName = E("Unbekannte Energie GmbH"), AusstellerUid = E("DE987654321"), AusstellerAnschrift = E("Musterweg 5, 01067 Musterstadt") });
        await ErkennenOkAsync(work, belegId);

        var vorschlag = (await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/belege/{belegId}/erkennung")).GetProperty("neuerPartner");
        Assert.AreEqual(
            ("Unbekannte Energie GmbH", "DE987654321", "Musterweg 5", "01067", "Musterstadt", "DE"),
            (Text("name"), Text("uid"), Text("street"), Text("postalCode"), Text("city"), Text("country")));
        using var angelegt = await work.Client.PostAsJsonAsync(
            $"{work.Path}/geschaeftspartner",
            new
            {
                name = Text("name"),
                uid = Text("uid"),
                street = Text("street"),
                postalCode = Text("postalCode"),
                city = Text("city"),
                country = Text("country"),
                ibans = vorschlag.GetProperty("ibans"),
                isCustomer = true,
                isSupplier = false,
            });
        Assert.IsTrue(angelegt.IsSuccessStatusCode, await angelegt.Content.ReadAsStringAsync());
        var partnerId = (await angelegt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var nochmal = await ErkennenOkAsync(work, belegId, ersetzen: true);

        Assert.AreEqual(partnerId, nochmal.Buchung.GeschaeftspartnerId);
        var danach = await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/belege/{belegId}/erkennung");
        Assert.AreEqual(JsonValueKind.Null, danach.GetProperty("neuerPartner").ValueKind);

        string? Text(string feld) => vorschlag.GetProperty(feld).GetString();
    }

    [TestMethod]
    public async Task OlderResultWithoutNewPartner_ProposesNameAndUid_AndSaysThatReadingAgainGetsTheAddress()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(
            work,
            beleg => beleg with { AusstellerName = E("Unbekannte Energie GmbH"), AusstellerUid = E("DE987654321"), AusstellerAnschrift = E("Musterweg 5, 01067 Musterstadt") });
        await ErkennenOkAsync(work, belegId);
        var neu = await LesenAsync();
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            // As kept before the partner was prepared: the field does not exist in the JSON.
            var zeile = await books.Set<BelegErkennung>().IgnoreQueryFilters().SingleAsync(entry => entry.BelegId == belegId);
            var json = System.Text.Json.Nodes.JsonNode.Parse(zeile.Ergebnis)!.AsObject();
            Assert.IsTrue(json.Remove("neuerPartner"));
            await books.Set<BelegErkennung>().IgnoreQueryFilters().Where(entry => entry.BelegId == belegId)
                .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.Ergebnis, json.ToJsonString()));
        }

        var alt = await LesenAsync();

        Assert.IsFalse(neu.GetProperty("partnerNachlesen").GetBoolean());
        Assert.IsTrue(alt.GetProperty("partnerNachlesen").GetBoolean());
        var partner = alt.GetProperty("neuerPartner");
        Assert.AreEqual(
            ("Unbekannte Energie GmbH", "DE987654321", "DE", null),
            (partner.GetProperty("name").GetString(), partner.GetProperty("uid").GetString(), partner.GetProperty("country").GetString(), partner.GetProperty("street").GetString()));

        async Task<JsonElement> LesenAsync() => await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/belege/{belegId}/erkennung");
    }

    private static async Task<JsonElement> BelegInListeAsync(Workspace work, Guid belegId, string filter = "Alle") =>
        (await work.Client.GetFromJsonAsync<JsonElement[]>($"{work.Path}/belege?filter={filter}"))!.Single(beleg => beleg.GetProperty("id").GetGuid() == belegId);

    [TestMethod]
    public async Task Belege_ListAndSingleRead_ShowWhatTheRecognitionRead_AndNullWithoutOne()
    {
        using var work = await NewWorkspaceAsync();
        var gelesen = await BelegAsync(work);
        var unbekannt = await BelegAsync(work, beleg => beleg with { AusstellerName = E("Unbekannte Energie GmbH"), AusstellerUid = null });
        var (ungelesen, sha) = await BelegMitPruefsummeAsync(work);
        await ErkennenOkAsync(work, gelesen);
        await ErkennenOkAsync(work, unbekannt);

        var liste = await BelegInListeAsync(work, gelesen);
        var einzeln = await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/belege/{gelesen}");
        var wartend = (await BelegInListeAsync(work, unbekannt, "Offen")).GetProperty("erkannt");
        var ohne = await BelegInListeAsync(work, ungelesen);
        var ohneEinzeln = await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/belege/{ungelesen}");

        var erkannt = liste.GetProperty("erkannt");
        Assert.AreEqual(
            ("Stromabnehmer Muster AG", "GS-2026-11-0042", "2026-11-03", 168.56m, "Einnahme"),
            (erkannt.GetProperty("partnerName").GetString(), erkannt.GetProperty("belegnummer").GetString(), erkannt.GetProperty("belegdatum").GetString(), erkannt.GetProperty("brutto").GetDecimal(), erkannt.GetProperty("art").GetString()));
        Assert.AreEqual(erkannt.ToString(), einzeln.GetProperty("erkannt").ToString(), "The single read shows the same.");
        Assert.AreEqual("Unbekannte Energie GmbH", wartend.GetProperty("partnerName").GetString(), "Not matched: the name as read.");
        Assert.AreEqual("GS-2026-11-0042", wartend.GetProperty("belegnummer").GetString());
        Assert.AreEqual(JsonValueKind.Null, ohne.GetProperty("erkannt").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, ohneEinzeln.GetProperty("erkannt").ValueKind);
        Assert.AreEqual(0, s_erkennung.CallsFor(sha), "Reading a Beleg never starts a recognition.");
    }

    [TestMethod]
    public async Task Belege_NeverShowTheRecognitionOfAnotherMandant()
    {
        using var eigene = await NewWorkspaceAsync("Eigener Mandant");
        using var andere = await NewWorkspaceAsync("Anderer Mandant");
        var belegId = await BelegAsync(eigene);
        var fremderBeleg = await BelegAsync(andere);
        await ErkennenOkAsync(andere, fremderBeleg);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var ergebnis = new BelegErkennungVorbereitung(
            new BuchungData(BuchungArt.Ausgabe, null, "FREMD-1", new DateOnly(2026, 11, 1), null, null, Zahlungsweg.Bank, null, null, [new BuchungPositionData(null, null, null, 10m, 2m, 12m, null)]),
            [],
            [new NichtGefundenesFeld("partnerId", "Geschäftspartner", "Fremde Muster GmbH")],
            [],
            ["Geschäftspartner"]);

        // A result kept in the other Mandant naming this Beleg: the database refuses it (the Beleg is named with its Mandant).
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fremd = BelegErkennung.Create(Guid.CreateVersion7(), andere.MandantId, belegId);
            fremd.Record(DateTimeOffset.UtcNow, "Stand-in der Tests", 1, null, JsonSerializer.Serialize(ergebnis, json));
            books.Add(fremd);
            await Assert.ThrowsExactlyAsync<DbUpdateException>(() => books.SaveChangesAsync());
        }

        var eigeneListe = await eigene.Client.GetFromJsonAsync<JsonElement[]>($"{eigene.Path}/belege?filter=Alle");
        Assert.AreEqual(belegId, eigeneListe!.Single().GetProperty("id").GetGuid(), "Only the own Beleg.");
        Assert.AreEqual(JsonValueKind.Null, eigeneListe!.Single().GetProperty("erkannt").ValueKind, "The other Mandant's recognition stays there.");
        Assert.AreEqual(JsonValueKind.Object, (await BelegInListeAsync(andere, fremderBeleg)).GetProperty("erkannt").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, (await eigene.Client.GetFromJsonAsync<JsonElement>($"{eigene.Path}/belege/{belegId}")).GetProperty("erkannt").ValueKind);
    }

    [TestMethod]
    public async Task Erkennen_AmountsThatDoNotAddUp_ShowTheirHintInTheEingang()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work, beleg => beleg with { SummeNetto = E(168.00m) });

        var erkannt = await ErkennenOkAsync(work, belegId);

        Assert.IsNotNull(erkannt.VorschlagId);
        var vorschlag = (await VorschlaegeAsync(work)).Single();
        Assert.IsTrue(vorschlag.Hinweise!.Any(hinweis => hinweis.Contains("passen nicht zusammen", StringComparison.Ordinal)), string.Join(" | ", vorschlag.Hinweise!));
    }

    [TestMethod]
    [DataRow(BelegErkennungProblem.NichtErreichbar, HttpStatusCode.FailedDependency, "noch einmal versuchen")]
    [DataRow(BelegErkennungProblem.FormatNichtUnterstuetzt, HttpStatusCode.UnprocessableEntity, "nicht lesen")]
    [DataRow(BelegErkennungProblem.ZuVieleSeiten, HttpStatusCode.UnprocessableEntity, "mehr Seiten")]
    [DataRow(BelegErkennungProblem.Abgelehnt, HttpStatusCode.FailedDependency, "Verwaltung")]
    [DataRow(BelegErkennungProblem.StandardwerteNichtGesetzt, HttpStatusCode.FailedDependency, "Zuordnung der Modelle")]
    public async Task Erkennen_ServiceProblem_AnswersWithASentence_AndKeepsNothing(BelegErkennungProblem problem, HttpStatusCode status, string sentence)
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work, problem: problem);

        using var response = await ErkennenAsync(work, belegId);

        Assert.AreEqual(status, response.StatusCode);
        StringAssert.Contains((await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, sentence);
        using var kept = await work.Client.GetAsync($"{work.Path}/belege/{belegId}/erkennung");
        Assert.AreEqual(HttpStatusCode.NoContent, kept.StatusCode, "Not recognised is no error.");
    }

    [TestMethod]
    public async Task Erkennen_DiscardedBeleg_IsRefused()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work);
        using (await work.Client.PostAsync($"{work.Path}/belege/{belegId}/discard", null))
        {
        }

        using var response = await ErkennenAsync(work, belegId);

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
    }

    /// <summary>Every route with the ways in that must fail: another Mandant, administrator without assignment, half a session, none, a backup token.</summary>
    [TestMethod]
    public async Task EveryRoute_RefusesEveryoneWithoutAccess()
    {
        using var work = await NewWorkspaceAsync();
        using var stranger = await NewWorkspaceAsync("Mandant eines anderen");
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);

        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using (await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword))
        {
        }

        using var anonymous = s_factory.CreateWebClient();
        using var device = s_factory.CreateWebClient();
        using (var key = RSA.Create(3072))
        {
            await BackupTests.RegisterKeyAsync(admin, key);
        }

        device.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await BackupTests.CreateTokenAsync(admin, $"NAS {Guid.NewGuid():N}")).Token);

        var routes = new (HttpMethod Method, string Path, Func<HttpContent?> Body)[]
        {
            (HttpMethod.Get, "belege/erkennung", () => null),
            (HttpMethod.Get, $"belege/{belegId}/erkennung", () => null),
            (HttpMethod.Post, $"belege/{belegId}/erkennung", () => JsonContent.Create(new { ersetzen = true })),
        };

        foreach (var (method, route, body) in routes)
        {
            foreach (var (caller, expected, who) in new[]
                     {
                         (stranger.Client, HttpStatusCode.NotFound, "user of another Mandant"),
                         (admin, HttpStatusCode.NotFound, "administrator without assignment"),
                         (passwordOnly, HttpStatusCode.Forbidden, "session without second factor"),
                         (anonymous, HttpStatusCode.Unauthorized, "no session"),
                         (device, HttpStatusCode.Unauthorized, "backup token"),
                     })
            {
                using var request = new HttpRequestMessage(method, $"{work.Path}/{route}") { Content = body() };
                using var response = await caller.SendAsync(request);
                Assert.AreEqual(expected, response.StatusCode, $"{method} {route} as {who}");
            }
        }

        // The stranger's own Mandant does not open the door to a Beleg of this one.
        using var viaOwnMandant = await stranger.Client.PostAsJsonAsync($"{stranger.Path}/belege/{belegId}/erkennung", new { });
        Assert.AreEqual(HttpStatusCode.NotFound, viaOwnMandant.StatusCode);

        // Nothing of all that reached the service or the Eingang.
        Assert.AreEqual(0, s_erkennung.CallsFor(sha));
        Assert.IsEmpty(await VorschlaegeAsync(work));
    }

    [TestMethod]
    public async Task Erkennen_WhenNotSetUp_IsOff_AndSaysSo()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await factory.SignInNewUserAsync();
            using var _ = client;
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Ohne Erkennung", type = "Personengemeinschaft" });
            var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using (await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } }))
            {
            }

            var path = $"/api/mandanten/{mandantId}";
            using var upload = await BelegeTests.UploadAsync(client, path, TestFiles.Pdf("ohne"), "ohne.pdf");
            var belegId = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;

            var status = await client.GetFromJsonAsync<StatusBody>($"{path}/belege/erkennung");
            using var response = await client.PostAsJsonAsync($"{path}/belege/{belegId}/erkennung", new { });

            Assert.AreEqual(new StatusBody(false, 0), status);
            Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
            StringAssert.Contains((await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, "nicht eingerichtet");
        }
    }

    [TestMethod]
    public async Task DemoMode_RecognisesTheInventedCreditNote_WithoutAnyCallOutside()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var sonnenstrom = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
        var path = $"/api/mandanten/{sonnenstrom}";
        var offen = (await demo.GetFromJsonAsync<BelegeTests.BelegBody[]>($"{path}/belege"))!;

        var gutschrift = await demo.PostAsJsonAsync($"{path}/belege/{offen.Single(beleg => beleg.FileName == "Gutschrift-Einspeisung-November.pdf").Id}/erkennung", new { });
        var kassenbon = await demo.PostAsJsonAsync($"{path}/belege/{offen.Single(beleg => beleg.FileName == "IMG_4705.png").Id}/erkennung", new { });

        Assert.AreEqual(HttpStatusCode.OK, gutschrift.StatusCode, await gutschrift.Content.ReadAsStringAsync());
        var erkannt = (await gutschrift.Content.ReadFromJsonAsync<ErkennungBody>())!;
        Assert.IsNotNull(erkannt.VorschlagId, string.Join(", ", erkannt.FehltFuerVorschlag) + " | " + string.Join(" | ", erkannt.Hinweise));
        Assert.AreEqual("RC", erkannt.Buchung.Positionen.Single().Steuerschluessel);
        Assert.IsTrue(erkannt.Felder.Any(feld => feld.Feld == "anlageId" && feld.Text == "PV Tracker"));
        StringAssert.StartsWith(erkannt.Quelle, "Demo-Erkennung");

        // A shop that is no partner of the demo Mandant: kept, without Vorschlag.
        var bon = (await kassenbon.Content.ReadFromJsonAsync<ErkennungBody>())!;
        Assert.IsNull(bon.VorschlagId);
        CollectionAssert.Contains(bon.FehltFuerVorschlag, "Geschäftspartner");
        gutschrift.Dispose();
        kassenbon.Dispose();
    }

    [TestMethod]
    public async Task Erkennen_EarlierVorschlagConfirmedDuringTheRun_KeepsThePaidResult_AndSaysSo()
    {
        using var work = await NewWorkspaceAsync();
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);
        var first = await ErkennenOkAsync(work, belegId);
        s_erkennung.Meanwhile[sha] = async () =>
        {
            // Someone confirms the waiting Vorschlag in the Eingang while the service reads the Beleg again.
            await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            var buchung = await books.Set<Buchung>().IgnoreQueryFilters().SingleAsync(entry => entry.Id == first.VorschlagId);
            buchung.Confirm(BuchhaltungSamples.ByTester, null);
            await books.SaveChangesAsync();
        };

        var second = await ErkennenOkAsync(work, belegId, ersetzen: true);

        Assert.IsNull(second.VorschlagId, "No second Vorschlag beside the confirmed Buchung.");
        StringAssert.Contains(second.Hinweise[0], "inzwischen bestätigt");
        var kept = await work.Client.GetFromJsonAsync<ErkennungBody>($"{work.Path}/belege/{belegId}/erkennung");
        StringAssert.Contains(kept!.Hinweise[0], "inzwischen bestätigt");
        await using var after = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.AreEqual(BuchungStatus.Geprueft, (await after.Set<Buchung>().IgnoreQueryFilters().SingleAsync(entry => entry.Id == first.VorschlagId)).Status);
    }

    [TestMethod]
    public async Task Erkennen_RequestAbortedWhileTheServiceReads_KeepsTheResult_ForTheNextVisit()
    {
        using var work = await NewWorkspaceAsync();
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);
        s_erkennung.Meanwhile[sha] = () => Task.Delay(TimeSpan.FromSeconds(1.5));

        using (var abort = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
        {
            try
            {
                using var response = await work.Client.PostAsJsonAsync($"{work.Path}/belege/{belegId}/erkennung", new { }, abort.Token);
            }
            catch (OperationCanceledException)
            {
                // The person left the page.
            }
        }

        ErkennungBody? kept = null;
        for (var attempt = 0; attempt < 50 && kept is null; attempt++)
        {
            await Task.Delay(200);
            using var get = await work.Client.GetAsync($"{work.Path}/belege/{belegId}/erkennung");
            kept = get.StatusCode == HttpStatusCode.OK ? await get.Content.ReadFromJsonAsync<ErkennungBody>() : null;
        }

        Assert.IsNotNull(kept, "Paid for and kept: shown when the Beleg is opened again.");
        Assert.IsNotNull(kept.VorschlagId);
    }

    [TestMethod]
    public async Task Erkennen_WebP_IsRefusedBeforeAnythingIsSent_WithWhatToDo()
    {
        using var work = await NewWorkspaceAsync();
        var content = TestFiles.Webp($"Foto {Guid.NewGuid():N}");
        using var upload = await BelegeTests.UploadAsync(work.Client, work.Path, content, "foto.webp");
        var beleg = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg;

        using var response = await ErkennenAsync(work, beleg.Id);

        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        StringAssert.Contains((await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, "WebP");
        Assert.AreEqual(0, s_erkennung.CallsFor(beleg.Sha256));
    }

    [TestMethod]
    public async Task Erkennen_AusgabePaidInAReportedQuarter_CountsInThatQuarterInTheEingang_AndAsksForALook()
    {
        var erkennung = new FakeErkennung();
        await using var factory = new ApiFactory(("App:Mode", "Demo"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IBelegErkennung>();
                services.AddSingleton<IBelegErkennung>(erkennung);
            },
        };
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var sonnenstrom = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
        var path = $"/api/mandanten/{sonnenstrom}";
        var content = TestFiles.Pdf($"Kassenbon {Guid.NewGuid():N}");
        erkennung.Answers[Convert.ToHexStringLower(SHA256.HashData(content))] = BelegErkennungAntwort.Ok(new ErkannterBeleg
        {
            Quelle = "Stand-in der Tests",
            Belegart = E(ErkannteBelegart.Kassenbon),
            AusstellerName = E("BAUMARKT BEISPIEL"),
            Belegnummer = E("Bon 2026-0920-11"),
            Belegdatum = E(new DateOnly(2026, 9, 20)),
            Steuerzeilen = [new ErkannteSteuerzeile(E(20m), Umsatzsteuer: E(2.00m))],
            SummeBrutto = E(12.00m),
        });
        using var upload = await BelegeTests.UploadAsync(demo, path, content, "bon.pdf");
        var belegId = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;

        using var response = await demo.PostAsJsonAsync($"{path}/belege/{belegId}/erkennung", new { });
        var erkannt = (await response.Content.ReadFromJsonAsync<ErkennungBody>())!;

        Assert.IsNotNull(erkannt.VorschlagId, string.Join(", ", erkannt.FehltFuerVorschlag));
        var vorschlag = (await demo.GetFromJsonAsync<JsonElement[]>($"{path}/vorschlaege"))!
            .Single(entry => entry.GetProperty("buchung").GetProperty("id").GetGuid() == erkannt.VorschlagId);
        Assert.AreEqual((JsonValueKind.Null, "3. Quartal 2026"), (vorschlag.GetProperty("buchung").GetProperty("nachgeholtIn").ValueKind, vorschlag.GetProperty("buchung").GetProperty("gemeldetIn").GetString()), "Q3 is reported: it counts there by its dates, as a difference to the report; nothing is caught up.");
        Assert.AreEqual(0, vorschlag.GetProperty("regelverstoesse").GetArrayLength());
        Assert.IsTrue(vorschlag.GetProperty("hinweise").EnumerateArray().Any(hinweis => hinweis.GetString()!.Contains("Zahlungsdatum", StringComparison.Ordinal)), "The assumed day of payment decides the period: a look before confirming.");
    }

    [TestMethod]
    public async Task Delete_BelegWithItsRecognitionVorschlag_AsksFirst_ThenTakesBothAndTheKeptResult()
    {
        using var work = await NewWorkspaceAsync();
        var belegId = await BelegAsync(work);
        var erkannt = await ErkennenOkAsync(work, belegId);

        using var asked = await work.Client.DeleteAsync($"{work.Path}/belege/{belegId}");
        Assert.AreEqual(HttpStatusCode.Conflict, asked.StatusCode);
        Assert.IsTrue((await asked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("vorschlag").GetBoolean());

        using var delete = await work.Client.DeleteAsync($"{work.Path}/belege/{belegId}?mitVorschlag=true");

        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode, await delete.Content.ReadAsStringAsync());
        Assert.IsEmpty(await VorschlaegeAsync(work), "The Vorschlag made of this Beleg alone is rejected with it.");
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.IsFalse(await books.Set<BelegErkennung>().IgnoreQueryFilters().AnyAsync(entry => entry.BelegId == belegId));
        Assert.IsFalse(await books.Set<Buchung>().IgnoreQueryFilters().AnyAsync(entry => entry.Id == erkannt.VorschlagId));
    }

    [TestMethod]
    public async Task Delete_WhileARecognitionOfTheMandantRuns_IsRefused_AndBothEndCleanly()
    {
        using var work = await NewWorkspaceAsync();
        var (belegId, sha) = await BelegMitPruefsummeAsync(work);
        var reading = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        s_erkennung.Meanwhile[sha] = async () =>
        {
            reading.SetResult();
            await release.Task;
        };

        var erkennen = ErkennenAsync(work, belegId);
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var refused = await work.Client.DeleteAsync($"{work.Path}/belege/{belegId}");
        release.SetResult();
        using var erkannt = await erkennen;

        Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
        StringAssert.Contains((await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, "gelesen");
        Assert.AreEqual(HttpStatusCode.OK, erkannt.StatusCode, "The recognition ends and keeps its result.");
    }

    /// <summary>The service outside, answering per file (by checksum); counts the calls.</summary>
    private sealed class FakeErkennung : IBelegErkennung
    {
        private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, BelegErkennungAntwort> Answers { get; } = new(StringComparer.Ordinal);

        /// <summary>How often the file with this checksum was read; tests of this class run side by side.</summary>
        public int CallsFor(string sha256) => _calls.GetValueOrDefault(sha256);

        public bool IsAvailable => true;

        public int MaxSeiten => 7;

        /// <summary>Runs while the service „reads“ this file, before it answers: what happens meanwhile elsewhere.</summary>
        public ConcurrentDictionary<string, Func<Task>> Meanwhile { get; } = new(StringComparer.Ordinal);

        public async Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken)
        {
            _calls.AddOrUpdate(eingabe.Sha256, 1, (_, count) => count + 1);
            if (Meanwhile.TryGetValue(eingabe.Sha256, out var meanwhile))
            {
                // Like the real binding after acceptance: the request no longer stops it.
                await meanwhile();
            }

            return Answers.TryGetValue(eingabe.Sha256, out var answer) ? answer : BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
    }
}
