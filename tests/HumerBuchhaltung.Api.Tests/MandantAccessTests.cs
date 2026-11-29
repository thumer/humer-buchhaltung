using System.Net;
using System.Net.Http.Json;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Mandantentrennung and the change log through the API. Covers acceptance example T8:
/// a user without access sees nothing of a Mandant, and neither does an administrator alone.
/// </summary>
[TestClass]
public sealed class MandantAccessTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name, string Type);

    private sealed record MandantAdminRow(Guid Id, string Name, string Type, Guid[] UserIds);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(long Id, DateTimeOffset OccurredAt, string ActorKind, string ActorName, string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries, long? Next);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<MandantAdminRow> CreateMandantAsync(HttpClient admin, string name, params AppUser[] users)
    {
        using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
        Assert.AreEqual(HttpStatusCode.OK, create.StatusCode);
        var mandant = (await create.Content.ReadFromJsonAsync<MandantAdminRow>())!;
        if (users.Length == 0)
        {
            return mandant;
        }

        using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = users.Select(user => user.Id) });
        Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        return (await assign.Content.ReadFromJsonAsync<MandantAdminRow>())!;
    }

    /// <summary>Stands for data recorded inside a Mandant (a Buchung, a Beleg): not administrative.</summary>
    private static async Task AddDataOfMandantAsync(Guid mandantId, string label)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        context.Add(AuditEntry.Record(
            DateTimeOffset.UtcNow, mandantId, isAdministrative: false, AuditActorKind.User, null, "Testperson", "Probe", Guid.NewGuid().ToString(), label, AuditAction.Created, []));
        await context.SaveChangesAsync();
    }

    private static async Task<string[]> LabelsAsync(HttpClient client, string path)
    {
        var page = await client.GetFromJsonAsync<AuditPageBody>(path);
        return [.. page!.Entries.Select(entry => entry.EntityLabel)];
    }

    [TestMethod]
    public async Task T8_UserWithoutAccess_SeesNothingOfTheMandant()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var (strangerClient, stranger) = await s_factory.SignInNewUserAsync();
        using var strangerHttp = strangerClient;
        var mandant = await CreateMandantAsync(admin, "Sonnenstrom Muster", member);
        var other = await CreateMandantAsync(admin, "Ganz anderer Mandant", stranger);
        await AddDataOfMandantAsync(mandant.Id, "vertraulicher Vorgang");

        using var details = await strangerHttp.GetAsync($"/api/mandanten/{mandant.Id}");
        using var log = await strangerHttp.GetAsync($"/api/mandanten/{mandant.Id}/audit");
        var own = await strangerHttp.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var ownLog = await LabelsAsync(strangerHttp, $"/api/mandanten/{other.Id}/audit");

        Assert.AreEqual(HttpStatusCode.NotFound, details.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, log.StatusCode);
        CollectionAssert.AreEqual(new[] { other.Id }, own!.Select(row => row.Id).ToArray());
        CollectionAssert.DoesNotContain(ownLog, "vertraulicher Vorgang", "Data of another Mandant leaked into this one.");
    }

    [TestMethod]
    public async Task T8_AdministratorAlone_SeesNoDataOfTheMandant()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var mandant = await CreateMandantAsync(admin, "Mandant ohne Admin", member);
        await AddDataOfMandantAsync(mandant.Id, "nur für Zugeordnete");

        using var details = await admin.GetAsync($"/api/mandanten/{mandant.Id}");
        using var log = await admin.GetAsync($"/api/mandanten/{mandant.Id}/audit");
        var own = await admin.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var administrative = await LabelsAsync(admin, "/api/admin/audit?take=200");
        var memberLog = await LabelsAsync(memberHttp, $"/api/mandanten/{mandant.Id}/audit");

        Assert.AreEqual(HttpStatusCode.NotFound, details.StatusCode, "Being an administrator grants no access to a Mandant.");
        Assert.AreEqual(HttpStatusCode.NotFound, log.StatusCode);
        Assert.IsFalse(own!.Any(row => row.Id == mandant.Id));
        CollectionAssert.DoesNotContain(administrative, "nur für Zugeordnete", "The administrative log must not show what is recorded inside a Mandant.");
        CollectionAssert.Contains(administrative, "Mandant ohne Admin", "Creating the Mandant is an administrative change.");
        CollectionAssert.Contains(memberLog, "nur für Zugeordnete");
    }

    [TestMethod]
    public async Task AssignedUser_SeesTheMandant_AndLosesItAtOnceWhenAccessIsWithdrawn()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var mandant = await CreateMandantAsync(admin, "Mandant auf Zeit", member);

        var details = await memberHttp.GetFromJsonAsync<MandantRow>($"/api/mandanten/{mandant.Id}");
        using var withdraw = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = Array.Empty<Guid>() });
        using var after = await memberHttp.GetAsync($"/api/mandanten/{mandant.Id}");

        Assert.AreEqual("Mandant auf Zeit", details?.Name);
        Assert.AreEqual("Personengemeinschaft", details!.Type);
        Assert.AreEqual(HttpStatusCode.OK, withdraw.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, after.StatusCode, "Withdrawn access must end with the next request.");
    }

    [TestMethod]
    public async Task WithoutCompleteSession_NothingIsServed()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        var passwordOnlyUser = await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        var mandant = await CreateMandantAsync(admin, "Mandant für halbe Anmeldung", passwordOnlyUser);
        using var anonymous = s_factory.CreateWebClient();
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        foreach (var path in new[] { "/api/mandanten", $"/api/mandanten/{mandant.Id}", $"/api/mandanten/{mandant.Id}/audit", "/api/admin/mandanten", "/api/admin/audit" })
        {
            using var withoutSession = await anonymous.GetAsync(path);
            using var withoutSecondFactor = await passwordOnly.GetAsync(path);

            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode, path);
            Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode, path);
        }
    }

    [TestMethod]
    public async Task UserWithoutAdminRight_CannotManageMandanten()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var mandant = await CreateMandantAsync(admin, "Eigener Mandant", member);

        // Even in a Mandant of their own a user cannot rename it or decide who else gets in.
        using var list = await memberHttp.GetAsync("/api/admin/mandanten");
        using var create = await memberHttp.PostAsJsonAsync("/api/admin/mandanten", new { name = "Heimlich", type = "Privatperson" });
        using var rename = await memberHttp.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}", new { name = "Umbenannt", type = "Privatperson" });
        using var assign = await memberHttp.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { member.Id } });
        using var log = await memberHttp.GetAsync("/api/admin/audit");

        foreach (var response in new[] { list, create, rename, assign, log })
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode, response.RequestMessage!.RequestUri!.AbsolutePath);
        }

        var unchanged = await memberHttp.GetFromJsonAsync<MandantRow>($"/api/mandanten/{mandant.Id}");
        Assert.AreEqual("Eigener Mandant", unchanged?.Name);
    }

    [TestMethod]
    public async Task Administration_ValidatesItsInput()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var mandant = await CreateMandantAsync(admin, "Zum Prüfen");

        using var noName = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "  ", type = "Privatperson" });
        using var noType = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Ohne Art" });
        using var unknownUser = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { Guid.NewGuid() } });
        using var unknownMandant = await admin.PutAsJsonAsync($"/api/admin/mandanten/{Guid.NewGuid()}", new { name = "Gibt es nicht", type = "Privatperson" });

        Assert.IsTrue((await noName.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("name"));
        Assert.IsTrue((await noType.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("type"));
        Assert.IsTrue((await unknownUser.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("userIds"));
        Assert.AreEqual(HttpStatusCode.NotFound, unknownMandant.StatusCode);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsWhoChangedWhat_WithBeforeAndAfter()
    {
        var (adminClient, adminUser) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var mandant = await CreateMandantAsync(admin, "Alter Name", member);
        using var rename = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}", new { name = "Neuer Name", type = "Einzelunternehmen" });

        var page = await memberHttp.GetFromJsonAsync<AuditPageBody>($"/api/mandanten/{mandant.Id}/audit");

        // Newest first: renamed, access granted, created.
        var entries = page!.Entries;
        Assert.HasCount(3, entries);
        Assert.IsTrue(entries.All(entry => entry.ActorKind == "User" && entry.ActorName == adminUser.DisplayName));
        Assert.AreEqual("Changed", entries[0].Action);
        CollectionAssert.Contains(entries[0].Changes, new ChangeRow("Name", "Alter Name", "Neuer Name"));
        CollectionAssert.Contains(entries[0].Changes, new ChangeRow("Type", "Personengemeinschaft", "Einzelunternehmen"));
        Assert.AreEqual("MandantAccess", entries[1].EntityType);
        Assert.AreEqual("Created", entries[1].Action);
        CollectionAssert.Contains(entries[1].Changes, new ChangeRow("User", null, member.DisplayName));
        Assert.AreEqual("Mandant", entries[2].EntityType);
        Assert.AreEqual("Created", entries[2].Action);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsUserAccounts_ButNeverSecrets()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        using var invite = await admin.PostAsJsonAsync("/api/users", new { email, displayName = "Clara Probe", isAdmin = false });
        var invited = (await s_factory.FindUserAsync(email))!;
        using var deactivate = await admin.PostAsync($"/api/users/{invited.Id}/deactivate", null);

        using var response = await admin.GetAsync("/api/admin/audit?take=200");
        var raw = await response.Content.ReadAsStringAsync();
        var page = await response.Content.ReadFromJsonAsync<AuditPageBody>();

        var aboutClara = page!.Entries.Where(entry => entry.EntityType == "User" && entry.EntityLabel == "Clara Probe").ToList();
        Assert.IsTrue(aboutClara.Any(entry => entry.Action == "Created" && entry.Changes.Contains(new ChangeRow("Email", null, email))));
        Assert.IsTrue(aboutClara.Any(entry => entry.Changes.Any(change => change.Field == "LockoutEnd" && change.After is not null)), "Deactivating must be recorded.");
        var passwordChanges = page.Entries.SelectMany(entry => entry.Changes).Where(change => change.Field == "Password").ToList();
        Assert.IsNotEmpty(passwordChanges, "Setting a password is recorded as a fact.");
        Assert.IsTrue(passwordChanges.All(change => change.Before is null && change.After is null), "The value of a password hash must never be recorded.");
        Assert.DoesNotContain("PasswordHash", raw);
        Assert.DoesNotContain("SecurityStamp", raw);
        Assert.DoesNotContain("AQAAAA", raw, "A password hash leaked into the change log.");
    }

    [TestMethod]
    public async Task ChangeLog_IsReadInPages()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        var mandant = await CreateMandantAsync(admin, "Mit drei Einträgen", member);
        using var rename = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}", new { name = "Mit drei Einträgen!", type = "Personengemeinschaft" });

        var first = await memberHttp.GetFromJsonAsync<AuditPageBody>($"/api/mandanten/{mandant.Id}/audit?take=2");
        var second = await memberHttp.GetFromJsonAsync<AuditPageBody>($"/api/mandanten/{mandant.Id}/audit?take=2&before={first!.Next}");

        Assert.HasCount(2, first.Entries);
        Assert.IsNotNull(first.Next);
        Assert.HasCount(1, second!.Entries);
        Assert.IsNull(second.Next);
        Assert.IsTrue(second.Entries[0].Id < first.Entries[^1].Id);
    }
}
