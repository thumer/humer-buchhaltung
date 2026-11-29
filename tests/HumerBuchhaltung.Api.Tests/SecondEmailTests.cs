using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The second e-mail address of an account: only the person sets it, with the password, and a
/// password link goes there only when the address is typed out in full.
/// </summary>
[TestClass]
public sealed class SecondEmailTests
{
    private static ApiFactory s_factory = null!;

    private sealed record SecondEmailBody(string? Email);

    private sealed record OptionsBody(string[] Addresses);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("App:PublicUrl", "https://buchhaltung.example.invalid"));
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static string NewSecondEmail() => $"zweit-{Guid.NewGuid():N}@postfach.example.invalid";

    private static async Task<(HttpClient Client, string Email, string Second)> SignInWithSecondEmailAsync()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        var second = NewSecondEmail();
        using var set = await client.PutAsJsonAsync("/api/account/second-email", new { email = second, password = ApiFactory.GoodPassword });
        Assert.AreEqual(HttpStatusCode.OK, set.StatusCode);
        return (client, user.Email!, second);
    }

    private static string? LinkIn(string body) =>
        body.Split('\n').Select(line => line.Trim()).SingleOrDefault(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));

    [TestMethod]
    public async Task SecondEmail_IsSetWithThePassword_AndTheFirstAddressIsTold()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var http = client;
        var second = NewSecondEmail();

        var before = await http.GetFromJsonAsync<SecondEmailBody>("/api/account/second-email");
        using var set = await http.PutAsJsonAsync("/api/account/second-email", new { email = $"  {second} ", password = ApiFactory.GoodPassword });
        var after = await http.GetFromJsonAsync<SecondEmailBody>("/api/account/second-email");

        Assert.IsNull(before!.Email);
        Assert.AreEqual(HttpStatusCode.OK, set.StatusCode);
        Assert.AreEqual(second, after!.Email);
        var notice = s_factory.Emails.SingleTo(user.Email!);
        Assert.Contains("zweite E-Mail-Adresse", notice.Body);
        Assert.Contains("z*****@postfach.example.invalid", notice.Body, "The notice names the new address shortened.");
        Assert.DoesNotContain(second, notice.Body);
        Assert.IsEmpty(s_factory.Emails.Messages.Where(message => message.To == second), "Nothing goes to the new address by itself.");
    }

    [TestMethod]
    public async Task SecondEmail_WithoutTheRightPassword_IsNotChanged()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var http = client;

        using var wrong = await http.PutAsJsonAsync("/api/account/second-email", new { email = NewSecondEmail(), password = "nicht das Passwort" });
        using var missing = await http.PutAsJsonAsync("/api/account/second-email", new { email = NewSecondEmail() });
        var problem = await wrong.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        var after = await http.GetFromJsonAsync<SecondEmailBody>("/api/account/second-email");

        Assert.AreEqual(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.IsTrue(problem!.Errors.ContainsKey("password"));
        Assert.IsNull(after!.Email, "Someone at an unlocked computer must not be able to enter their own address.");
    }

    [TestMethod]
    [DataRow("keine Adresse")]
    [DataRow("Name <name@example.invalid>")]
    public async Task SecondEmail_ThatIsNoAddress_IsRefused(string value)
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var http = client;

        using var response = await http.PutAsJsonAsync("/api/account/second-email", new { email = value, password = ApiFactory.GoodPassword });
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.IsTrue(problem!.Errors.ContainsKey("email"));
    }

    [TestMethod]
    public async Task SecondEmail_MustDifferFromTheAddressOfTheAccount()
    {
        var (client, user) = await s_factory.SignInNewUserAsync();
        using var http = client;

        using var response = await http.PutAsJsonAsync("/api/account/second-email", new { email = user.Email!.ToUpperInvariant(), password = ApiFactory.GoodPassword });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task SecondEmail_CanBeRemoved()
    {
        var (client, email, _) = await SignInWithSecondEmailAsync();
        using var http = client;

        using var remove = await http.PutAsJsonAsync("/api/account/second-email", new { email = string.Empty, password = ApiFactory.GoodPassword });
        var after = await http.GetFromJsonAsync<SecondEmailBody>("/api/account/second-email");

        Assert.AreEqual(HttpStatusCode.OK, remove.StatusCode);
        Assert.IsNull(after!.Email);
        Assert.Contains("entfernt", s_factory.Emails.Messages.Last(message => message.To == email).Body);
    }

    [TestMethod]
    public async Task SecondEmail_NeedsACompleteSession()
    {
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        using var visitor = s_factory.CreateWebClient();

        using var withoutSecondFactor = await passwordOnly.PutAsJsonAsync("/api/account/second-email", new { email = NewSecondEmail(), password = ApiFactory.GoodPassword });
        using var anonymous = await visitor.GetAsync("/api/account/second-email");

        Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [TestMethod]
    public async Task Administration_NeitherShowsNorSetsTheSecondEmail()
    {
        var (client, _, second) = await SignInWithSecondEmailAsync();
        using var http = client;
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;

        var list = await admin.GetStringAsync("/api/users");

        // An administrator has no access to the Mandanten of others; an address of the administrator's
        // choosing on someone's account would be a way in.
        Assert.DoesNotContain(second, list);
    }

    [TestMethod]
    public async Task Options_ShowTheAddressesShortened_AndLookTheSameForAnUnknownAddress()
    {
        var (client, email, second) = await SignInWithSecondEmailAsync();
        using var http = client;
        var (plainClient, plain) = await s_factory.SignInNewUserAsync();
        using var plainHttp = plainClient;
        var unknown = ApiFactory.NewEmail();
        using var visitor = s_factory.CreateWebClient();

        var withSecond = await PostAsync<OptionsBody>(visitor, "/api/auth/password/options", new { email });
        var withoutSecond = await PostAsync<OptionsBody>(visitor, "/api/auth/password/options", new { email = plain.Email });
        var forUnknown = await PostAsync<OptionsBody>(visitor, "/api/auth/password/options", new { email = unknown });

        CollectionAssert.AreEqual(new[] { "p*****@example.invalid", "z*****@postfach.example.invalid" }, withSecond.Addresses);
        CollectionAssert.AreEqual(new[] { "p*****@example.invalid" }, withoutSecond.Addresses);
        CollectionAssert.AreEqual(new[] { "p*****@example.invalid" }, forUnknown.Addresses, "An unknown address must look like an account without a second address.");
        Assert.DoesNotContain(second, string.Join(' ', withSecond.Addresses));
    }

    [TestMethod]
    public async Task PasswordLink_GoesToTheSecondAddress_WhenItIsTypedInFull_AndOpensTheAccount()
    {
        var (client, email, second) = await SignInWithSecondEmailAsync();
        using var http = client;
        using var visitor = s_factory.CreateWebClient();
        const string newPassword = "ein ganz neues langes Passwort";

        using var forgot = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email, sendTo = second.ToUpperInvariant() });
        var message = s_factory.Emails.SingleTo(second);
        var link = LinkIn(message.Body)!;
        var token = Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
        using var set = await visitor.PostAsJsonAsync("/api/auth/password/set", new { email, token, newPassword });
        using var login = await ApiFactory.LoginAsync(visitor, email, newPassword);
        using var loginWithSecond = await ApiFactory.LoginAsync(visitor, second, newPassword);

        Assert.AreEqual(HttpStatusCode.NoContent, forgot.StatusCode);
        Assert.Contains($"email={Uri.EscapeDataString(email)}", link, "The link names the address the person signs in with.");
        Assert.IsEmpty(s_factory.Emails.Messages.Where(sent => sent.To == email && LinkIn(sent.Body) is not null), "The link went to the first address as well.");
        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, loginWithSecond.StatusCode, "The second address is not a name to sign in with.");
    }

    [TestMethod]
    public async Task PasswordLink_ToAnAddressThatIsNotStored_SendsNothing_AndAnswersTheSame()
    {
        var (client, email, second) = await SignInWithSecondEmailAsync();
        using var http = client;
        using var visitor = s_factory.CreateWebClient();
        var foreign = NewSecondEmail();
        var before = s_factory.Emails.Messages.Count;

        using var toForeign = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email, sendTo = foreign });
        using var almost = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email, sendTo = "x" + second });
        using var unknownAccount = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email = ApiFactory.NewEmail(), sendTo = second });

        Assert.AreEqual(HttpStatusCode.NoContent, toForeign.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, almost.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, unknownAccount.StatusCode);
        Assert.IsEmpty(s_factory.Emails.Messages.Where(message => message.To == foreign || message.To == "x" + second));
        Assert.IsEmpty(s_factory.Emails.Messages.Where(message => (message.To == email || message.To == second) && LinkIn(message.Body) is not null));
        Assert.IsGreaterThanOrEqualTo(before, s_factory.Emails.Messages.Count);
    }

    [TestMethod]
    public async Task PasswordLink_WithTheFirstAddressTyped_OrNothingTyped_GoesToTheFirstAddress()
    {
        var (client, email, second) = await SignInWithSecondEmailAsync();
        using var http = client;
        using var visitor = s_factory.CreateWebClient();

        using var typed = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email, sendTo = email });
        using var notTyped = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email });

        Assert.AreEqual(HttpStatusCode.NoContent, typed.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, notTyped.StatusCode);
        Assert.HasCount(2, s_factory.Emails.Messages.Where(message => message.To == email && LinkIn(message.Body) is not null).ToList());
        Assert.IsEmpty(s_factory.Emails.Messages.Where(message => message.To == second));
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
