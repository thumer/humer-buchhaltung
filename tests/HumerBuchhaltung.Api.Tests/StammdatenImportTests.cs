using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Bringing whole Mandanten into the system from a seed file. All data is fictitious.</summary>
[TestClass]
public sealed class StammdatenImportTests
{
    private const string ImportPath = "/api/admin/stammdaten-import";

    private static ApiFactory s_factory = null!;

    private sealed record ErrorRow(string Path, string Message);

    private sealed record MandantRow(string Name, string Outcome, int Records, string[] AssignedUsers, string[] UnknownUsers, ErrorRow[] Errors);

    private sealed record ReportBody(bool TrialRun, bool Stored, MandantRow[] Mandanten);

    private sealed record OwnMandant(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>A small but complete Mandant; the name makes each test independent of the others.</summary>
    private static object Seed(string name, string? userEmail = null, string iban = "AT61 1904 3002 3457 3201", string plantSite = "wiese") => new
    {
        mandanten = new[]
        {
            new
            {
                name,
                type = "Personengemeinschaft",
                users = userEmail is null ? Array.Empty<string>() : [userEmail, "niemand@example.invalid"],
                stammdaten = new { officialName = $"{name} GesbR", uid = "ATU12345678" },
                personen = new[]
                {
                    new { key = "anna", data = new { firstName = "Anna", lastName = "Muster" } },
                    new { key = "bernd", data = new { firstName = "Bernd", lastName = "Beispiel" } },
                },
                verteilungen = new[] { new { validFrom = "2012-04-01", anteile = new[] { new { person = "anna", sharePercent = 50 }, new { person = "bernd", sharePercent = 50 } } } },
                steuerprofile = new[] { new { validFrom = "2012-04-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal" } },
                bankkonten = new[] { new { label = "Firmenkonto", iban, isActive = true } },
                kategorien = new[] { new { key = "einspeisung", data = new { name = "Einspeisung", kind = "Einnahme", isActive = true, sortOrder = 10 } } },
                geschaeftspartner = new[] { new { defaultKategorie = "einspeisung", data = new { name = "Stromabnehmer Muster AG", isCustomer = true } } },
                standorte = new[] { new { key = "wiese", data = new { name = "Musterwiese" } } },
                anlagen = new[] { new { key = "tracker", standort = plantSite, data = new { name = "PV Tracker", kind = "Photovoltaik", powerKwp = 18.4, einspeisung = "Volleinspeisung" } } },
                zaehlpunkte = new[] { new { standort = "wiese", anlage = "tracker", data = new { label = "Einspeisung Wiese", direction = "Einspeisung" } } },
            },
        },
    };

    private static async Task<ReportBody> ImportAsync(HttpClient admin, object seed, bool trialRun = false)
    {
        using var response = await admin.PostAsJsonAsync($"{ImportPath}?trialRun={(trialRun ? "true" : "false")}", seed);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ReportBody>())!;
    }

    [TestMethod]
    public async Task Import_CreatesTheMandantWithAllItsStammdaten_ForTheNamedUsers()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var name = $"Import {Guid.NewGuid():N}";

        var report = await ImportAsync(admin, Seed(name, member.Email));
        var own = await memberHttp.GetFromJsonAsync<OwnMandant[]>("/api/mandanten");
        var path = $"/api/mandanten/{own!.Single(mandant => mandant.Name == name).Id}";
        var stammdaten = await memberHttp.GetFromJsonAsync<JsonElement>($"{path}/stammdaten");
        var keys = await memberHttp.GetFromJsonAsync<JsonElement[]>($"{path}/beteiligungen");
        var partners = await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/geschaeftspartner");
        var categories = await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/kategorien");
        var meters = await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/zaehlpunkte");
        var plants = await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/anlagen");
        using var asAdmin = await admin.GetAsync($"{path}/stammdaten");

