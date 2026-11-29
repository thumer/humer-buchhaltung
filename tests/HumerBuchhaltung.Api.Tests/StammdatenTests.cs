using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Master data of a Mandant through the API, with all values fictitious.</summary>
[TestClass]
public sealed class StammdatenTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>A new Mandant and a client of a user who may work in it.</summary>
    private static async Task<(HttpClient Client, string Path, AppUser User)> NewMandantAsync(string name = "Sonnenstrom Muster", AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return (client, $"/api/mandanten/{mandant.Id}", user);
        }
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static object Person(string lastName = "Muster") => new { firstName = "Anna", lastName, birthDate = "1980-01-02", email = "anna.muster@example.invalid" };

    [TestMethod]
    public async Task Person_CanBeCreatedListedChangedAndDeleted()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;

        var created = await CreateAsync(client, $"{path}/personen", Person());
        using var update = await client.PutAsJsonAsync($"{path}/personen/{created.Id}", Person("Beispiel"));
        var listed = await client.GetFromJsonAsync<Stored[]>($"{path}/personen");
        using var delete = await client.DeleteAsync($"{path}/personen/{created.Id}");
        var afterDelete = await client.GetFromJsonAsync<Stored[]>($"{path}/personen");

        Assert.AreEqual("Muster", created.Data.GetProperty("lastName").GetString());
        Assert.AreEqual("1980-01-02", created.Data.GetProperty("birthDate").GetString());
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode);
        Assert.AreEqual("Beispiel", listed!.Single().Data.GetProperty("lastName").GetString());
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.IsEmpty(afterDelete!);
    }

    [TestMethod]
    public async Task Input_IsChecked_AndTheAnswerSaysInGermanWhatIsWrong()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;

        using var account = await client.PostAsJsonAsync($"{path}/bankkonten", new { label = "", iban = "AT00 falsch", isActive = true });
        var errors = await ErrorsAsync(account);
        var stored = await client.GetFromJsonAsync<Stored[]>($"{path}/bankkonten");

        Assert.AreEqual("Bitte ausfüllen.", errors["label"][0]);
        Assert.Contains("keine gültige IBAN", errors["iban"][0]);
        Assert.IsEmpty(stored!, "An invalid input must not be stored.");
    }

    [TestMethod]
    public async Task MandantStammdaten_AreEmptyAtFirst_AndKeptAfterSaving()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;

        var before = await client.GetFromJsonAsync<JsonElement>($"{path}/stammdaten");
        using var save = await client.PutAsJsonAsync($"{path}/stammdaten", new { officialName = "Sonnenstrom Muster GesbR", uid = "atu 12345678", city = "Musterdorf", foundedOn = "2005-04-01" });
        using var invalid = await client.PutAsJsonAsync($"{path}/stammdaten", new { uid = "falsch" });
        var after = await client.GetFromJsonAsync<JsonElement>($"{path}/stammdaten");

        Assert.AreEqual(JsonValueKind.Null, before.GetProperty("officialName").ValueKind);
        Assert.AreEqual(HttpStatusCode.OK, save.StatusCode);
        Assert.IsTrue((await ErrorsAsync(invalid)).ContainsKey("uid"));
        Assert.AreEqual("Sonnenstrom Muster GesbR", after.GetProperty("officialName").GetString());
        Assert.AreEqual("ATU12345678", after.GetProperty("uid").GetString());
        Assert.AreEqual("2005-04-01", after.GetProperty("foundedOn").GetString());
    }

    [TestMethod]
    public async Task Steuerprofil_StartsOnOneDayOnlyOnce()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;
        var profile = new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal" };

        await CreateAsync(client, $"{path}/steuerprofile", profile);
        using var second = await client.PostAsJsonAsync($"{path}/steuerprofile", profile);
        await CreateAsync(client, $"{path}/steuerprofile", profile with { validFrom = "2027-01-01" });
        var listed = await client.GetFromJsonAsync<Stored[]>($"{path}/steuerprofile");

        Assert.Contains("schon einen Eintrag", (await ErrorsAsync(second))["validFrom"][0]);
        CollectionAssert.AreEqual(
            new[] { "2027-01-01", "2026-01-01" },
            listed!.Select(entry => entry.Data.GetProperty("validFrom").GetString()).ToArray(),
            "The newest profile comes first.");
    }

    [TestMethod]
    public async Task Beteiligungen_FormOneKeyPerStartDate_AndMustAddUpToOneHundred()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;
        var first = await CreateAsync(client, $"{path}/personen", Person("Muster"));
        var second = await CreateAsync(client, $"{path}/personen", Person("Beispiel"));

        using var incomplete = await client.PutAsJsonAsync($"{path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = first.Id, sharePercent = 60 }, new { personId = second.Id, sharePercent = 30 } } });
        using var half = await client.PutAsJsonAsync($"{path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = first.Id, sharePercent = 50 }, new { personId = second.Id, sharePercent = 50 } } });
        using var replaced = await client.PutAsJsonAsync($"{path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = first.Id, sharePercent = 100 } } });
        var keys = await client.GetFromJsonAsync<JsonElement[]>($"{path}/beteiligungen");
        using var deletePerson = await client.DeleteAsync($"{path}/personen/{first.Id}");
        using var deleteKey = await client.DeleteAsync($"{path}/beteiligungen/2026-01-01");
        using var deleteAgain = await client.DeleteAsync($"{path}/beteiligungen/2026-01-01");

        Assert.Contains("100 %", (await ErrorsAsync(incomplete))["anteile"][0]);
        Assert.AreEqual(HttpStatusCode.OK, half.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, replaced.StatusCode);
        Assert.HasCount(1, keys!);
        Assert.AreEqual(1, keys![0].GetProperty("anteile").GetArrayLength(), "Saving for the same day replaces the key.");
        Assert.AreEqual(HttpStatusCode.Conflict, deletePerson.StatusCode, "A person with a Beteiligung cannot be deleted.");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteKey.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [TestMethod]
    public async Task Standort_WithAnlageAndZaehlpunkt_CannotBeDeleted_UntilTheyAreGone()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;
        var site = await CreateAsync(client, $"{path}/standorte", new { name = "Musterwiese" });
        var plant = await CreateAsync(client, $"{path}/anlagen", new { standortId = site.Id, name = "Tracker", kind = "Photovoltaik", powerKwp = 19.89, einspeisung = "Volleinspeisung", inOperationSince = "2012-04-24" });
        var meter = await CreateAsync(client, $"{path}/zaehlpunkte", new { standortId = site.Id, label = "Einspeisung Wiese", direction = "Einspeisung", technischeAnlageId = plant.Id });

        using var blocked = await client.DeleteAsync($"{path}/standorte/{site.Id}");
        using var deleteMeter = await client.DeleteAsync($"{path}/zaehlpunkte/{meter.Id}");
        using var deletePlant = await client.DeleteAsync($"{path}/anlagen/{plant.Id}");
        using var allowed = await client.DeleteAsync($"{path}/standorte/{site.Id}");

        Assert.AreEqual(19.89m, plant.Data.GetProperty("powerKwp").GetDecimal());
        Assert.AreEqual(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.AreEqual("Wird noch verwendet", (await blocked.Content.ReadFromJsonAsync<ProblemDetails>())?.Title);
        Assert.AreEqual(HttpStatusCode.OK, deleteMeter.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, deletePlant.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode);
    }

    [TestMethod]
    public async Task Record_CannotPointIntoAnotherMandant_EvenForAUserOfBoth()
    {
        var (client, firstPath, user) = await NewMandantAsync("Erster Mandant");
        using var both = client;
        var (otherClient, secondPath, _) = await NewMandantAsync("Zweiter Mandant", alsoFor: user);
        using var other = otherClient;
        var foreignSite = await CreateAsync(both, $"{secondPath}/standorte", new { name = "Standort des zweiten Mandanten" });
        var foreignCategory = await CreateAsync(both, $"{secondPath}/kategorien", new { name = "Fremde Kategorie", kind = "Ausgabe", isActive = true });

        using var meter = await both.PostAsJsonAsync($"{firstPath}/zaehlpunkte", new { standortId = foreignSite.Id, label = "Falsch verknüpft", direction = "Bezug" });
        using var partner = await both.PostAsJsonAsync($"{firstPath}/geschaeftspartner", new { name = "Lieferant", isSupplier = true, defaultKategorieId = foreignCategory.Id });

        Assert.Contains("existiert in diesem Mandanten nicht", (await ErrorsAsync(meter))["standortId"][0]);
        Assert.IsTrue((await ErrorsAsync(partner)).ContainsKey("defaultKategorieId"));
    }

    [TestMethod]
    public async Task Record_OfAnotherMandant_CanNeitherBeSeenChangedNorDeleted()
    {
        var (client, firstPath, user) = await NewMandantAsync("Mandant mit Person");
        using var both = client;
        var (otherClient, secondPath, _) = await NewMandantAsync("Mandant ohne Person", alsoFor: user);
        using var other = otherClient;
        var person = await CreateAsync(both, $"{firstPath}/personen", Person());

        // The user may work in both Mandanten, but each address shows its own Mandant only.
        var listedInSecond = await both.GetFromJsonAsync<Stored[]>($"{secondPath}/personen");
        using var update = await both.PutAsJsonAsync($"{secondPath}/personen/{person.Id}", Person("Übernommen"));
        using var delete = await both.DeleteAsync($"{secondPath}/personen/{person.Id}");

        // The other user has no access to the first Mandant at all.
        using var foreignList = await other.GetAsync($"{firstPath}/personen");
        using var foreignUpdate = await other.PutAsJsonAsync($"{firstPath}/personen/{person.Id}", Person("Übernommen"));
        using var foreignStammdaten = await other.GetAsync($"{firstPath}/stammdaten");

        var unchanged = await both.GetFromJsonAsync<Stored[]>($"{firstPath}/personen");
        Assert.IsEmpty(listedInSecond!);
        Assert.AreEqual(HttpStatusCode.NotFound, update.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignList.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignUpdate.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignStammdaten.StatusCode);
        Assert.AreEqual("Muster", unchanged!.Single().Data.GetProperty("lastName").GetString());
    }

    [TestMethod]
    public async Task Stammdaten_AreClosedToAdministratorsWithoutAccess_AndToRequestsWithoutSession()
    {
        var (client, path, _) = await NewMandantAsync();
        using var member = client;
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();

        foreach (var resource in new[] { "stammdaten", "personen", "beteiligungen", "steuerprofile", "bankkonten", "kategorien", "geschaeftspartner", "standorte", "anlagen", "zaehlpunkte" })
        {
            using var asMember = await member.GetAsync($"{path}/{resource}");
            using var asAdmin = await admin.GetAsync($"{path}/{resource}");
            using var withoutSession = await anonymous.GetAsync($"{path}/{resource}");

            Assert.AreEqual(HttpStatusCode.OK, asMember.StatusCode, resource);
            Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, resource);
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode, resource);
        }
    }

    [TestMethod]
    public async Task ChangeLog_ShowsStammdatenWithNamesInsteadOfIds_AndOnlyToTheMandant()
    {
        var (client, path, _) = await NewMandantAsync();
        using var member = client;
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var site = await CreateAsync(member, $"{path}/standorte", new { name = "Musterwiese" });
        var meter = await CreateAsync(member, $"{path}/zaehlpunkte", new { standortId = site.Id, label = "Einspeisung Wiese", direction = "Einspeisung" });
        using var update = await member.PutAsJsonAsync($"{path}/zaehlpunkte/{meter.Id}", new { standortId = site.Id, label = "Einspeisung Wiese", direction = "Bezug" });

        var log = await member.GetFromJsonAsync<AuditPageBody>($"{path}/audit");
        using var administrative = await admin.GetAsync("/api/admin/audit?take=200");
        var administrativeText = await administrative.Content.ReadAsStringAsync();

        var changed = log!.Entries.First(entry => entry.EntityType == "Zaehlpunkt" && entry.Action == "Changed");
        var created = log.Entries.First(entry => entry.EntityType == "Zaehlpunkt" && entry.Action == "Created");
        CollectionAssert.AreEqual(new[] { new ChangeRow("Direction", "Einspeisung", "Bezug") }, changed.Changes);
        CollectionAssert.Contains(created.Changes, new ChangeRow("Standort", null, "Musterwiese"));
        Assert.AreEqual("Einspeisung Wiese", created.EntityLabel);
        Assert.DoesNotContain("Einspeisung Wiese", administrativeText, "Master data of a Mandant is not an administrative matter.");
    }
}
