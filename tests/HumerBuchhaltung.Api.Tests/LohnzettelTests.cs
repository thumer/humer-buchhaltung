using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Lohnzettel of the Arbeitnehmerveranlagung through the API: entering, changing and deleting them, the list of a year,
/// their PDF among the Belege, the change log, and every forbidden access. All values fictitious.
/// </summary>
[TestClass]
public sealed class LohnzettelTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    private sealed record LohnzettelVerweisBody(Guid Id, int Jahr, string BezugsauszahlendeStelle);

    private sealed record BelegMitLohnzettel(Guid Id, string Zustand, Guid? BuchungId, LohnzettelVerweisBody? Lohnzettel);

    /// <summary>A private Mandant, a client of a person who may work in it, and the start of its routes.</summary>
    private sealed record Privat(HttpClient Client, AppUser User, Guid MandantId, string Path) : IDisposable
    {
        public string Lohnzettel => $"{Path}/lohnzettel";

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

    private static async Task<Privat> NewPrivatAsync(string name = "Anna Probe privat")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Privatperson" });
            var mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return new Privat(client, user, mandantId, $"/api/mandanten/{mandantId}");
        }
    }

    /// <summary>One employer for the whole year, every field filled; fictitious figures.</summary>
    internal static Dictionary<string, object?> Arbeitgeber(int jahr = 2025, Guid? belegId = null, string stelle = "Beispiel Werkstätten GmbH") =>
        new()
        {
            ["jahr"] = jahr,
            ["bezugsauszahlendeStelle"] = stelle,
            ["art"] = "Arbeitgeber",
            ["von"] = $"{jahr}-01-01",
            ["bis"] = $"{jahr}-12-31",
            ["bruttobezuege"] = 41_250.00m,
            ["steuerfreieBezuege"] = 310.00m,
            ["sonstigeBezuege"] = 5_890.00m,
            ["svBeitraegeSonstigeBezuege"] = 1_006.19m,
            ["svBeitraegeLaufendeBezuege"] = 6_040.52m,
            ["uebrigeAbzuege"] = 372.00m,
            ["steuerpflichtigeBezuege"] = 28_637.48m,
            ["anrechenbareLohnsteuer"] = 3_871.25m,
            ["pendlerpauschale"] = 372.00m,
            ["pendlereuro"] = 24.00m,
            ["homeofficeTage"] = 42,
            ["homeofficePauschaleArbeitgeber"] = 126.00m,
            ["belegId"] = belegId,
            ["notiz"] = "Ausdruck vom Februar.",
        };

    /// <summary>A month of Krankengeld, only the required fields.</summary>
    private static Dictionary<string, object?> Krankengeld(int jahr = 2025, int monat = 3) =>
        new()
        {
            ["jahr"] = jahr,
            ["bezugsauszahlendeStelle"] = "Muster-Krankenkasse",
            ["art"] = "Krankenkasse",
            ["von"] = new DateOnly(jahr, monat, 1),
            ["bis"] = new DateOnly(jahr, monat, 1).AddMonths(1).AddDays(-1),
            ["bruttobezuege"] = 812.44m,
            ["steuerpflichtigeBezuege"] = 812.44m,
            ["anrechenbareLohnsteuer"] = 61.10m,
        };

    private static Dictionary<string, object?> With(Dictionary<string, object?> eingabe, string field, object? value)
    {
        eingabe[field] = value;
        return eingabe;
    }

    private static async Task<JsonElement> CreateOkAsync(Privat privat, Dictionary<string, object?> eingabe)
    {
        using var response = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, eingabe);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static async Task<JsonElement> JahrAsync(Privat privat, int jahr) =>
        await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Lohnzettel}?jahr={jahr}");

    private static Guid Id(JsonElement lohnzettel) => lohnzettel.GetProperty("id").GetGuid();

    private static int Version(JsonElement lohnzettel) => lohnzettel.GetProperty("version").GetInt32();

    private static async Task<Guid> UploadAsync(Privat privat, string marker)
    {
        using var response = await BelegeTests.UploadAsync(privat.Client, privat.Path, TestFiles.Pdf(marker), $"{marker}.pdf");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;
    }

    private static async Task<BelegMitLohnzettel> BelegAsync(Privat privat, Guid id) =>
        (await privat.Client.GetFromJsonAsync<BelegMitLohnzettel>($"{privat.Path}/belege/{id}"))!;

    private static async Task<Guid[]> BelegeAsync(Privat privat, string filter) =>
        [.. (await privat.Client.GetFromJsonAsync<BelegMitLohnzettel[]>($"{privat.Path}/belege?filter={filter}"))!.Select(beleg => beleg.Id)];

    [TestMethod]
    public async Task Create_ReturnsEveryField_AndGetReadsTheSame()
    {
        using var privat = await NewPrivatAsync();

        var created = await CreateOkAsync(privat, Arbeitgeber());
        var read = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Lohnzettel}/{Id(created)}");

        Assert.AreEqual(2025, created.GetProperty("jahr").GetInt32());
        Assert.AreEqual("Beispiel Werkstätten GmbH", created.GetProperty("bezugsauszahlendeStelle").GetString());
        Assert.AreEqual("Arbeitgeber", created.GetProperty("art").GetString());
        Assert.AreEqual(("2025-01-01", "2025-12-31"), (created.GetProperty("von").GetString(), created.GetProperty("bis").GetString()));
        Assert.AreEqual(41_250.00m, created.GetProperty("bruttobezuege").GetDecimal());
        Assert.AreEqual(310.00m, created.GetProperty("steuerfreieBezuege").GetDecimal());
        Assert.AreEqual(5_890.00m, created.GetProperty("sonstigeBezuege").GetDecimal());
        Assert.AreEqual(1_006.19m, created.GetProperty("svBeitraegeSonstigeBezuege").GetDecimal());
        Assert.AreEqual(6_040.52m, created.GetProperty("svBeitraegeLaufendeBezuege").GetDecimal());
        Assert.AreEqual(372.00m, created.GetProperty("uebrigeAbzuege").GetDecimal());
        Assert.AreEqual(28_637.48m, created.GetProperty("steuerpflichtigeBezuege").GetDecimal());
        Assert.AreEqual(3_871.25m, created.GetProperty("anrechenbareLohnsteuer").GetDecimal());
        Assert.AreEqual(372.00m, created.GetProperty("pendlerpauschale").GetDecimal());
        Assert.AreEqual(24.00m, created.GetProperty("pendlereuro").GetDecimal());
        Assert.AreEqual(42, created.GetProperty("homeofficeTage").GetInt32());
        Assert.AreEqual(126.00m, created.GetProperty("homeofficePauschaleArbeitgeber").GetDecimal());
        Assert.AreEqual(JsonValueKind.Null, created.GetProperty("belegId").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, created.GetProperty("belegDateiname").ValueKind);
        Assert.AreEqual("Ausdruck vom Februar.", created.GetProperty("notiz").GetString());
        Assert.AreEqual(0, Version(created));
        Assert.AreEqual(created.GetRawText(), read.GetRawText());
    }

    [TestMethod]
    public async Task Create_WithTheRequiredFieldsOnly_CountsTheRestAsZero()
    {
        using var privat = await NewPrivatAsync();

        var created = await CreateOkAsync(privat, Krankengeld());

        Assert.AreEqual("Krankenkasse", created.GetProperty("art").GetString());
        Assert.AreEqual(0m, created.GetProperty("sonstigeBezuege").GetDecimal());
        Assert.AreEqual(0, created.GetProperty("homeofficeTage").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, created.GetProperty("notiz").ValueKind);
    }

    [TestMethod]
    public async Task Create_AnEmptyInput_NamesEveryRequiredField_AndSavesNothing()
    {
        using var privat = await NewPrivatAsync();

        using var response = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, new { });
        var errors = await ErrorsAsync(response);

        CollectionAssert.AreEquivalent(
            new[] { "jahr", "bezugsauszahlendeStelle", "art", "von", "bis", "bruttobezuege", "steuerpflichtigeBezuege", "anrechenbareLohnsteuer" },
            errors.Keys.ToArray());
        Assert.AreEqual(0, (await JahrAsync(privat, 2025)).GetProperty("lohnzettel").GetArrayLength());
    }

    [TestMethod]
    public async Task Create_SaysInGermanWhatIsWrong_ForEveryRuleOfTheLohnzettel()
    {
        using var privat = await NewPrivatAsync();
        var falsch = Arbeitgeber();
        falsch["von"] = "2024-12-01";
        falsch["bis"] = "2026-01-31";
        falsch["sonstigeBezuege"] = -5m;
        falsch["pendlereuro"] = 1.005m;
        falsch["homeofficeTage"] = 400;
        falsch["notiz"] = new string('n', 2001);

        using var response = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, falsch);
        var errors = await ErrorsAsync(response);
        using var verkehrt = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, With(With(Arbeitgeber(), "von", "2025-07-01"), "bis", "2025-06-30"));
        using var zuHoch = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, With(Arbeitgeber(), "steuerpflichtigeBezuege", 41_250.01m));
        using var zuVieleTage = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, With(Krankengeld(), "homeofficeTage", 32));
        using var jahr = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, With(Arbeitgeber(), "jahr", 1999));

        Assert.AreEqual("Der Tag muss im Jahr des Lohnzettels liegen.", errors["von"].Single());
        Assert.AreEqual("Der Tag muss im Jahr des Lohnzettels liegen.", errors["bis"].Single());
        Assert.AreEqual("Bitte den Betrag ohne Minus angeben, wie er auf dem Lohnzettel steht.", errors["sonstigeBezuege"].Single());
        Assert.IsTrue(errors.ContainsKey("pendlereuro"), "Not whole cents.");
        Assert.AreEqual("Bitte zwischen 0 und 366 Tage angeben.", errors["homeofficeTage"].Single());
        Assert.IsTrue(errors.ContainsKey("notiz"), "Too long.");
        Assert.AreEqual("„Bis“ darf nicht vor „Von“ liegen.", (await ErrorsAsync(verkehrt))["bis"].Single());
        Assert.Contains("Kennzahl 245", (await ErrorsAsync(zuHoch))["steuerpflichtigeBezuege"].Single());
        Assert.Contains("Zeitraum", (await ErrorsAsync(zuVieleTage))["homeofficeTage"].Single());
        Assert.IsTrue((await ErrorsAsync(jahr)).ContainsKey("jahr"));
        Assert.AreEqual(0, (await JahrAsync(privat, 2025)).GetProperty("lohnzettel").GetArrayLength());
    }

    [TestMethod]
    public async Task Update_TakesTheNewFigures_BasedOnTheVersionRead_AStaleOneIsRefused()
    {
        using var privat = await NewPrivatAsync();
        var created = await CreateOkAsync(privat, Arbeitgeber());
        var path = $"{privat.Lohnzettel}/{Id(created)}";

        using var ohneVersion = await privat.Client.PutAsJsonAsync(path, Arbeitgeber());
        using var update = await privat.Client.PutAsJsonAsync(path, With(With(Arbeitgeber(), "anrechenbareLohnsteuer", 3_900.00m), "version", Version(created)));
        var changed = await update.Content.ReadFromJsonAsync<JsonElement>();
        using var stale = await privat.Client.PutAsJsonAsync(path, With(With(Arbeitgeber(), "homeofficeTage", 10), "version", Version(created)));
        using var invalid = await privat.Client.PutAsJsonAsync(path, With(With(Arbeitgeber(), "bruttobezuege", null), "version", Version(changed)));
        var read = await privat.Client.GetFromJsonAsync<JsonElement>(path);

        Assert.AreEqual("version", (await ErrorsAsync(ohneVersion)).Keys.Single());
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode);
        Assert.AreEqual((3_900.00m, 1), (changed.GetProperty("anrechenbareLohnsteuer").GetDecimal(), Version(changed)));
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(stale, HttpStatusCode.Conflict)).Title);
        Assert.IsTrue((await ErrorsAsync(invalid)).ContainsKey("bruttobezuege"));
        Assert.AreEqual((3_900.00m, 42, 1), (read.GetProperty("anrechenbareLohnsteuer").GetDecimal(), read.GetProperty("homeofficeTage").GetInt32(), Version(read)));
    }

    [TestMethod]
    public async Task Delete_RemovesTheLohnzettel_AndReturnsIt_AStaleVersionIsRefused()
    {
        using var privat = await NewPrivatAsync();
        var created = await CreateOkAsync(privat, Arbeitgeber());
        var path = $"{privat.Lohnzettel}/{Id(created)}";
        using (var update = await privat.Client.PutAsJsonAsync(path, With(Arbeitgeber(), "version", 0)))
        {
            Assert.AreEqual(HttpStatusCode.OK, update.StatusCode);
        }

        using var stale = await privat.Client.DeleteAsync($"{path}?version=0");
        using var delete = await privat.Client.DeleteAsync($"{path}?version=1");
        var deleted = await delete.Content.ReadFromJsonAsync<JsonElement>();
        using var again = await privat.Client.DeleteAsync(path);
        using var read = await privat.Client.GetAsync(path);

        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(stale, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.AreEqual(Id(created), Id(deleted));
        Assert.AreEqual("Beispiel Werkstätten GmbH", deleted.GetProperty("bezugsauszahlendeStelle").GetString());
        Assert.AreEqual("Lohnzettel nicht gefunden", (await ProblemAsync(again, HttpStatusCode.NotFound)).Title);
        Assert.AreEqual(HttpStatusCode.NotFound, read.StatusCode);
    }

    [TestMethod]
    public async Task UnknownLohnzettel_AnswersNotFound_OnEveryStep()
    {
        using var privat = await NewPrivatAsync();
        var path = $"{privat.Lohnzettel}/{Guid.NewGuid()}";

        using var get = await privat.Client.GetAsync(path);
        using var put = await privat.Client.PutAsJsonAsync(path, With(Arbeitgeber(), "version", 0));
        using var delete = await privat.Client.DeleteAsync(path);

        Assert.AreEqual(HttpStatusCode.NotFound, get.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, put.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, delete.StatusCode);
    }

    [TestMethod]
    public async Task List_ShowsTheLohnzettelOfTheYearInTheOrderOfTheirPeriods_AndTheYearsThatHaveAny()
    {
        using var privat = await NewPrivatAsync();
        var krankengeld = await CreateOkAsync(privat, Krankengeld(monat: 3));
        var arbeitgeber = await CreateOkAsync(privat, Arbeitgeber());
        var spaeter = await CreateOkAsync(privat, With(With(With(Arbeitgeber(stelle: "Zweite Muster AG"), "von", "2025-09-01"), "homeofficeTage", 0), "bis", "2025-12-31"));
        await CreateOkAsync(privat, Arbeitgeber(2023));
        await CreateOkAsync(privat, Arbeitgeber(2026));

        var jahr = await JahrAsync(privat, 2025);
        var leer = await JahrAsync(privat, 2024);

        Assert.AreEqual(2025, jahr.GetProperty("jahr").GetInt32());
        CollectionAssert.AreEqual(
            new[] { Id(arbeitgeber), Id(krankengeld), Id(spaeter) },
            jahr.GetProperty("lohnzettel").EnumerateArray().Select(Id).ToArray());
        CollectionAssert.AreEqual(new[] { 2026, 2025, 2023 }, jahr.GetProperty("jahre").EnumerateArray().Select(entry => entry.GetInt32()).ToArray());
        Assert.AreEqual(0, leer.GetProperty("lohnzettel").GetArrayLength());
        CollectionAssert.AreEqual(new[] { 2026, 2025, 2023 }, leer.GetProperty("jahre").EnumerateArray().Select(entry => entry.GetInt32()).ToArray());
    }

    [TestMethod]
    [DataRow("", "Bitte ein Jahr angeben.")]
    [DataRow("?jahr=1999", "Bitte ein Jahr zwischen 2000 und 2100 angeben.")]
    [DataRow("?jahr=2101", "Bitte ein Jahr zwischen 2000 und 2100 angeben.")]
    public async Task List_WithoutAValidYear_SaysSo(string query, string message)
    {
        using var privat = await NewPrivatAsync();

        using var response = await privat.Client.GetAsync($"{privat.Lohnzettel}{query}");

        Assert.AreEqual(message, (await ErrorsAsync(response))["jahr"].Single());
    }

    [TestMethod]
    [DataRow("?jahr=")]
    [DataRow("?jahr=%20")]
    [DataRow("?jahr=2025&jahr=2026")]
    [DataRow("?jahr=zwanzig")]
    public async Task List_ReadsTheYearStrictly(string query)
    {
        using var privat = await NewPrivatAsync();

        using var response = await privat.Client.GetAsync($"{privat.Lohnzettel}{query}");

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task Lohnzettel_OfAnotherMandant_AreNotFound_AndItsBelegIsUnknown()
    {
        using var privat = await NewPrivatAsync();
        using var fremd = await NewPrivatAsync("Bernd Probe privat");
        var fremderLohnzettel = await CreateOkAsync(fremd, Arbeitgeber());
        var fremderBeleg = await UploadAsync(fremd, "Fremder Lohnzettel");
        var fremderPfad = $"{fremd.Lohnzettel}/{Id(fremderLohnzettel)}";

        // The other person's client, at the other Mandant's addresses.
        using var list = await privat.Client.GetAsync($"{fremd.Lohnzettel}?jahr=2025");
        using var get = await privat.Client.GetAsync(fremderPfad);
        using var create = await privat.Client.PostAsJsonAsync(fremd.Lohnzettel, Arbeitgeber());
        using var put = await privat.Client.PutAsJsonAsync(fremderPfad, With(Arbeitgeber(), "version", 0));
        using var delete = await privat.Client.DeleteAsync(fremderPfad);

        // The own Mandant's addresses with the other Mandant's IDs.
        using var getOwnPath = await privat.Client.GetAsync($"{privat.Lohnzettel}/{Id(fremderLohnzettel)}");
        using var withForeignBeleg = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber(belegId: fremderBeleg));

        foreach (var response in new[] { list, get, create, put, delete, getOwnPath })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage!.RequestUri!.ToString());
        }

        Assert.Contains("gibt es in diesem Mandanten nicht", (await ErrorsAsync(withForeignBeleg))["belegId"].Single());
        Assert.AreEqual(1, (await JahrAsync(fremd, 2025)).GetProperty("lohnzettel").GetArrayLength(), "Nothing of the other Mandant changed.");
        Assert.AreEqual("Offen", (await BelegAsync(fremd, fremderBeleg)).Zustand);
        Assert.AreEqual(0, (await JahrAsync(privat, 2025)).GetProperty("lohnzettel").GetArrayLength());
    }

    [TestMethod]
    public async Task Lohnzettel_AreClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var privat = await NewPrivatAsync();
        var created = await CreateOkAsync(privat, Arbeitgeber());
        var path = $"{privat.Lohnzettel}/{Id(created)}";
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        foreach (var get in new[] { $"{privat.Lohnzettel}?jahr=2025", path })
        {
            using var asAdmin = await admin.GetAsync(get);
            using var withoutSecondFactor = await passwordOnly.GetAsync(get);
            using var withoutSession = await anonymous.GetAsync(get);

            Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, get);
            Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode, get);
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode, get);
        }

        using var createAsAdmin = await admin.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber());
        using var updateAsAdmin = await admin.PutAsJsonAsync(path, With(Arbeitgeber(), "version", 0));
        using var deleteAsAdmin = await admin.DeleteAsync(path);
        using var createPasswordOnly = await passwordOnly.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber());
        using var deleteWithoutSession = await anonymous.DeleteAsync(path);
        Assert.AreEqual(HttpStatusCode.NotFound, createAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, updateAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deleteAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, createPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, deleteWithoutSession.StatusCode);
        Assert.AreEqual(1, (await JahrAsync(privat, 2025)).GetProperty("lohnzettel").GetArrayLength());
    }

    [TestMethod]
    public async Task ChangingRequests_WithoutTheClientHeader_AreRefused()
    {
        using var privat = await NewPrivatAsync();
        var created = await CreateOkAsync(privat, Arbeitgeber());
        privat.Client.DefaultRequestHeaders.Remove(ApiFactory.ClientHeader);

        using var create = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber());
        using var update = await privat.Client.PutAsJsonAsync($"{privat.Lohnzettel}/{Id(created)}", With(Arbeitgeber(), "version", 0));
        using var delete = await privat.Client.DeleteAsync($"{privat.Lohnzettel}/{Id(created)}");
        var list = await JahrAsync(privat, 2025);

        foreach (var response in new[] { create, update, delete })
        {
            Assert.AreEqual("Anfrage abgelehnt", (await ProblemAsync(response, HttpStatusCode.BadRequest)).Title);
        }

        Assert.AreEqual(Version(created), Version(list.GetProperty("lohnzettel")[0]), "Reading needs no header; nothing changed.");
    }

    [TestMethod]
    public async Task ChangeLog_RecordsCreatingChangingAndDeleting()
    {
        using var privat = await NewPrivatAsync();
        var created = await CreateOkAsync(privat, Arbeitgeber());
        var path = $"{privat.Lohnzettel}/{Id(created)}";
        using (var update = await privat.Client.PutAsJsonAsync(path, With(With(Arbeitgeber(), "homeofficeTage", 50), "version", 0)))
        {
            Assert.AreEqual(HttpStatusCode.OK, update.StatusCode);
        }

        using (var delete = await privat.Client.DeleteAsync(path))
        {
            Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        }

        var log = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/audit?take=200");

        var entries = log.GetProperty("entries").EnumerateArray()
            .Where(entry => entry.GetProperty("entityType").GetString() == "Lohnzettel")
            .Select(entry => (entry.GetProperty("entityLabel").GetString(), entry.GetProperty("action").GetString()))
            .ToList();
        CollectionAssert.AreEquivalent(
            new[]
            {
                ("Lohnzettel 2025, Beispiel Werkstätten GmbH", "Created"),
                ("Lohnzettel 2025, Beispiel Werkstätten GmbH", "Changed"),
                ("Lohnzettel 2025, Beispiel Werkstätten GmbH", "Deleted"),
            },
            entries);
        var changed = log.GetProperty("entries").EnumerateArray().Single(entry => entry.GetProperty("entityType").GetString() == "Lohnzettel" && entry.GetProperty("action").GetString() == "Changed");
        var fields = changed.GetProperty("changes").EnumerateArray().Select(change => change.GetProperty("field").GetString()).ToArray();
        CollectionAssert.AreEqual(new[] { "HomeofficeTage" }, fields, "Only what changed.");
    }

    [TestMethod]
    public async Task Beleg_LaidToALohnzettel_IsZugeordnet_AndLeavesTheBelegpruefung()
    {
        using var privat = await NewPrivatAsync();
        var pdf = await UploadAsync(privat, "Lohnzettel 2025");
        var anderer = await UploadAsync(privat, "Kontoauszug");
        var vorher = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2025");

        var created = await CreateOkAsync(privat, Arbeitgeber(belegId: pdf));
        var beleg = await BelegAsync(privat, pdf);
        var nachher = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2025");
        using var sameFileAgain = await BelegeTests.UploadAsync(privat.Client, privat.Path, TestFiles.Pdf("Lohnzettel 2025"), "nochmal.pdf");
        var duplicate = await sameFileAgain.Content.ReadFromJsonAsync<JsonElement>();

        Assert.AreEqual(pdf, created.GetProperty("belegId").GetGuid());
        Assert.AreEqual("Lohnzettel 2025.pdf", created.GetProperty("belegDateiname").GetString());
        Assert.AreEqual(("Zugeordnet", (Guid?)null), (beleg.Zustand, beleg.BuchungId));
        Assert.AreEqual(new LohnzettelVerweisBody(Id(created), 2025, "Beispiel Werkstätten GmbH"), beleg.Lohnzettel);
        CollectionAssert.AreEqual(new[] { anderer }, await BelegeAsync(privat, "Offen"));
        CollectionAssert.AreEqual(new[] { pdf }, await BelegeAsync(privat, "Zugeordnet"));
        Assert.AreEqual(2, vorher.GetProperty("belege").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(1, nachher.GetProperty("belege").GetProperty("anzahl").GetInt32());
        Assert.IsTrue(duplicate.GetProperty("duplicate").GetBoolean());
        Assert.AreEqual("Zugeordnet", duplicate.GetProperty("beleg").GetProperty("zustand").GetString());
        Assert.AreEqual(Id(created), duplicate.GetProperty("beleg").GetProperty("lohnzettel").GetProperty("id").GetGuid());
    }

    [TestMethod]
    public async Task Beleg_OfALohnzettel_CanNeitherBeDiscardedNorDeletedNorRecognized_NorTakenTwice()
    {
        using var privat = await NewPrivatAsync();
        var pdf = await UploadAsync(privat, "Lohnzettel 2025");
        await CreateOkAsync(privat, Arbeitgeber(belegId: pdf));

        using var discard = await privat.Client.PostAsync($"{privat.Path}/belege/{pdf}/discard", null);
        using var delete = await privat.Client.DeleteAsync($"{privat.Path}/belege/{pdf}");
        using var deleteMitVorschlag = await privat.Client.DeleteAsync($"{privat.Path}/belege/{pdf}?mitVorschlag=true");
        using var recognize = await privat.Client.PostAsJsonAsync($"{privat.Path}/belege/{pdf}/erkennung", new { });
        using var zweiter = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber(2026, pdf));

        foreach (var response in new[] { discard, delete, deleteMitVorschlag, recognize })
        {
            Assert.Contains("Lohnzettel", (await ProblemAsync(response, HttpStatusCode.Conflict)).Detail!, response.RequestMessage!.RequestUri!.ToString());
        }

        Assert.Contains("anderen Lohnzettel", (await ErrorsAsync(zweiter))["belegId"].Single());
        var beleg = await BelegAsync(privat, pdf);
        Assert.AreEqual("Zugeordnet", beleg.Zustand, "The Beleg is still there and still with its Lohnzettel.");
        Assert.AreEqual(1, (await JahrAsync(privat, 2026)).GetProperty("jahre").GetArrayLength(), "Only 2025 has a Lohnzettel.");
    }

    [TestMethod]
    public async Task Beleg_ThatIsDiscarded_IsNotLaidToALohnzettel()
    {
        using var privat = await NewPrivatAsync();
        var pdf = await UploadAsync(privat, "Verworfener Ausdruck");
        using (var discard = await privat.Client.PostAsync($"{privat.Path}/belege/{pdf}/discard", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, discard.StatusCode);
        }

        using var response = await privat.Client.PostAsJsonAsync(privat.Lohnzettel, Arbeitgeber(belegId: pdf));

        Assert.Contains("Belegprüfung wartet", (await ErrorsAsync(response))["belegId"].Single());
    }

    [TestMethod]
    public async Task Beleg_TakenOutOfItsLohnzettel_OrOfADeletedOne_WaitsInTheBelegpruefungAgain()
    {
        using var privat = await NewPrivatAsync();
        var erster = await UploadAsync(privat, "Lohnzettel erster Ausdruck");
        var zweiter = await UploadAsync(privat, "Lohnzettel zweiter Ausdruck");
        var created = await CreateOkAsync(privat, Arbeitgeber(belegId: erster));
        var path = $"{privat.Lohnzettel}/{Id(created)}";

        // Keeping the own Beleg on a change is fine; swapping it frees the first.
        using var keep = await privat.Client.PutAsJsonAsync(path, With(Arbeitgeber(belegId: erster), "version", 0));
        using var swap = await privat.Client.PutAsJsonAsync(path, With(Arbeitgeber(belegId: zweiter), "version", 1));
        var nachTausch = (await BelegAsync(privat, erster), await BelegAsync(privat, zweiter));
        using var delete = await privat.Client.DeleteAsync($"{path}?version=2");
        var nachLoeschen = await BelegAsync(privat, zweiter);
        using var deleteBeleg = await privat.Client.DeleteAsync($"{privat.Path}/belege/{erster}");

        Assert.AreEqual(HttpStatusCode.OK, keep.StatusCode, await keep.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.OK, swap.StatusCode, await swap.Content.ReadAsStringAsync());
        Assert.AreEqual(("Offen", (LohnzettelVerweisBody?)null), (nachTausch.Item1.Zustand, nachTausch.Item1.Lohnzettel));
        Assert.AreEqual("Zugeordnet", nachTausch.Item2.Zustand);
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.AreEqual(("Offen", (LohnzettelVerweisBody?)null), (nachLoeschen.Zustand, nachLoeschen.Lohnzettel));
        Assert.AreEqual(HttpStatusCode.OK, deleteBeleg.StatusCode, "A Beleg freed again can be deleted like any waiting one.");
        CollectionAssert.AreEqual(new[] { zweiter }, await BelegeAsync(privat, "Offen"));
    }
}
