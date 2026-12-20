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
        using var save = await client.PutAsJsonAsync($"{path}/stammdaten", new { officialName = "Sonnenstrom Muster GesbR", uid = "atu 12345678", city = "Musterdorf", foundedOn = "2008-03-03" });
        using var invalid = await client.PutAsJsonAsync($"{path}/stammdaten", new { uid = "falsch" });
        var after = await client.GetFromJsonAsync<JsonElement>($"{path}/stammdaten");

        Assert.AreEqual(JsonValueKind.Null, before.GetProperty("officialName").ValueKind);
        Assert.AreEqual(HttpStatusCode.OK, save.StatusCode);
        Assert.IsTrue((await ErrorsAsync(invalid)).ContainsKey("uid"));
        Assert.AreEqual("Sonnenstrom Muster GesbR", after.GetProperty("officialName").GetString());
        Assert.AreEqual("ATU12345678", after.GetProperty("uid").GetString());
        Assert.AreEqual("2008-03-03", after.GetProperty("foundedOn").GetString());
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
        var plant = await CreateAsync(client, $"{path}/anlagen", new { standortId = site.Id, name = "Tracker", kind = "Photovoltaik", powerKwp = 18.4, einspeisung = "Volleinspeisung", inOperationSince = "2013-05-14" });
        var meter = await CreateAsync(client, $"{path}/zaehlpunkte", new { standortId = site.Id, label = "Einspeisung Wiese", direction = "Einspeisung", technischeAnlageId = plant.Id });

        using var blocked = await client.DeleteAsync($"{path}/standorte/{site.Id}");
        using var deleteMeter = await client.DeleteAsync($"{path}/zaehlpunkte/{meter.Id}");
        using var deletePlant = await client.DeleteAsync($"{path}/anlagen/{plant.Id}");
        using var allowed = await client.DeleteAsync($"{path}/standorte/{site.Id}");

        Assert.AreEqual(18.4m, plant.Data.GetProperty("powerKwp").GetDecimal());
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

        foreach (var resource in new[] { "stammdaten", "personen", "beteiligungen", "steuerprofile", "bankkonten", "kategorien", "geschaeftspartner", "standorte", "anlagen", "zaehlpunkte", "vorlagen", "vorlagen/fehlend/2026" })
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

    /// <summary>
    /// The web form once sent a Kategorie without „nicht ansetzbar“, and saving reset it. An update now
    /// changes the fields it names only; this sends exactly what that form sent.
    /// </summary>
    [TestMethod]
    public async Task Update_WithoutFieldsTheCallerDoesNotKnow_KeepsThem()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;
        var category = await CreateAsync(client, $"{path}/kategorien", new
        {
            name = "Eigenleistung",
            kind = "Ausgabe",
            isActive = true,
            sortOrder = 90,
            nichtAnsetzbar = true,
            nichtAnsetzbareKostenart = "EigeneArbeitsleistung",
            hinweis = "Wird nicht erfasst.",
            regelmaessigWiederkehrend = true,
        });
        var profile = await CreateAsync(client, $"{path}/steuerprofile", new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal", versteuerungsart = "Sollbesteuerung" });
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Stromabnehmer Muster AG", isCustomer = true, defaultSteuerschluessel = "RC" });

        using var oldForm = await client.PutAsJsonAsync($"{path}/kategorien/{category.Id}", new { name = "Eigene Arbeit", kind = "Ausgabe", sortOrder = 90, isActive = true, kennzahlen = Array.Empty<object>(), note = (string?)null });
        using var profileForm = await client.PutAsJsonAsync($"{path}/steuerprofile/{profile.Id}", new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal", note = "Geändert" });
        using var partnerForm = await client.PutAsJsonAsync($"{path}/geschaeftspartner/{partner.Id}", new { name = "Stromabnehmer Muster AG", city = "Wien" });
        using var cleared = await client.PutAsJsonAsync($"{path}/geschaeftspartner/{partner.Id}", new { city = (string?)null, defaultSteuerschluessel = (string?)null });
        var categories = await client.GetFromJsonAsync<Stored[]>($"{path}/kategorien");
        var profiles = await client.GetFromJsonAsync<Stored[]>($"{path}/steuerprofile");
        var partners = await client.GetFromJsonAsync<Stored[]>($"{path}/geschaeftspartner");

        Assert.AreEqual(HttpStatusCode.OK, oldForm.StatusCode, await oldForm.Content.ReadAsStringAsync());
        var stored = categories!.Single().Data;
        Assert.AreEqual("Eigene Arbeit", stored.GetProperty("name").GetString());
        Assert.IsTrue(stored.GetProperty("nichtAnsetzbar").GetBoolean(), "Omitting a field must not reset it.");
        Assert.AreEqual("Wird nicht erfasst.", stored.GetProperty("hinweis").GetString());
        Assert.AreEqual("EigeneArbeitsleistung", stored.GetProperty("nichtAnsetzbareKostenart").GetString());
        Assert.IsTrue(stored.GetProperty("regelmaessigWiederkehrend").GetBoolean());
        Assert.AreEqual(HttpStatusCode.OK, profileForm.StatusCode);
        Assert.AreEqual("Sollbesteuerung", profiles!.Single().Data.GetProperty("versteuerungsart").GetString());
        Assert.AreEqual("Geändert", profiles!.Single().Data.GetProperty("note").GetString());
        Assert.AreEqual(HttpStatusCode.OK, partnerForm.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, cleared.StatusCode);
        Assert.AreEqual(JsonValueKind.Null, partners!.Single().Data.GetProperty("defaultSteuerschluessel").ValueKind, "A field named with null is emptied.");
        Assert.AreEqual(JsonValueKind.Null, partners!.Single().Data.GetProperty("city").ValueKind);
        Assert.IsTrue(partners!.Single().Data.GetProperty("isCustomer").GetBoolean());
    }

    [TestMethod]
    public async Task Update_WithAValueOfTheWrongKind_IsRefused_AndChangesNothing()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;
        var category = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });

        using var wrongKind = await client.PutAsJsonAsync($"{path}/kategorien/{category.Id}", new { name = "Anders", sortOrder = "zehn" });
        using var notAnObject = await client.PutAsJsonAsync($"{path}/kategorien/{category.Id}", new[] { 1, 2 });
        var unchanged = await client.GetFromJsonAsync<Stored[]>($"{path}/kategorien");

        Assert.IsTrue((await ErrorsAsync(wrongKind)).ContainsKey("$.sortOrder"));
        Assert.AreEqual(HttpStatusCode.BadRequest, notAnObject.StatusCode);
        Assert.AreEqual("Einspeisung", unchanged!.Single().Data.GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task Kategorie_Auswertungszeile_IsCheckedAgainstTheRuleSetOfTheYear()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;

        var stored = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" }, new { jahr = 2025, zeile = "Erloese" } } });
        using var wrongSide = await client.PostAsJsonAsync($"{path}/kategorien", new { name = "Netz", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } } });
        using var noRuleSet = await client.PostAsJsonAsync($"{path}/kategorien", new { name = "Alt", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2019, zeile = "Erloese" } } });

        var zeilen = stored.Data.GetProperty("auswertungszeilen");
        Assert.AreEqual(2025, zeilen[0].GetProperty("jahr").GetInt32(), "Stored by year.");
        Assert.AreEqual("Erloese", zeilen[1].GetProperty("zeile").GetString());
        Assert.Contains("Regelwerk", (await ErrorsAsync(wrongSide))["auswertungszeilen"][0]);
        Assert.Contains(BuchungenTests.JahreMitRegelwerk(), (await ErrorsAsync(noRuleSet))["auswertungszeilen"][0]);
    }

    [TestMethod]
    public async Task Geschaeftspartner_WithAKeyOfAnEarlierYear_CanStillBeSaved()
    {
        var (client, path, _) = await NewMandantAsync();
        using var _ = client;

        // USt0 exists in the rule set 2025 only; a partner that still names it must stay saveable.
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Modulkäufer Muster", isCustomer = true, defaultSteuerschluessel = "USt0" });
        using var save = await client.PutAsJsonAsync($"{path}/geschaeftspartner/{partner.Id}", new { name = "Modulkäufer Muster GmbH" });
        using var malformed = await client.PostAsJsonAsync($"{path}/geschaeftspartner", new { name = "Falsch", defaultSteuerschluessel = "20 %" });

        Assert.AreEqual(HttpStatusCode.OK, save.StatusCode);
        Assert.IsTrue((await ErrorsAsync(malformed)).ContainsKey("defaultSteuerschluessel"));
    }

    [TestMethod]
    public async Task Regelwerke_AreReadableWithASession_AndBringTheLinesAndKeysPerYear()
    {
        var (client, _, _) = await NewMandantAsync();
        using var member = client;
        using var anonymous = s_factory.CreateWebClient();

        var all = await member.GetFromJsonAsync<JsonElement[]>("/api/regelwerke");
        using var withoutSession = await anonymous.GetAsync("/api/regelwerke");

        CollectionAssert.AreEqual(HumerBuchhaltung.Domain.Regelwerk.Regelwerke.Jahre.ToArray(), all!.Select(regelwerk => regelwerk.GetProperty("jahr").GetInt32()).ToArray());
        var jahr2026 = all!.Single(regelwerk => regelwerk.GetProperty("jahr").GetInt32() == 2026);
        var jahr2027 = all!.Single(regelwerk => regelwerk.GetProperty("jahr").GetInt32() == 2027);
        var codes = jahr2026.GetProperty("steuerschluessel").EnumerateArray().Select(key => key.GetProperty("code").GetString()).ToArray();
        CollectionAssert.Contains(codes, "RC");
        CollectionAssert.DoesNotContain(codes, "USt0", "The 0 % rate ended in 2025.");
        var erloese = jahr2026.GetProperty("auswertungszeilen").EnumerateArray().First(line => line.GetProperty("code").GetString() == "Erloese");
        Assert.AreEqual(("Einnahme", "Erlöse"), (erloese.GetProperty("art").GetString(), erloese.GetProperty("label").GetString()));
        Assert.AreEqual(2, jahr2026.GetProperty("nichtAnsetzbareKostenarten").GetArrayLength());
        Assert.AreEqual(0, jahr2026.GetProperty("vorlaeufig").GetArrayLength(), "Everything of 2026 is enacted and checked.");
        var vorlaeufig = jahr2027.GetProperty("vorlaeufig").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "Uva", "Sozialversicherung", "Veranlagung" }, vorlaeufig.Select(punkt => punkt.GetProperty("bereich").GetString()).ToArray());
        Assert.Contains("U 30 für 2027", vorlaeufig[0].GetProperty("text").GetString()!);
        Assert.Contains("Geringfügigkeitsgrenze 2027", vorlaeufig[1].GetProperty("text").GetString()!);
        Assert.Contains("L 1 für 2027", vorlaeufig[2].GetProperty("text").GetString()!);
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
    }

    [TestMethod]
    public async Task ChangeLog_ShowsTheNewFieldsOfAKategorie()
    {
        var (client, path, _) = await NewMandantAsync();
        using var member = client;
        var category = await CreateAsync(member, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } } });
        using var change = await member.PutAsJsonAsync($"{path}/kategorien/{category.Id}", new { regelmaessigWiederkehrend = true });

        var log = await member.GetFromJsonAsync<AuditPageBody>($"{path}/audit");

        var created = log!.Entries.Single(entry => entry.EntityType == "Kategorie" && entry.Action == "Created");
        var changed = log.Entries.Single(entry => entry.EntityType == "Kategorie" && entry.Action == "Changed");
        CollectionAssert.Contains(created.Changes, new ChangeRow("Auswertungszeilen", null, "2026: Erloese"));
        CollectionAssert.AreEqual(new[] { new ChangeRow("RegelmaessigWiederkehrend", "false", "true") }, changed.Changes);
    }

    [TestMethod]
    public async Task Kategorie_UsualPrivateShare_IsKeptForAnAusgabe_Logged_AndRefusedInGermanOtherwise()
    {
        var (client, path, _) = await NewMandantAsync();
        using var member = client;
        var buero = await CreateAsync(member, $"{path}/kategorien", new { name = "Büromaterial", kind = "Ausgabe", isActive = true, ueblicherPrivatanteilProzent = 40m });

        using var change = await member.PutAsJsonAsync($"{path}/kategorien/{buero.Id}", new { ueblicherPrivatanteilProzent = 33.5m });
        using var einnahme = await member.PostAsJsonAsync($"{path}/kategorien", new { name = "Provision", kind = "Einnahme", isActive = true, ueblicherPrivatanteilProzent = 10m });
        using var zuViel = await member.PostAsJsonAsync($"{path}/kategorien", new { name = "Telefon", kind = "Ausgabe", isActive = true, ueblicherPrivatanteilProzent = 120m });
        using var zuGenau = await member.PostAsJsonAsync($"{path}/kategorien", new { name = "Internet", kind = "Ausgabe", isActive = true, ueblicherPrivatanteilProzent = 12.345m });
        var stored = (await member.GetFromJsonAsync<Stored[]>($"{path}/kategorien"))!.Single();
        var log = await member.GetFromJsonAsync<AuditPageBody>($"{path}/audit");

        Assert.AreEqual(40m, buero.Data.GetProperty("ueblicherPrivatanteilProzent").GetDecimal());
        Assert.AreEqual(HttpStatusCode.OK, change.StatusCode, await change.Content.ReadAsStringAsync());
        Assert.AreEqual(33.5m, stored.Data.GetProperty("ueblicherPrivatanteilProzent").GetDecimal());
        var changed = log!.Entries.Single(entry => entry.EntityType == "Kategorie" && entry.Action == "Changed");
        Assert.AreEqual("UeblicherPrivatanteilProzent", changed.Changes.Single().Field);
        CollectionAssert.AreEqual(new[] { "Das passt nicht zu den anderen Angaben." }, (await ErrorsAsync(einnahme))["ueblicherPrivatanteilProzent"]);
        CollectionAssert.AreEqual(new[] { "Der Wert liegt außerhalb des möglichen Bereichs." }, (await ErrorsAsync(zuViel))["ueblicherPrivatanteilProzent"]);
        Assert.IsTrue((await ErrorsAsync(zuGenau)).ContainsKey("ueblicherPrivatanteilProzent"));
    }
}
