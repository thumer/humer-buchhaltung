using System.Net;
using System.Net.Http.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class AuthTests
{
    private const string GoodPassword = ApiFactory.GoodPassword;
    private const string AdminEmail = "erste.admin@example.invalid";

    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("App:InitialAdminEmail", AdminEmail), ("App:PublicUrl", "https://buchhaltung.example.invalid/"));
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static string NewEmail() => ApiFactory.NewEmail();

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, bool rememberMe = false) =>
        ApiFactory.LoginAsync(client, email, password, rememberMe);

    [TestMethod]
    public async Task Me_WithoutSession_Returns401()
    {
        using var client = s_factory.CreateWebClient();

        using var response = await client.GetAsync("/api/auth/me");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task Login_WithCorrectPassword_StartsASession()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var client = s_factory.CreateWebClient();

        using var login = await LoginAsync(client, email, GoodPassword);
        var body = await login.Content.ReadFromJsonAsync<LoginBody>();
        var me = await client.GetFromJsonAsync<SessionBody>("/api/auth/me");

        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        Assert.AreEqual("Setup", body?.Next, "A user without a second factor must be sent to the setup.");
        Assert.AreEqual(email, me?.User.Email);
        Assert.AreEqual("Testperson", me?.User.DisplayName);
        Assert.IsFalse(me!.User.IsAdmin);
        Assert.IsFalse(me.SecondFactorVerified);
        Assert.IsNotNull((await s_factory.FindUserAsync(email))!.LastSignInAt);
    }

    /// <summary>The prototype screens run on fictitious data and must never appear in real operation.</summary>
    [TestMethod]
    public async Task Session_InNormalOperation_IsNotInDemoMode()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var setupClient = s_factory.CreateWebClient();
        var (fullClient, _) = await s_factory.SignInNewUserAsync();
        using var fullHttp = fullClient;

        using var login = await LoginAsync(setupClient, email, GoodPassword);
        var body = await login.Content.ReadFromJsonAsync<LoginBody>();
        var setupSession = await setupClient.GetFromJsonAsync<SessionBody>("/api/auth/me");
        var fullSession = await fullHttp.GetFromJsonAsync<SessionBody>("/api/auth/me");

        Assert.IsFalse(body!.Session!.DemoMode, "Answer of the sign-in step.");
        Assert.IsFalse(setupSession!.DemoMode, "Session without the second factor yet.");
        Assert.IsTrue(fullSession!.SecondFactorVerified);
        Assert.IsFalse(fullSession.DemoMode, "Complete session.");
    }

    [TestMethod]
    public async Task Login_AnswersTheSame_ForWrongPasswordAndUnknownAddress()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var client = s_factory.CreateWebClient();

        using var wrongPassword = await LoginAsync(client, email, "falsches Passwort 123");
        using var unknownUser = await LoginAsync(client, NewEmail(), GoodPassword);

        Assert.AreEqual(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        var first = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>();
        var second = await unknownUser.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual(first?.Detail, second?.Detail);
    }

    [TestMethod]
    public async Task Login_IsLocked_AfterTooManyFailedAttempts()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var client = s_factory.CreateWebClient();

        for (var attempt = 0; attempt < IdentitySetup.MaxFailedSignInAttempts; attempt++)
        {
            using var failed = await LoginAsync(client, email, "falsches Passwort 123");
        }

        using var response = await LoginAsync(client, email, GoodPassword);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual("Anmeldung gesperrt", problem?.Title);
    }

    [TestMethod]
    public async Task Login_WithoutClientHeader_IsRejected()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var client = s_factory.CreateClient();

        using var response = await LoginAsync(client, email, GoodPassword);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task Login_SetsAPersistentCookie_OnlyWithRememberMe()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var shortClient = s_factory.CreateWebClient();
        using var longClient = s_factory.CreateWebClient();

        using var shortSession = await LoginAsync(shortClient, email, GoodPassword, rememberMe: false);
        using var longSession = await LoginAsync(longClient, email, GoodPassword, rememberMe: true);

        var shortCookie = shortSession.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("hb.session=", StringComparison.Ordinal));
        var longCookie = longSession.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("hb.session=", StringComparison.Ordinal));
        Assert.DoesNotContain("expires=", shortCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", longCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", shortCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", shortCookie, StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public async Task Logout_EndsTheSession()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, GoodPassword);
        using var client = s_factory.CreateWebClient();
        using var login = await LoginAsync(client, email, GoodPassword);

        using var logout = await client.PostAsync("/api/auth/logout", null);
        using var me = await client.GetAsync("/api/auth/me");

        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [TestMethod]
    public async Task ForgotPassword_SendsALink_ThatAllowsSettingAPasswordAndSigningIn()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, password: null);
        using var client = s_factory.CreateWebClient();

        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var message = s_factory.Emails.SingleTo(email);
        var (linkEmail, token) = ReadLink(message.Body);
        using var set = await client.PostAsJsonAsync("/api/auth/password/set", new { email = linkEmail, token, newPassword = GoodPassword });
        using var login = await LoginAsync(client, email, GoodPassword);

        Assert.AreEqual(HttpStatusCode.NoContent, forgot.StatusCode);
        Assert.Contains("https://buchhaltung.example.invalid/passwort-setzen#", message.Body);
        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        Assert.IsTrue((await s_factory.FindUserAsync(email))!.EmailConfirmed);
    }

    [TestMethod]
    public async Task ForgotPassword_ForAnUnknownAddress_AnswersTheSame_AndSendsNothing()
    {
        var email = NewEmail();
        using var client = s_factory.CreateWebClient();

        using var response = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.IsFalse(s_factory.Emails.Messages.Any(message => message.To == email));
    }

    [TestMethod]
    public async Task SetPassword_LinkWorksOnlyOnce()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, password: null);
        using var client = s_factory.CreateWebClient();
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var (_, token) = ReadLink(s_factory.Emails.SingleTo(email).Body);

        using var first = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = GoodPassword });
        using var second = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = "ein anderes langes Passwort" });

        Assert.AreEqual(HttpStatusCode.NoContent, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [TestMethod]
    public async Task SetPassword_ExplainsInGerman_WhenThePasswordIsTooShort()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, password: null);
        using var client = s_factory.CreateWebClient();
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var (_, token) = ReadLink(s_factory.Emails.SingleTo(email).Body);

        using var response = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = "kurz" });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("mindestens 10 Zeichen", problem!.Errors["newPassword"][0]);
    }

    [TestMethod]
    public async Task SetPassword_AcceptsTenCharacters_AndRefusesNine()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, password: null);
        using var client = s_factory.CreateWebClient();
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var (_, token) = ReadLink(s_factory.Emails.SingleTo(email).Body);

        using var nine = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = "neun-lang" });
        using var ten = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword = "zehn-lang!" });

        Assert.AreEqual(HttpStatusCode.BadRequest, nine.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, ten.StatusCode);
    }

    [TestMethod]
    public async Task SetPassword_WithAnInventedToken_IsRejected()
    {
        var email = NewEmail();
        await s_factory.CreateUserAsync(email, password: null);
        using var client = s_factory.CreateWebClient();

        using var response = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token = "erfunden", newPassword = GoodPassword });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual("Link ungültig", problem?.Title);
    }

    [TestMethod]
    public async Task DeactivatedUser_CanNeitherSignInNorRequestALink()
    {
        var email = NewEmail();
        var user = await s_factory.CreateUserAsync(email, GoodPassword);
        await using (var scope = s_factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var stored = await users.FindByIdAsync(user.Id.ToString());
            await users.SetLockoutEndDateAsync(stored!, DateTimeOffset.MaxValue);
        }

        using var client = s_factory.CreateWebClient();

        using var login = await LoginAsync(client, email, GoodPassword);
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });

        Assert.AreEqual(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.IsFalse(s_factory.Emails.Messages.Any(message => message.To == email));
    }

    [TestMethod]
    public async Task InitialAdmin_IsCreatedAtStartup_WithoutAPassword()
    {
        var admin = await s_factory.FindUserAsync(AdminEmail);

        Assert.IsNotNull(admin);
        Assert.IsTrue(admin.IsAdmin);
        Assert.IsNull(admin.PasswordHash);
    }

    [TestMethod]
    public async Task ApplicationModel_MatchesTheMigrations_AndContainsPasskeys()
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // The web application and the migrator must build the same model.
        Assert.IsNotNull(context.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)));
        Assert.IsFalse(context.Database.HasPendingModelChanges());
    }

    [TestMethod]
    public async Task AuthEndpoints_AreRateLimited()
    {
        await using var factory = new ApiFactory(("App:AuthRequestsPerMinute", "2"));
        await factory.InitializeAsync();
        using var client = factory.CreateWebClient();

        using var first = await LoginAsync(client, NewEmail(), GoodPassword);
        using var second = await LoginAsync(client, NewEmail(), GoodPassword);
        using var third = await LoginAsync(client, NewEmail(), GoodPassword);

        Assert.AreEqual(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    /// <summary>Extracts address and token from the fragment of the link in an e-mail body.</summary>
    private static (string Email, string Token) ReadLink(string body)
    {
        var link = body.Split('\n').Select(line => line.Trim()).Single(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));
        var fragment = link[(link.IndexOf('#', StringComparison.Ordinal) + 1)..];
        var parts = fragment.Split('&').Select(part => part.Split('=', 2)).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
        return (parts["email"], parts["token"]);
    }
}