        var imported = report.Mandanten.Single();
        Assert.IsTrue(report.Stored);
        Assert.AreEqual("Created", imported.Outcome);
        Assert.AreEqual(12, imported.Records);
        CollectionAssert.AreEqual(new[] { member.Email }, imported.AssignedUsers);
        CollectionAssert.AreEqual(new[] { "niemand@example.invalid" }, imported.UnknownUsers, "Unknown addresses are reported, not created.");
        Assert.AreEqual($"{name} GesbR", stammdaten.GetProperty("officialName").GetString());
        Assert.AreEqual(2, keys!.Single().GetProperty("anteile").GetArrayLength());
        Assert.AreEqual(categories!.Single().Id, partners!.Single().Data.GetProperty("defaultKategorieId").GetGuid(), "Keys of the file become real references.");
        Assert.AreEqual(plants!.Single().Id, meters!.Single().Data.GetProperty("technischeAnlageId").GetGuid());
        Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, "Importing gives the administrator no access to the Mandant.");
    }

    [TestMethod]
    public async Task Import_OfAFileWithoutTheFieldsAddedLater_GivesTheirDefaults()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var name = $"Alte Datei {Guid.NewGuid():N}";

        var report = await ImportAsync(admin, Seed(name, member.Email));
        var path = await PathOfAsync(memberHttp, name);
        var profile = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/steuerprofile"))!.Single().Data;
        var category = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/kategorien"))!.Single().Data;
        var partner = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/geschaeftspartner"))!.Single().Data;
        var vorlagen = await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/vorlagen");

        Assert.AreEqual(12, report.Mandanten.Single().Records, "The same records as before.");
        Assert.AreEqual("Istbesteuerung", profile.GetProperty("versteuerungsart").GetString());
        Assert.AreEqual(0, category.GetProperty("auswertungszeilen").GetArrayLength());
        Assert.IsFalse(category.GetProperty("regelmaessigWiederkehrend").GetBoolean());
        Assert.IsFalse(category.GetProperty("nichtAnsetzbar").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, category.GetProperty("nichtAnsetzbareKostenart").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, category.GetProperty("ueblicherPrivatanteilProzent").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, partner.GetProperty("defaultSteuerschluessel").ValueKind);
        Assert.IsEmpty(vorlagen!);
    }

    [TestMethod]
    public async Task Import_TakesTheNewFields_AndVorlagenThatReferToPartnerKategorieAndAnlageByKey()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var name = $"Neue Felder {Guid.NewGuid():N}";
        var seed = SeedWithVorlage(name, member.Email, partnerKey: "abnehmer");

        var report = await ImportAsync(admin, seed);
        var path = await PathOfAsync(memberHttp, name);
        var profile = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/steuerprofile"))!.Single().Data;
        var category = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/kategorien"))!.Single();
        var partner = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/geschaeftspartner"))!.Single();
        var plant = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/anlagen"))!.Single();
        var vorlage = (await memberHttp.GetFromJsonAsync<Stored[]>($"{path}/vorlagen"))!.Single().Data;

        Assert.AreEqual("Created", report.Mandanten.Single().Outcome, string.Join(", ", report.Mandanten.Single().Errors.Select(error => error.Path)));
        Assert.AreEqual("Sollbesteuerung", profile.GetProperty("versteuerungsart").GetString());
        Assert.AreEqual("Erloese", category.Data.GetProperty("auswertungszeilen")[0].GetProperty("zeile").GetString());
        Assert.IsTrue(category.Data.GetProperty("regelmaessigWiederkehrend").GetBoolean());
        Assert.AreEqual("RC", partner.Data.GetProperty("defaultSteuerschluessel").GetString());
        Assert.AreEqual(partner.Id, vorlage.GetProperty("geschaeftspartnerId").GetGuid());
        Assert.AreEqual(category.Id, vorlage.GetProperty("kategorieId").GetGuid());
        Assert.AreEqual(plant.Id, vorlage.GetProperty("technischeAnlageId").GetGuid());
    }

    [TestMethod]
    public async Task Import_OfAVorlageWithAnUnknownPartnerKey_StoresNothing_AndSaysWhere()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var name = $"Vorlage ohne Partner {Guid.NewGuid():N}";

        var report = await ImportAsync(admin, SeedWithVorlage(name, null, partnerKey: null));

        Assert.AreEqual("Invalid", report.Mandanten.Single().Outcome);
        CollectionAssert.AreEqual(new[] { "vorlagen[0].geschaeftspartner" }, report.Mandanten.Single().Errors.Select(error => error.Path).ToArray());
        Assert.IsFalse(report.Stored);
    }

    private static async Task<string> PathOfAsync(HttpClient member, string name)
    {
        var own = await member.GetFromJsonAsync<OwnMandant[]>("/api/mandanten");
        return $"/api/mandanten/{own!.Single(mandant => mandant.Name == name).Id}";
    }

    /// <summary>A Mandant with every field added after the first import, and one Vorlage.</summary>
    private static object SeedWithVorlage(string name, string? userEmail, string? partnerKey) => new
    {
        mandanten = new[]
        {
            new
            {
                name,
                type = "Personengemeinschaft",
                users = userEmail is null ? Array.Empty<string>() : [userEmail],
                steuerprofile = new[] { new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal", versteuerungsart = "Sollbesteuerung" } },
                kategorien = new[] { new { key = "einspeisung", data = new { name = "Einspeisung", kind = "Einnahme", isActive = true, sortOrder = 10, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } }, regelmaessigWiederkehrend = true } } },
                geschaeftspartner = new[] { new { key = partnerKey, defaultKategorie = "einspeisung", data = new { name = "Stromabnehmer Muster AG", isCustomer = true, defaultSteuerschluessel = "RC" } } },
                standorte = new[] { new { key = "wiese", data = new { name = "Musterwiese" } } },
                anlagen = new[] { new { key = "tracker", standort = "wiese", data = new { name = "PV Tracker", kind = "Photovoltaik", powerKwp = 18.4, einspeisung = "Volleinspeisung" } } },
                vorlagen = new[] { new { geschaeftspartner = "abnehmer", kategorie = "einspeisung", anlage = "tracker", data = new { bezeichnung = "Gutschrift Einspeisung", art = "Einnahme", steuerschluessel = "RC", rhythmus = "Monatlich", erwartetBrutto = 180.00m, zahlungsweg = "Bank", erwartetAb = "2026-01-01", isActive = true } } },
            },
        },
    };

    [TestMethod]
    public async Task TrialRun_ReportsWhatWouldHappen_AndStoresNothing()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var name = $"Probelauf {Guid.NewGuid():N}";

        var report = await ImportAsync(admin, Seed(name), trialRun: true);
        var all = await admin.GetStringAsync("/api/admin/mandanten");

        Assert.IsTrue(report.TrialRun);
        Assert.IsFalse(report.Stored);
        Assert.AreEqual("Created", report.Mandanten.Single().Outcome);
        Assert.DoesNotContain(name, all);
    }

    [TestMethod]
    public async Task Import_WithAnyError_StoresNothingAtAll_AndSaysWhereTheErrorIs()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var name = $"Fehlerhaft {Guid.NewGuid():N}";

        var report = await ImportAsync(admin, Seed(name, iban: "AT00 falsch", plantSite: "gibt es nicht"));
        var all = await admin.GetStringAsync("/api/admin/mandanten");

        var errors = report.Mandanten.Single().Errors;
        Assert.IsFalse(report.Stored);
        Assert.AreEqual("Invalid", report.Mandanten.Single().Outcome);
        Assert.IsTrue(errors.Any(error => error.Path == "bankkonten[0].iban" && error.Message.Contains("IBAN", StringComparison.Ordinal)));
        Assert.IsTrue(errors.Any(error => error.Path == "anlagen[0].standort"), "A key that is not in the file must be reported.");
        Assert.DoesNotContain(name, all);
    }

    [TestMethod]
    public async Task Import_NeverTouchesAnExistingMandant()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var name = $"Schon da {Guid.NewGuid():N}";
        await ImportAsync(admin, Seed(name, member.Email));

        var second = await ImportAsync(admin, Seed(name.ToUpperInvariant(), member.Email));
        var own = await memberHttp.GetFromJsonAsync<OwnMandant[]>("/api/mandanten");
        var persons = await memberHttp.GetFromJsonAsync<Stored[]>($"/api/mandanten/{own!.Single().Id}/personen");

        Assert.AreEqual("Skipped", second.Mandanten.Single().Outcome);
        Assert.AreEqual(0, second.Mandanten.Single().Records);
        Assert.HasCount(1, own!);
        Assert.HasCount(2, persons!, "The second import must not add to the existing Mandant.");
    }

    [TestMethod]
    public async Task Import_IsForAdministratorsOnly()
    {
        var (memberClient, _) = await s_factory.SignInNewUserAsync();
        using var member = memberClient;
        using var anonymous = s_factory.CreateWebClient();
        var seed = Seed($"Unerlaubt {Guid.NewGuid():N}");

        using var asMember = await member.PostAsJsonAsync(ImportPath, seed);
        using var withoutSession = await anonymous.PostAsJsonAsync(ImportPath, seed);

        Assert.AreEqual(HttpStatusCode.Forbidden, asMember.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
    }

    [TestMethod]
    public async Task DemoSeed_IsValid_AndFillsTheDemoMode()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();

        var own = await demo.GetFromJsonAsync<OwnMandant[]>("/api/mandanten");
        var all = await demo.GetStringAsync("/api/admin/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");
        var plants = await demo.GetFromJsonAsync<Stored[]>($"/api/mandanten/{sonnenstrom.Id}/anlagen");
        var categories = await demo.GetFromJsonAsync<Stored[]>($"/api/mandanten/{sonnenstrom.Id}/kategorien");
        var vorlagen = await demo.GetFromJsonAsync<Stored[]>($"/api/mandanten/{sonnenstrom.Id}/vorlagen");
        var privat = own!.Single(mandant => mandant.Name == "Anna Muster privat");
        var lohnzettel = await demo.GetFromJsonAsync<JsonElement>($"/api/mandanten/{privat.Id}/lohnzettel?jahr=2025");

        // The demo user works in all three Mandanten, the private one for the Arbeitnehmerveranlagung included.
        Assert.HasCount(3, own!);
        Assert.Contains("Anna Muster privat", all);
        CollectionAssert.AreEqual(
            new[] { "Muster Software GmbH", "Beispiel-Gesundheitskasse" },
            lohnzettel.GetProperty("lohnzettel").EnumerateArray().Select(entry => entry.GetProperty("bezugsauszahlendeStelle").GetString()).ToArray(),
            "The employer for the whole year, then a month of Krankengeld.");
        CollectionAssert.AreEqual(new[] { 2026, 2025 }, lohnzettel.GetProperty("jahre").EnumerateArray().Select(entry => entry.GetInt32()).ToArray());
        Assert.HasCount(3, plants!);
        Assert.AreEqual("Einspeisung", categories![0].Data.GetProperty("name").GetString(), "Einnahmen come before Ausgaben.");
        Assert.HasCount(6, vorlagen!, "The Vorlagen of the prototype.");
        Assert.AreEqual(2, categories!.Count(category => category.Data.GetProperty("nichtAnsetzbar").GetBoolean()));
        Assert.AreEqual(40m, categories!.Single(category => category.Data.GetProperty("name").GetString() == "Telefon und Internet").Data.GetProperty("ueblicherPrivatanteilProzent").GetDecimal(), "A usual Privatanteil the Buchung form proposes.");
        Assert.IsTrue(DemoSeed.Load().Mandanten!.All(mandant => mandant.Users!.All(email => email.EndsWith("@example.invalid", StringComparison.Ordinal))));
    }
}
