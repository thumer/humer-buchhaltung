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
                anlagen = new[] { new { key = "tracker", standort = plantSite, data = new { name = "PV Tracker", kind = "Photovoltaik", powerKwp = 19.89, einspeisung = "Volleinspeisung" } } },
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

        // The demo user, although an administrator, works in two of the three Mandanten only.
        Assert.HasCount(2, own!);
        Assert.Contains("Anna Muster privat", all);
        Assert.HasCount(3, plants!);
        Assert.AreEqual("Einspeisung", categories![0].Data.GetProperty("name").GetString(), "Einnahmen come before Ausgaben.");
        Assert.IsTrue(DemoSeed.Load().Mandanten!.All(mandant => mandant.Users!.All(email => email.EndsWith("@example.invalid", StringComparison.Ordinal))));
    }
}
