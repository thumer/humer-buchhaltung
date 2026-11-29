using System.Net;
using System.Net.Http.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class UserAdministrationTests
{
    private const string PublicUrl = "https://buchhaltung.example.invalid";

    private static ApiFactory s_factory = null!;

    private sealed record UserRow(
        Guid Id,
        string Email,
        string DisplayName,
        bool IsAdmin,
        string Status,
        bool SecondFactorEnabled,
        DateTimeOffset? LockedUntil,
        DateTimeOffset CreatedAt,
        DateTimeOffset? LastSignInAt,
        bool NeverUsed);

    private sealed record ActionBody(UserRow User, bool EmailSent);

    private sealed record MandantBody(Guid Id, string Name, string Type, Guid[] UserIds);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        // Sessions are checked against the database on every request, so that the effect of
        // deactivating or resetting shows immediately instead of after a few minutes.
        s_factory = new ApiFactory(("App:PublicUrl", PublicUrl))
        {
            ConfigureTestServices = services =>
                services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero),
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>Every request the administration offers, built for one target user.</summary>
    private static IEnumerable<(string Name, Func<HttpClient, Task<HttpResponseMessage>> Send)> AllRequests(Guid target)
    {
        yield return ("list", client => client.GetAsync("/api/users"));
        yield return ("invite", client => client.PostAsJsonAsync(
            "/api/users", new { email = ApiFactory.NewEmail(), displayName = "Neu", isAdmin = true }));
        yield return ("update", client => client.PutAsJsonAsync($"/api/users/{target}", new { displayName = "Anders", isAdmin = true }));
        yield return ("deactivate", client => client.PostAsync($"/api/users/{target}/deactivate", null));
        yield return ("activate", client => client.PostAsync($"/api/users/{target}/activate", null));
        yield return ("password-link", client => client.PostAsync($"/api/users/{target}/password-link", null));
        yield return ("second-factor reset", client => client.PostAsync($"/api/users/{target}/second-factor/reset", null));
    }

    private static async Task AssertAllRefusedAsync(HttpClient client, Guid target, HttpStatusCode expected)
    {
        foreach (var (name, send) in AllRequests(target))
        {
            using var response = await send(client);
            Assert.AreEqual(expected, response.StatusCode, $"Request '{name}' was not refused.");
        }
    }

    [TestMethod]
    public async Task WithoutSession_EveryRequestIsRefused()
    {
        var target = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        using var client = s_factory.CreateWebClient();

        await AssertAllRefusedAsync(client, target.Id, HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task UserWithoutAdminRight_IsRefusedEverywhere_AndChangesNothing()
    {
        var target = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var (client, _) = await s_factory.SignInNewUserAsync();
        using (client)
        {
            await AssertAllRefusedAsync(client, target.Id, HttpStatusCode.Forbidden);
        }

        var unchanged = await s_factory.FindUserAsync(target.Email!);
        Assert.AreEqual("Testperson", unchanged!.DisplayName);
        Assert.IsFalse(unchanged.IsAdmin);
        Assert.IsNull(unchanged.LockoutEnd);
    }

    [TestMethod]
    public async Task AdminWithoutSecondFactor_IsRefusedEverywhere()
    {
        var target = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword, isAdmin: true);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        await AssertAllRefusedAsync(client, target.Id, HttpStatusCode.Forbidden);
    }

    [TestMethod]
    public async Task AdminWhoseRightWasWithdrawn_IsRefusedAtOnce_EvenWithAnOlderSession()
    {
        // The regular session check is switched off here: only the check in the endpoint is left.
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
                services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromHours(1)),
        };
        await factory.InitializeAsync();
        var (client, admin) = await factory.SignInNewUserAsync(isAdmin: true);
        using var _ = client;
        using var before = await client.GetAsync("/api/users");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var stored = (await users.FindByIdAsync(admin.Id.ToString()))!;
            stored.IsAdmin = false;
            await users.UpdateAsync(stored);
        }

        using var after = await client.GetAsync("/api/users");

        Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, after.StatusCode);
    }

    [TestMethod]
    public async Task List_ShowsUsersWithTheirStatus()
    {
        var invited = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), password: null);
        var (client, admin) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var _ = client;

        var rows = await client.GetFromJsonAsync<UserRow[]>("/api/users");

        var own = rows!.Single(row => row.Id == admin.Id);
        Assert.AreEqual("Active", own.Status);
        Assert.IsTrue(own.IsAdmin);
        Assert.IsTrue(own.SecondFactorEnabled);
        Assert.IsNotNull(own.LastSignInAt);
        Assert.AreEqual("Invited", rows!.Single(row => row.Id == invited.Id).Status);
    }

    [TestMethod]
    public async Task Invite_CreatesAnAccountWithoutPassword_AndTheLinkLeadsToTheFirstSignIn()
    {
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;
        var email = ApiFactory.NewEmail();

        using var invite = await admin.PostAsJsonAsync("/api/users", new { email = $"  {email} ", displayName = " Anna Muster ", isAdmin = false });
        var body = await invite.Content.ReadFromJsonAsync<ActionBody>();
        var message = s_factory.Emails.SingleTo(email);
        var token = ReadToken(message.Body);
        using var newUser = s_factory.CreateWebClient();
        using var set = await newUser.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = ApiFactory.GoodPassword });
        using var login = await ApiFactory.LoginAsync(newUser, email, ApiFactory.GoodPassword);
        var next = await login.Content.ReadFromJsonAsync<LoginBody>();

        Assert.AreEqual(HttpStatusCode.OK, invite.StatusCode);
        Assert.AreEqual("Anna Muster", body!.User.DisplayName);
        Assert.AreEqual(email, body.User.Email);
        Assert.AreEqual("Invited", body.User.Status);
        Assert.IsTrue(body.EmailSent);
        Assert.Contains("Guten Tag Anna Muster", message.Body);
        Assert.Contains($"{PublicUrl}/passwort-setzen#", message.Body);
        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        Assert.AreEqual("Setup", next?.Next, "A new user must set up the second factor before seeing any data.");
    }

    [TestMethod]
    public async Task Invite_RejectsAnAddressThatIsAlreadyUsed_OrNotAnAddress()
    {
        var existing = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;

        using var duplicate = await admin.PostAsJsonAsync("/api/users", new { email = existing.Email!.ToUpperInvariant(), displayName = "Doppelt", isAdmin = false });
        using var noAddress = await admin.PostAsJsonAsync("/api/users", new { email = "keine adresse", displayName = "Falsch", isAdmin = false });
        using var noName = await admin.PostAsJsonAsync("/api/users", new { email = ApiFactory.NewEmail(), displayName = "  ", isAdmin = false });

        Assert.AreEqual(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.IsTrue((await duplicate.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("email"));
        Assert.AreEqual(HttpStatusCode.BadRequest, noAddress.StatusCode);
        Assert.IsTrue((await noAddress.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("email"));
        Assert.AreEqual(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.IsTrue((await noName.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("displayName"));
    }

    [TestMethod]
    public async Task Invite_StillCreatesTheAccount_WhenTheEmailServiceFails()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var (client, _) = await factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;
        factory.Emails.FailNext = true;
        var email = ApiFactory.NewEmail();

        using var invite = await admin.PostAsJsonAsync("/api/users", new { email, displayName = "Ohne Post", isAdmin = false });
        var body = await invite.Content.ReadFromJsonAsync<ActionBody>();
        using var again = await admin.PostAsync($"/api/users/{body!.User.Id}/password-link", null);
        var repeated = await again.Content.ReadFromJsonAsync<ActionBody>();

        Assert.AreEqual(HttpStatusCode.OK, invite.StatusCode);
        Assert.IsFalse(body.EmailSent, "The administrator must learn that the invitation did not go out.");
        Assert.IsNotNull(await factory.FindUserAsync(email));
        Assert.IsTrue(repeated!.EmailSent);
        Assert.Contains("/passwort-setzen#", factory.Emails.SingleTo(email).Body);
    }

    [TestMethod]
    public async Task Update_ChangesNameAndAdminRight()
    {
        var target = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;

        using var update = await admin.PutAsJsonAsync($"/api/users/{target.Id}", new { displayName = "Bernd Beispiel", isAdmin = true });

        var stored = await s_factory.FindUserAsync(target.Email!);
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode);
        Assert.AreEqual("Bernd Beispiel", stored!.DisplayName);
        Assert.IsTrue(stored.IsAdmin);
    }

    [TestMethod]
    public async Task OwnAccount_CanBeRenamed_ButNotDemotedDeactivatedOrReset()
    {
        var (client, self) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;

        using var rename = await admin.PutAsJsonAsync($"/api/users/{self.Id}", new { displayName = "Neuer Name", isAdmin = true });
        using var demote = await admin.PutAsJsonAsync($"/api/users/{self.Id}", new { displayName = "Neuer Name", isAdmin = false });
        using var deactivate = await admin.PostAsync($"/api/users/{self.Id}/deactivate", null);
        using var reset = await admin.PostAsync($"/api/users/{self.Id}/second-factor/reset", null);

        var stored = await s_factory.FindUserAsync(self.Email!);
        Assert.AreEqual(HttpStatusCode.OK, rename.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, deactivate.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, reset.StatusCode);
        Assert.IsTrue(stored!.IsAdmin);
        Assert.IsTrue(stored.TwoFactorEnabled);
        Assert.IsNull(stored.LockoutEnd);
    }

    [TestMethod]
    public async Task Deactivate_EndsTheSession_AndBlocksSignIn_UntilActivatedAgain()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (userClient, user) = await s_factory.SignInNewUserAsync();
        using var signedIn = userClient;
        using var before = await signedIn.GetAsync("/api/auth/me");

        using var deactivate = await admin.PostAsync($"/api/users/{user.Id}/deactivate", null);
        var deactivated = await deactivate.Content.ReadFromJsonAsync<ActionBody>();
        using var after = await signedIn.GetAsync("/api/auth/me");
        using var fresh = s_factory.CreateWebClient();
        using var blocked = await ApiFactory.LoginAsync(fresh, user.Email!, ApiFactory.GoodPassword);
        using var link = await admin.PostAsync($"/api/users/{user.Id}/password-link", null);
        using var activate = await admin.PostAsync($"/api/users/{user.Id}/activate", null);
        var activated = await activate.Content.ReadFromJsonAsync<ActionBody>();
        using var allowed = await ApiFactory.LoginAsync(fresh, user.Email!, ApiFactory.GoodPassword);

        Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);
        Assert.AreEqual("Deactivated", deactivated?.User.Status);
        Assert.AreEqual(HttpStatusCode.Unauthorized, after.StatusCode, "The running session must end.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, blocked.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, link.StatusCode, "A deactivated user gets no password link.");
        Assert.AreEqual("Active", activated?.User.Status);
        Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode);
    }

    [TestMethod]
    public async Task Activate_LiftsALockAfterFailedSignIns()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        var user = await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var client = s_factory.CreateWebClient();
        for (var attempt = 0; attempt < IdentitySetup.MaxFailedSignInAttempts; attempt++)
        {
            using var failed = await ApiFactory.LoginAsync(client, email, "falsches Passwort 123");
        }

        var rows = await admin.GetFromJsonAsync<UserRow[]>("/api/users");
        using var activate = await admin.PostAsync($"/api/users/{user.Id}/activate", null);
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        var locked = rows!.Single(row => row.Id == user.Id);
        Assert.AreEqual("Active", locked.Status);
        Assert.IsNotNull(locked.LockedUntil);
        Assert.AreEqual(HttpStatusCode.OK, activate.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
    }

    [TestMethod]
    public async Task ResetSecondFactor_EndsTheSession_RemovesTheRecoveryCodes_AndLeadsToANewSetup()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        var (key, recoveryCodes) = await s_factory.CreateUserWithSecondFactorAsync(email);
        var user = (await s_factory.FindUserAsync(email))!;
        using var signedIn = s_factory.CreateWebClient();
        using var firstLogin = await ApiFactory.LoginAsync(signedIn, email, ApiFactory.GoodPassword);
        using var firstCode = await ApiFactory.SendCodeAsync(signedIn, Totp.Compute(key), rememberDevice: true);

        using var reset = await admin.PostAsync($"/api/users/{user.Id}/second-factor/reset", null);
        var body = await reset.Content.ReadFromJsonAsync<ActionBody>();
        using var after = await signedIn.GetAsync("/api/auth/me");
        using var login = await ApiFactory.LoginAsync(signedIn, email, ApiFactory.GoodPassword);
        var next = await login.Content.ReadFromJsonAsync<LoginBody>();
        using var data = await signedIn.GetAsync("/api/auth/second-factor/recovery-codes");
        using var oldCode = await ApiFactory.SendCodeAsync(signedIn, recoveryCodes[0], useRecoveryCode: true);

        Assert.AreEqual(HttpStatusCode.OK, reset.StatusCode);
        Assert.IsFalse(body!.User.SecondFactorEnabled);
        Assert.AreEqual(HttpStatusCode.Unauthorized, after.StatusCode, "The running session must end.");
        Assert.AreEqual("Setup", next?.Next, "The trusted device must not skip the new setup.");
        Assert.AreEqual(HttpStatusCode.Forbidden, data.StatusCode, "Until the new setup there is no data.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, oldCode.StatusCode, "Old recovery codes must be worthless.");
        Assert.Contains("zurückgesetzt", s_factory.Emails.SingleTo(email).Body);
    }

    [TestMethod]
    public async Task WithdrawInvitation_RemovesAnAccountNobodyUsed_TogetherWithItsAssignments()
    {
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;
        var email = ApiFactory.NewEmail();
        using var invite = await admin.PostAsJsonAsync("/api/users", new { email, displayName = "Versehentlich Eingeladen", isAdmin = true });
        var invited = (await invite.Content.ReadFromJsonAsync<ActionBody>())!.User;
        using var mandant = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = $"Probe {Guid.NewGuid():N}", type = "Privatperson" });
        var mandantId = (await mandant.Content.ReadFromJsonAsync<MandantBody>())!.Id;
        using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { invited.Id } });
        using var deactivate = await admin.PostAsync($"/api/users/{invited.Id}/deactivate", null);

        using var withdraw = await admin.DeleteAsync($"/api/users/{invited.Id}");
        var rows = await admin.GetFromJsonAsync<UserRow[]>("/api/users");
        var mandanten = await admin.GetFromJsonAsync<MandantBody[]>("/api/admin/mandanten");
        var audit = await admin.GetStringAsync("/api/admin/audit?take=50");
        using var again = await admin.PostAsJsonAsync("/api/users", new { email, displayName = "Richtig Eingeladen", isAdmin = false });

        Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, deactivate.StatusCode, "Also an invitation that was already switched off can be withdrawn.");
        Assert.AreEqual(HttpStatusCode.OK, withdraw.StatusCode);
        Assert.IsFalse(rows!.Any(row => row.Id == invited.Id));
        Assert.IsEmpty(mandanten!.Single(row => row.Id == mandantId).UserIds);
        Assert.Contains("Versehentlich Eingeladen", audit, "That the account existed and was removed stays in the log.");
        Assert.Contains("Deleted", audit);
        Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, "The address is free again.");
    }

    [TestMethod]
    public async Task WithdrawInvitation_IsRefused_OnceTheAccountWasUsed_AndForTheOwnAccount()
    {
        var (client, self) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;
        var used = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var (otherClient, _) = await s_factory.SignInNewUserAsync();
        using var notAdmin = otherClient;
        using var invite = await admin.PostAsJsonAsync("/api/users", new { email = ApiFactory.NewEmail(), displayName = "Clara Probe", isAdmin = false });
        var invited = (await invite.Content.ReadFromJsonAsync<ActionBody>())!.User;

        using var usedAccount = await admin.DeleteAsync($"/api/users/{used.Id}");
        using var ownAccount = await admin.DeleteAsync($"/api/users/{self.Id}");
        using var unknown = await admin.DeleteAsync($"/api/users/{Guid.NewGuid()}");
        using var byNonAdmin = await notAdmin.DeleteAsync($"/api/users/{invited.Id}");
        var rows = await admin.GetFromJsonAsync<UserRow[]>("/api/users");

        Assert.AreEqual(HttpStatusCode.Conflict, usedAccount.StatusCode, "An account someone has a password for is deactivated, never deleted.");
        Assert.AreEqual(HttpStatusCode.Conflict, ownAccount.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, byNonAdmin.StatusCode);
        Assert.IsNotNull(rows);
        Assert.IsTrue(rows.Any(row => row.Id == used.Id));
        Assert.IsTrue(rows.Any(row => row.Id == invited.Id));
        Assert.IsTrue(rows.Single(row => row.Id == invited.Id).NeverUsed);
        Assert.IsFalse(rows.Single(row => row.Id == used.Id).NeverUsed);
    }

    [TestMethod]
    public async Task UnknownUser_Returns404()
    {
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = client;

        using var response = await admin.PostAsync($"/api/users/{Guid.NewGuid()}/deactivate", null);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task DemoMode_ShowsFictitiousUsers_AndProtectsTheDemoAccount()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var client = factory.CreateWebClient();

        var rows = await client.GetFromJsonAsync<UserRow[]>("/api/users");
        var demo = rows!.Single(row => row.Email == "demo@example.invalid");
        using var deactivate = await client.PostAsync($"/api/users/{demo.Id}/deactivate", null);

        Assert.IsGreaterThan(1, rows!.Length);
        Assert.IsTrue(rows.All(row => row.Email.EndsWith("@example.invalid", StringComparison.Ordinal)));
        Assert.AreEqual(HttpStatusCode.Conflict, deactivate.StatusCode);
    }

    private static string ReadToken(string body)
    {
        var link = body.Split('\n').Select(line => line.Trim()).Single(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));
        return Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
    }
}
