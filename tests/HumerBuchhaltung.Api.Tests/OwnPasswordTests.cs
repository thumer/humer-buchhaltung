using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Changing the own password while signed in.</summary>
[TestClass]
public sealed class OwnPasswordTests
{
    private const string ProtectedPath = "/api/auth/second-factor/recovery-codes";
    private const string NewPassword = "ein ganz neues langes Passwort";

    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        // Sessions are checked against the database on every request, so that what a new
        // password does to them shows immediately instead of after a few minutes.
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
                services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero),
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task ChangePassword_KeepsThisSession_EndsTheOthers_AndOnlyTheNewPasswordSignsIn()
    {
        var email = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(email);
        using var here = s_factory.CreateWebClient();
        using var elsewhere = s_factory.CreateWebClient();
        foreach (var client in new[] { here, elsewhere })
        {
            using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
            using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));
            Assert.AreEqual(HttpStatusCode.OK, code.StatusCode);
        }

        using var change = await here.PutAsJsonAsync("/api/account/password", new { currentPassword = ApiFactory.GoodPassword, newPassword = NewPassword });
        using var hereAfter = await here.GetAsync(ProtectedPath);
        using var elsewhereAfter = await elsewhere.GetAsync(ProtectedPath);
        using var visitor = s_factory.CreateWebClient();
        using var oldPassword = await ApiFactory.LoginAsync(visitor, email, ApiFactory.GoodPassword);
        using var newPassword = await ApiFactory.LoginAsync(visitor, email, NewPassword);
        var next = await newPassword.Content.ReadFromJsonAsync<LoginBody>();

        Assert.AreEqual(HttpStatusCode.NoContent, change.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, hereAfter.StatusCode, "The session the password was changed in goes on, second factor included.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, elsewhereAfter.StatusCode, "Every other session of this user must end.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, newPassword.StatusCode);
        Assert.AreEqual("Code", next?.Next, "A new password leaves the second factor as it is.");
        Assert.Contains("Passwort", s_factory.Emails.SingleTo(email).Subject);
        Assert.DoesNotContain(NewPassword, s_factory.Emails.SingleTo(email).Body);
    }

    [TestMethod]
    public async Task ChangePassword_WithAWrongCurrentPassword_ChangesNothing()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var http = client;

        using var change = await http.PutAsJsonAsync("/api/account/password", new { currentPassword = "nicht das Passwort", newPassword = NewPassword });
        var problem = await change.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        using var visitor = s_factory.CreateWebClient();
        using var oldPassword = await ApiFactory.LoginAsync(visitor, user.Email!, ApiFactory.GoodPassword);

        Assert.AreEqual(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.IsTrue(problem!.Errors.ContainsKey("currentPassword"));
        Assert.AreEqual(HttpStatusCode.OK, oldPassword.StatusCode);
    }

    [TestMethod]
    [DataRow("neun-lang", "mindestens 10 Zeichen")]
    [DataRow("aaaaaaaaaaaa", "vier verschiedene Zeichen")]
    [DataRow(ApiFactory.GoodPassword, "dasselbe")]
    public async Task ChangePassword_ToOneThatIsNotAllowed_SaysWhy(string newPassword, string expected)
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var http = client;

        using var change = await http.PutAsJsonAsync("/api/account/password", new { currentPassword = ApiFactory.GoodPassword, newPassword });
        var problem = await change.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.AreEqual(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Contains(expected, problem!.Errors["newPassword"][0]);
    }

    [TestMethod]
    public async Task ChangePassword_NeedsACompleteSession()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        using var visitor = s_factory.CreateWebClient();
        var body = new { currentPassword = ApiFactory.GoodPassword, newPassword = NewPassword };

        using var withoutSecondFactor = await passwordOnly.PutAsJsonAsync("/api/account/password", body);
        using var anonymous = await visitor.PutAsJsonAsync("/api/account/password", body);

        Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [TestMethod]
    public async Task ChangePassword_InDemoMode_IsRefused()
    {
        await using var demo = ApiFactory.Demo();
        await demo.InitializeAsync();
        using var client = demo.CreateWebClient();

        using var change = await client.PutAsJsonAsync(
            "/api/account/password", new { currentPassword = HumerBuchhaltung.Application.Identity.DemoUser.Password, newPassword = NewPassword });

        Assert.AreEqual(HttpStatusCode.Conflict, change.StatusCode, "Everyone in the demo shares this one account.");
    }
}
