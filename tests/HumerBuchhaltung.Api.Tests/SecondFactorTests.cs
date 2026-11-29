using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class SecondFactorTests
{
    /// <summary>Stands for "any data": like every endpoint without an explicit rule it needs the second factor.</summary>
    private const string ProtectedPath = "/api/auth/second-factor/recovery-codes";

    private static ApiFactory s_factory = null!;

    private sealed record SetupBody(string SharedKey, string AuthenticatorUri);

    private sealed record RecoveryCodesBody(string[] Codes);

    private sealed record CountBody(int Remaining);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task SessionWithPasswordOnly_GetsNoData()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        using var response = await client.GetAsync(ProtectedPath);

        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task SettingUpTheAuthenticatorApp_UpgradesTheSession_AndReturnsRecoveryCodes()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        var setup = await client.GetFromJsonAsync<SetupBody>("/api/auth/second-factor/setup");
        using var enable = await client.PostAsJsonAsync("/api/auth/second-factor/enable", new { code = Totp.Compute(setup!.SharedKey) });
        var codes = await enable.Content.ReadFromJsonAsync<RecoveryCodesBody>();
        var me = await client.GetFromJsonAsync<SessionBody>("/api/auth/me");
        var count = await client.GetFromJsonAsync<CountBody>(ProtectedPath);

        Assert.Contains("otpauth://totp/Humer%20Buchhaltung:", setup.AuthenticatorUri);
        Assert.AreEqual(HttpStatusCode.OK, enable.StatusCode);
        Assert.HasCount(10, codes!.Codes);
        Assert.IsTrue(me!.SecondFactorVerified);
        Assert.AreEqual(10, count?.Remaining);
    }

    [TestMethod]
    public async Task SettingUp_WithAWrongCode_IsRejected_AndChangesNothing()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var setup = await client.GetAsync("/api/auth/second-factor/setup");

        using var enable = await client.PostAsJsonAsync("/api/auth/second-factor/enable", new { code = "000000" });

        Assert.AreEqual(HttpStatusCode.BadRequest, enable.StatusCode);
        var problem = await enable.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.IsTrue(problem!.Errors.ContainsKey("code"));
        Assert.IsFalse((await s_factory.FindUserAsync(email))!.TwoFactorEnabled);
    }

    [TestMethod]
    public async Task SettingUp_IsRefused_OnceASecondFactorExists()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));

        // Otherwise someone at an unlocked computer could replace the authenticator app unnoticed.
        using var setup = await client.GetAsync("/api/auth/second-factor/setup");

        Assert.AreEqual(HttpStatusCode.Conflict, setup.StatusCode);
    }

    [TestMethod]
    public async Task SignIn_WithSecondFactor_AsksForTheCode_AndCompletesWithIt()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();

        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        var afterPassword = await login.Content.ReadFromJsonAsync<LoginBody>();
        using var meBeforeCode = await client.GetAsync("/api/auth/me");
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));
        var afterCode = await code.Content.ReadFromJsonAsync<LoginBody>();
        using var data = await client.GetAsync(ProtectedPath);

        Assert.AreEqual("Code", afterPassword?.Next);
        Assert.IsNull(afterPassword!.Session);
        Assert.AreEqual(HttpStatusCode.Unauthorized, meBeforeCode.StatusCode, "The password alone must not create a session.");
        Assert.AreEqual("Done", afterCode?.Next);
        Assert.IsTrue(afterCode!.Session!.SecondFactorVerified);
        Assert.AreEqual(HttpStatusCode.OK, data.StatusCode);
    }

    [TestMethod]
    public async Task SignIn_WithAWrongCode_IsRejected()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        using var code = await ApiFactory.SendCodeAsync(client, "000000");
        using var me = await client.GetAsync("/api/auth/me");

        Assert.AreEqual(HttpStatusCode.Unauthorized, code.StatusCode);
        var problem = await code.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual("Code stimmt nicht", problem?.Title);
        Assert.AreEqual(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [TestMethod]
    public async Task Code_WithoutThePasswordStep_IsRejected()
    {
        using var client = s_factory.CreateWebClient();

        using var code = await ApiFactory.SendCodeAsync(client, "123456");

        Assert.AreEqual(HttpStatusCode.Unauthorized, code.StatusCode);
        var problem = await code.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.AreEqual("Anmeldung abgelaufen", problem?.Title);
    }

    [TestMethod]
    public async Task TrustedDevice_SkipsTheCode_AndStillGetsAFullSession()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        using var firstLogin = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key), rememberDevice: true);
        using var logout = await client.PostAsync("/api/auth/logout", null);

        using var secondLogin = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        var body = await secondLogin.Content.ReadFromJsonAsync<LoginBody>();
        using var data = await client.GetAsync(ProtectedPath);

        Assert.AreEqual("Done", body?.Next);
        Assert.AreEqual(HttpStatusCode.OK, data.StatusCode);
    }

    [TestMethod]
    public async Task AnotherDevice_IsStillAskedForTheCode()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var trusted = s_factory.CreateWebClient();
        using var firstLogin = await ApiFactory.LoginAsync(trusted, email, ApiFactory.GoodPassword);
        using var code = await ApiFactory.SendCodeAsync(trusted, Totp.Compute(key), rememberDevice: true);
        using var other = s_factory.CreateWebClient();

        using var login = await ApiFactory.LoginAsync(other, email, ApiFactory.GoodPassword);
        var body = await login.Content.ReadFromJsonAsync<LoginBody>();

        Assert.AreEqual("Code", body?.Next);
    }

    [TestMethod]
    public async Task RecoveryCode_ReplacesTheApp_ButWorksOnlyOnce()
    {
        var email = ApiFactory.NewEmail();
        var (_, recoveryCodes) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        using var firstLogin = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);

        using var first = await ApiFactory.SendCodeAsync(client, recoveryCodes[0], useRecoveryCode: true);
        using var data = await client.GetAsync(ProtectedPath);
        var count = await data.Content.ReadFromJsonAsync<CountBody>();
        using var logout = await client.PostAsync("/api/auth/logout", null);
        using var secondLogin = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var second = await ApiFactory.SendCodeAsync(client, recoveryCodes[0], useRecoveryCode: true);

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, data.StatusCode);
        Assert.AreEqual(9, count?.Remaining);
        Assert.AreEqual(HttpStatusCode.Unauthorized, second.StatusCode);
    }

    [TestMethod]
    public async Task FullSession_SurvivesTheRegularRefreshFromTheDatabase()
    {
        // Validate the session against the database on every request instead of every 30 minutes.
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
                services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero),
        };
        await factory.InitializeAsync();
        var email = ApiFactory.NewEmail();
        var (key, _) = await factory.CreateUserWithSecondFactorAsync(email);
        using var client = factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));

        using var first = await client.GetAsync(ProtectedPath);
        using var second = await client.GetAsync(ProtectedPath);

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, second.StatusCode, "The refreshed session lost the second factor.");
    }

    [TestMethod]
    public async Task NewPassword_DoesNotRemoveTheSecondFactor()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var body = s_factory.Emails.SingleTo(email).Body;
        var link = body.Split('\n').Select(line => line.Trim()).Single(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
        const string newPassword = "ein ganz neues langes Passwort";
        using var set = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword });

        using var login = await ApiFactory.LoginAsync(client, email, newPassword);
        var next = await login.Content.ReadFromJsonAsync<LoginBody>();

        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        Assert.AreEqual("Code", next?.Next, "Without asking for it, a new password must leave the second factor alone.");
    }

    [TestMethod]
    public async Task NewPassword_WithResetOfTheSecondFactor_IsTheWayBackInAfterLosingThePhone()
    {
        var email = ApiFactory.NewEmail();
        var (oldKey, recoveryCodes) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        var token = await RequestLinkAsync(client, email);
        const string newPassword = "ein ganz neues langes Passwort";

        using var set = await client.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword, resetSecondFactor = true });
        using var login = await ApiFactory.LoginAsync(client, email, newPassword);
        var next = await login.Content.ReadFromJsonAsync<LoginBody>();
        using var beforeSetup = await client.GetAsync(ProtectedPath);
        var setup = await client.GetFromJsonAsync<SetupBody>("/api/auth/second-factor/setup");
        using var enable = await client.PostAsJsonAsync("/api/auth/second-factor/enable", new { code = Totp.Compute(setup!.SharedKey) });
        using var afterSetup = await client.GetAsync(ProtectedPath);

        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        Assert.AreEqual("Setup", next?.Next, "After the reset the person sets up a second factor anew.");
        Assert.AreEqual(HttpStatusCode.Forbidden, beforeSetup.StatusCode, "Still no data without a second factor.");
        Assert.AreNotEqual(oldKey, setup.SharedKey.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant(), "The lost phone's key must not come back.");
        Assert.AreEqual(HttpStatusCode.OK, enable.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, afterSetup.StatusCode);
        var notice = s_factory.Emails.Messages.Single(message => message.To == email && message.Subject.Contains("zurückgesetzt", StringComparison.Ordinal));
        Assert.Contains("über den Link aus der E-Mail", notice.Body);

        // The recovery codes of the lost phone are worth nothing anymore.
        using var other = s_factory.CreateWebClient();
        using var again = await ApiFactory.LoginAsync(other, email, newPassword);
        using var oldRecoveryCode = await ApiFactory.SendCodeAsync(other, recoveryCodes[0], useRecoveryCode: true);
        Assert.AreNotEqual(HttpStatusCode.OK, oldRecoveryCode.StatusCode);
    }

    [TestMethod]
    public async Task ResetOfTheSecondFactor_NeedsAValidLink()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var client = s_factory.CreateWebClient();
        var token = await RequestLinkAsync(client, email);

        using var invented = await client.PostAsJsonAsync(
            "/api/auth/password/set", new { email, token = token + "x", newPassword = "ein ganz neues langes Passwort", resetSecondFactor = true });
        using var tooShort = await client.PostAsJsonAsync(
            "/api/auth/password/set", new { email, token, newPassword = "kurz", resetSecondFactor = true });
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        var next = await login.Content.ReadFromJsonAsync<LoginBody>();
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));

        Assert.AreEqual(HttpStatusCode.BadRequest, invented.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.AreEqual("Code", next?.Next, "A request that was refused must not have reset anything.");
        Assert.AreEqual(HttpStatusCode.OK, code.StatusCode);
    }

    /// <summary>Asks for a password link like on the sign-in page and returns the token from the e-mail.</summary>
    private static async Task<string> RequestLinkAsync(HttpClient client, string email)
    {
        using var forgot = await client.PostAsJsonAsync("/api/auth/password/forgot", new { email });
        var body = s_factory.Emails.SingleTo(email).Body;
        var link = body.Split('\n').Select(line => line.Trim()).Single(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));
        return Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
    }
}
