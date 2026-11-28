using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class PasskeyTests
{
    /// <summary>Stands for "any data": needs a complete session.</summary>
    private const string ProtectedPath = "/api/auth/second-factor/recovery-codes";

    private static ApiFactory s_factory = null!;

    private sealed record PasskeyRow(string Id, string Name, DateTimeOffset CreatedAt);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>Goes through adding a passkey like the web app does.</summary>
    private static async Task<HttpResponseMessage> AddPasskeyAsync(HttpClient client, SoftwarePasskey passkey, string name = "Handy")
    {
        using var options = await client.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        Assert.AreEqual(HttpStatusCode.OK, options.StatusCode);
        var credential = passkey.Create(await options.Content.ReadAsStringAsync());
        return await client.PostAsJsonAsync("/api/account/passkeys", new { credential, name });
    }

    /// <summary>Goes through signing in with a passkey like the web app does.</summary>
    private static async Task<HttpResponseMessage> PasskeyLoginAsync(HttpClient client, SoftwarePasskey passkey, bool rememberMe = false)
    {
        using var options = await client.PostAsync("/api/auth/passkey/options", null);
        Assert.AreEqual(HttpStatusCode.OK, options.StatusCode);
        var credential = passkey.Get(await options.Content.ReadAsStringAsync());
        return await client.PostAsJsonAsync("/api/auth/passkey/login", new { credential, rememberMe });
    }

    [TestMethod]
    public async Task Passkey_CanBeAdded_AndThenSignsInWithoutPasswordAndCode()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();

        using var add = await AddPasskeyAsync(signedIn, passkey, "  Handy von Anna ");
        var added = await add.Content.ReadFromJsonAsync<PasskeyRow>();
        var list = await signedIn.GetFromJsonAsync<PasskeyRow[]>("/api/account/passkeys");
        using var fresh = s_factory.CreateWebClient();
        using var login = await PasskeyLoginAsync(fresh, passkey);
        var body = await login.Content.ReadFromJsonAsync<LoginBody>();
        using var data = await fresh.GetAsync(ProtectedPath);

        Assert.AreEqual(HttpStatusCode.OK, add.StatusCode);
        Assert.AreEqual("Handy von Anna", added?.Name);
        Assert.AreEqual(passkey.Id, list!.Single().Id);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        Assert.AreEqual("Done", body?.Next);
        Assert.AreEqual(user.Email, body!.Session!.User.Email);
        Assert.IsTrue(body.Session.SecondFactorVerified, "A passkey with user verification is a complete sign-in.");
        Assert.AreEqual(HttpStatusCode.OK, data.StatusCode);
        Assert.Contains("Handy von Anna", s_factory.Emails.SingleTo(user.Email!).Body);
    }

    [TestMethod]
    public async Task AddingAPasskey_NeedsThePassword()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;

        using var options = await signedIn.PostAsJsonAsync("/api/account/passkeys/options", new { password = "falsches Passwort 123" });
        var list = await signedIn.GetFromJsonAsync<PasskeyRow[]>("/api/account/passkeys");

        Assert.AreEqual(HttpStatusCode.BadRequest, options.StatusCode);
        Assert.IsTrue((await options.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("password"));
        Assert.IsEmpty(list!);
    }

    [TestMethod]
    public async Task AddingAPasskey_WithoutTheOptionsStep_IsRefused()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();
        using var options = await signedIn.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        var credential = passkey.Create(await options.Content.ReadAsStringAsync());
        using var first = await signedIn.PostAsJsonAsync("/api/account/passkeys", new { credential, name = "Erster" });

        // The challenge is used up: sending the same answer again must not add anything.
        using var replay = await signedIn.PostAsJsonAsync("/api/account/passkeys", new { credential, name = "Zweiter" });

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [TestMethod]
    public async Task PasskeyEndpoints_NeedACompleteSession()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var anonymous = s_factory.CreateWebClient();
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        using var anonymousList = await anonymous.GetAsync("/api/account/passkeys");
        using var anonymousOptions = await anonymous.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        using var list = await passwordOnly.GetAsync("/api/account/passkeys");
        using var options = await passwordOnly.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        using var remove = await passwordOnly.DeleteAsync("/api/account/passkeys/AAAA");

        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymousList.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymousOptions.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, list.StatusCode, "Without the second factor nobody manages passkeys.");
        Assert.AreEqual(HttpStatusCode.Forbidden, options.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [TestMethod]
    public async Task Passkey_OfAnotherUser_CanNeitherBeSeenNorRemoved()
    {
        var (ownerClient, _) = await s_factory.SignInNewUserAsync();
        using var owner = ownerClient;
        using var passkey = new SoftwarePasskey();
        using var add = await AddPasskeyAsync(owner, passkey);
        var (otherClient, _) = await s_factory.SignInNewUserAsync();
        using var other = otherClient;

        var foreignList = await other.GetFromJsonAsync<PasskeyRow[]>("/api/account/passkeys");
        using var remove = await other.DeleteAsync($"/api/account/passkeys/{passkey.Id}");
        var ownList = await owner.GetFromJsonAsync<PasskeyRow[]>("/api/account/passkeys");

        Assert.IsEmpty(foreignList!);
        Assert.AreEqual(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.HasCount(1, ownList!);
    }

    [TestMethod]
    public async Task RemovedPasskey_NoLongerSignsIn()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();
        using var add = await AddPasskeyAsync(signedIn, passkey);

        using var remove = await signedIn.DeleteAsync($"/api/account/passkeys/{passkey.Id}");
        using var fresh = s_factory.CreateWebClient();
        using var login = await PasskeyLoginAsync(fresh, passkey);
        using var me = await fresh.GetAsync("/api/auth/me");

        Assert.AreEqual(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [TestMethod]
    public async Task UnknownPasskey_DoesNotSignIn()
    {
        using var client = s_factory.CreateWebClient();
        using var stranger = new SoftwarePasskey();
        using var options = await client.PostAsync("/api/auth/passkey/options", null);
        var credential = stranger.Get(await options.Content.ReadAsStringAsync());

        using var login = await client.PostAsJsonAsync("/api/auth/passkey/login", new { credential, rememberMe = false });

        Assert.AreEqual(HttpStatusCode.Unauthorized, login.StatusCode);
        var problem = await login.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual("Anmeldung fehlgeschlagen", problem?.Title);
    }

    [TestMethod]
    public async Task PasskeyLogin_WithoutTheOptionsStep_OrWithAReplayedAnswer_IsRefused()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();
        using var add = await AddPasskeyAsync(signedIn, passkey);
        using var first = s_factory.CreateWebClient();
        using var options = await first.PostAsync("/api/auth/passkey/options", null);
        var credential = passkey.Get(await options.Content.ReadAsStringAsync());
        using var accepted = await first.PostAsJsonAsync("/api/auth/passkey/login", new { credential, rememberMe = false });

        using var attacker = s_factory.CreateWebClient();
        using var replay = await attacker.PostAsJsonAsync("/api/auth/passkey/login", new { credential, rememberMe = false });
        using var secondOptions = await attacker.PostAsync("/api/auth/passkey/options", null);
        using var staleAnswer = await attacker.PostAsJsonAsync("/api/auth/passkey/login", new { credential, rememberMe = false });

        Assert.AreEqual(HttpStatusCode.OK, accepted.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, replay.StatusCode, "No challenge was requested by this client.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, staleAnswer.StatusCode, "The answer belongs to another challenge.");
    }

    [TestMethod]
    public async Task Passkey_FromAnotherWebsite_IsRefused()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var phishing = new SoftwarePasskey("https://buchhaltung.example.invalid");
        using var options = await signedIn.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        var credential = phishing.Create(await options.Content.ReadAsStringAsync());

        using var add = await signedIn.PostAsJsonAsync("/api/account/passkeys", new { credential, name = "Fremd" });

        Assert.AreEqual(HttpStatusCode.BadRequest, add.StatusCode);
    }

    [TestMethod]
    public async Task Passkey_WithoutUserVerification_IsRefused()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var unverified = new SoftwarePasskey { VerifiesUser = false };
        using var options = await signedIn.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        var credential = unverified.Create(await options.Content.ReadAsStringAsync());

        using var add = await signedIn.PostAsJsonAsync("/api/account/passkeys", new { credential, name = "Ohne Entsperren" });

        Assert.AreEqual(HttpStatusCode.BadRequest, add.StatusCode, "Only a passkey that verifies the person may replace two factors.");
    }

    [TestMethod]
    public async Task DeactivatedUser_CannotSignInWithAPasskey()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();
        using var add = await AddPasskeyAsync(signedIn, passkey);
        using var deactivate = await admin.PostAsync($"/api/users/{user.Id}/deactivate", null);

        using var fresh = s_factory.CreateWebClient();
        using var login = await PasskeyLoginAsync(fresh, passkey);

        Assert.AreEqual(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [TestMethod]
    public async Task ResetOfTheSecondFactor_AlsoRemovesThePasskeys()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;
        using var passkey = new SoftwarePasskey();
        using var add = await AddPasskeyAsync(signedIn, passkey);

        using var reset = await admin.PostAsync($"/api/users/{user.Id}/second-factor/reset", null);
        using var fresh = s_factory.CreateWebClient();
        using var login = await PasskeyLoginAsync(fresh, passkey);

        Assert.AreEqual(HttpStatusCode.OK, reset.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, login.StatusCode, "A lost phone must not keep a working passkey.");
    }

    [TestMethod]
    public async Task DemoMode_ShowsFictitiousPasskeys_AndChangesNothing()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("App:Mode", "Demo"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "web");

        var list = await client.GetFromJsonAsync<PasskeyRow[]>("/api/account/passkeys");
        using var options = await client.PostAsJsonAsync("/api/account/passkeys/options", new { password = "x" });
        using var login = await client.PostAsync("/api/auth/passkey/options", null);

        Assert.IsNotEmpty(list!);
        Assert.AreEqual(HttpStatusCode.Conflict, options.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, login.StatusCode);
    }

    [TestMethod]
    public async Task CreationOptions_AskForUserVerification_AndNameTheApplication()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;

        using var response = await signedIn.PostAsJsonAsync("/api/account/passkeys/options", new { password = ApiFactory.GoodPassword });
        using var options = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var root = options.RootElement;
        Assert.AreEqual("localhost", root.GetProperty("rp").GetProperty("id").GetString());
        Assert.AreEqual(user.Email, root.GetProperty("user").GetProperty("name").GetString());
        Assert.AreEqual("required", root.GetProperty("authenticatorSelection").GetProperty("userVerification").GetString());
    }
}
