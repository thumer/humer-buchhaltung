using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>What keeps the running application safe and quiet: headers, error answers, logs.</summary>
[TestClass]
public sealed class OperationsTests
{
    private static ApiFactory s_factory = null!;
    private static readonly CapturingLoggerProvider s_logs = new();

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        // The framework at its most talkative, in every way a configuration can ask for it: in
        // general, for one provider, and for one provider and exactly the category that writes the
        // arguments of controller actions. Whatever it may write, it must not write personal data.
        s_factory = new ApiFactory(("App:PublicUrl", "https://buchhaltung.example.invalid"), ("Logging:LogLevel:Microsoft.AspNetCore", "Trace"))
        {
            ConfigureTestServices = services => services.AddLogging(logging => logging
                .AddProvider(s_logs)
                .SetMinimumLevel(LogLevel.Trace)
                .AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace)
                .AddFilter<CapturingLoggerProvider>("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker", LogLevel.Trace)),
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    [DataRow("/api/health")]
    [DataRow("/api/auth/me")]
    [DataRow("/irgendeine/seite")]
    public async Task EveryAnswer_CarriesTheSecurityHeaders(string path)
    {
        using var client = s_factory.CreateWebClient();

        using var response = await client.GetAsync(path);

        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", policy);
        Assert.Contains("script-src 'self'", policy, "Scripts from anywhere else, and inline scripts, stay forbidden.");
        Assert.DoesNotContain("script-src 'self' 'unsafe", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.AreEqual("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.AreEqual("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.AreEqual("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.IsTrue(response.Headers.Contains("Permissions-Policy"));
    }

    [TestMethod]
    public async Task ApiAnswers_AreNeverCached()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var signedIn = client;

        using var response = await signedIn.GetAsync("/api/mandanten");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsTrue(response.Headers.CacheControl!.NoStore, "Personal and tax data must not stay in any cache.");
    }

    [TestMethod]
    public async Task RequestTheApiDoesNotKnow_GetsAUniformAnswer()
    {
        using var client = s_factory.CreateWebClient();

        // A known path with a method it does not offer counts as unknown, like any other.
        using var response = await client.DeleteAsync("/api/health");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("Nicht gefunden", problem?.Title);
        Assert.IsTrue(problem!.Extensions.ContainsKey("traceId"));
    }

    [TestMethod]
    public async Task UnexpectedError_AnswersNeutrally_AndRevealsNothingTechnical()
    {
        // As in real operation: outside "Development" the error page of the framework is off.
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory
        {
            Environment = "Production",
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IDatabaseStatus>();
                services.AddScoped<IDatabaseStatus, BrokenDatabaseStatus>();
                services.AddLogging(logging => logging.AddProvider(logs));
            },
        };
        await factory.InitializeAsync();
        using var client = factory.CreateWebClient();

        using var response = await client.GetAsync("/api/health");
        var text = await response.Content.ReadAsStringAsync();
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.AreEqual("Unerwarteter Fehler", problem?.Title);
        Assert.IsTrue(problem!.Extensions.ContainsKey("traceId"), "The number links the report of a user to the log.");
        Assert.DoesNotContain(BrokenDatabaseStatus.Secret, text);
        Assert.DoesNotContain("Exception", text);
        Assert.DoesNotContain("   at ", text, "No stack trace may leave the server.");
        Assert.IsTrue(response.Headers.Contains("Strict-Transport-Security") || response.RequestMessage!.RequestUri!.Scheme == "http");
        Assert.IsTrue(logs.Lines.Any(line => line.Contains("Could not connect", StringComparison.Ordinal)), "The details belong in the log.");
    }

    /// <summary>
    /// A body above the limit is the caller's fault: 413, and no error in the log or the telemetry,
    /// for a device with a token as for a person signing in. Needs Kestrel; the in-memory server does
    /// not enforce the limit.
    /// </summary>
    [TestMethod]
    [DataRow("/api/backup/completed")]
    [DataRow("/api/auth/login")]
    public async Task OversizedBody_Is413_AndNoErrorInTheLog(string path)
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory
        {
            Environment = "Production",
            ConfigureTestServices = services => services.AddLogging(logging => logging.AddProvider(logs)),
        };
        await factory.InitializeOnKestrelAsync();
        using var client = factory.CreateWebClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await CreateBackupTokenAsync(factory));

        // Without "Expect: 100-continue" the server answers and closes before the client has sent everything.
        client.DefaultRequestHeaders.ExpectContinue = true;
        using var body = new StringContent($"{{\"setName\":\"{new string('x', 2 * 1024 * 1024)}\"}}", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(path, body);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.AreEqual("Zu groß", problem?.Title);
        var error = logs.Lines.FirstOrDefault(line =>
            line.Contains("unhandled exception", StringComparison.OrdinalIgnoreCase) || line.Contains(nameof(BadHttpRequestException), StringComparison.Ordinal));
        Assert.IsNull(error, $"Logged as an error: {error?[..Math.Min(error.Length, 160)]}");
    }

    /// <summary>
    /// The category that writes the arguments of controller actions at Trace stays below Trace
    /// although this test's configuration asks for Trace in every way; Debug and other categories pass.
    /// </summary>
    [TestMethod]
    public void LoggerOfActionArguments_NeverWritesTrace_WhateverTheConfiguration()
    {
        var loggers = s_factory.Services.GetRequiredService<ILoggerFactory>();

        var actions = loggers.CreateLogger("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker");
        var routing = loggers.CreateLogger("Microsoft.AspNetCore.Routing.EndpointMiddleware");

        Assert.IsFalse(actions.IsEnabled(LogLevel.Trace));
        Assert.IsTrue(actions.IsEnabled(LogLevel.Debug));
        Assert.IsTrue(routing.IsEnabled(LogLevel.Trace), "The configuration of this test asks for Trace everywhere.");
    }

    [TestMethod]
    public async Task Logs_ContainNeitherAddressesNorTokens()
    {
        var (adminClient, admin) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var adminHttp = adminClient;
        var invited = ApiFactory.NewEmail();
        var unknown = ApiFactory.NewEmail();
        using var visitor = s_factory.CreateWebClient();

        // Everything around accounts in which an address or a token passes through the server.
        using var invite = await adminHttp.PostAsJsonAsync("/api/users", new { email = invited, displayName = "Clara Probe", isAdmin = false });
        using var forgot = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email = invited });
        using var forgotUnknown = await visitor.PostAsJsonAsync("/api/auth/password/forgot", new { email = unknown });
        using var wrongPassword = await ApiFactory.LoginAsync(visitor, admin.Email!, "falsches Passwort 123");
        using var unknownLogin = await ApiFactory.LoginAsync(visitor, unknown, "falsches Passwort 123");
        var link = s_factory.Emails.Messages.Last(message => message.To == invited).Body
            .Split('\n').Select(line => line.Trim()).Single(line => line.Contains("/passwort-setzen#", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..]);
        using var set = await visitor.PostAsJsonAsync("/api/auth/password/set", new { email = invited, token, newPassword = ApiFactory.GoodPassword });
        using var badToken = await visitor.PostAsJsonAsync("/api/auth/password/set", new { email = invited, token = token + "x", newPassword = ApiFactory.GoodPassword });
        using var options = await visitor.PostAsJsonAsync("/api/auth/password/options", new { email = invited });

        // A complete sign-in with password and code, then what a signed-in person sends with a password.
        var person = ApiFactory.NewEmail();
        var (key, _) = await s_factory.CreateUserWithSecondFactorAsync(person);
        using var own = s_factory.CreateWebClient();
        var code = Totp.Compute(key);
        using var login = await ApiFactory.LoginAsync(own, person, ApiFactory.GoodPassword);
        using var codeStep = await ApiFactory.SendCodeAsync(own, code);
        const string NewPassword = "ein ganz anderes neues Passwort";
        using var change = await own.PutAsJsonAsync("/api/account/password", new { currentPassword = ApiFactory.GoodPassword, newPassword = NewPassword });
        using var passkey = await own.PostAsJsonAsync("/api/account/passkeys/options", new { password = NewPassword });
        using var secondEmail = await own.PutAsJsonAsync("/api/account/second-email", new { email = unknown, password = NewPassword });

        Assert.AreEqual(HttpStatusCode.OK, codeStep.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, change.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        var lines = s_logs.Lines.ToArray();
        Assert.IsNotEmpty(lines, "The test must actually see the log.");
        string[] secrets = [invited, "Clara Probe", unknown, admin.Email!, person, token, Uri.EscapeDataString(token), ApiFactory.GoodPassword, NewPassword, "falsches Passwort 123"];
        foreach (var secret in secrets)
        {
            var leaked = lines.FirstOrDefault(line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.IsNull(leaked, $"A log line contains something it must not: {leaked?[..Math.Min(leaked.Length, 160)]}");
        }

        // Six digits occur by chance inside longer numbers (durations, timestamps); only a separate run counts.
        var withCode = lines.FirstOrDefault(line => Regex.IsMatch(line, $@"(?<!\d){code}(?!\d)"));
        Assert.IsNull(withCode, $"A log line contains the code: {withCode?[..Math.Min(withCode.Length, 160)]}");
    }

    /// <summary>
    /// Uploading, the same file again, a refused file, showing and saving it, the hints about
    /// Buchungen entered twice: names and contents of Belege pass through the server, but the log
    /// carries identifiers only.
    /// </summary>
    [TestMethod]
    public async Task Logs_ContainNeitherNamesNorContentsOfBelege()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (memberClient, member) = await s_factory.SignInNewUserAsync();
        using var memberHttp = memberClient;
        using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Mandant für das Protokoll", type = "Personengemeinschaft" });
        var mandantId = (await create.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { member.Id } });
        var path = $"/api/mandanten/{mandantId}";
        const string FileName = "Rechnung Klarissa Beispielfrau.pdf";
        const string Content = "Inhalt-nur-in-der-Datei";
        const string Belegnummer = "RE-Klarissa-Nummer";

        using var upload = await BelegeTests.UploadAsync(memberHttp, path, TestFiles.Pdf(Content), FileName);
        var beleg = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg;
        using var again = await BelegeTests.UploadAsync(memberHttp, path, TestFiles.Pdf(Content), "Kopie von Klarissa.pdf");
        using var refused = await BelegeTests.UploadAsync(memberHttp, path, TestFiles.Program(), "Programm von Klarissa.pdf");
        using var file = await memberHttp.GetAsync($"{path}/belege/{beleg.Id}/file");
        using var download = await memberHttp.GetAsync($"{path}/belege/{beleg.Id}/file?download=true");
        using var hints = await memberHttp.PostAsJsonAsync($"{path}/belege/duplicate-hints", new { geschaeftspartnerId = Guid.NewGuid(), belegnummer = Belegnummer });
        using var discard = await memberHttp.PostAsync($"{path}/belege/{beleg.Id}/discard", null);

        Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, again.StatusCode);
        Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, refused.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, file.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, hints.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, discard.StatusCode);
        var lines = s_logs.Lines.ToArray();
        Assert.IsTrue(lines.Any(line => line.Contains(beleg.Id.ToString(), StringComparison.Ordinal)), "The log names the Beleg by its identifier.");
        foreach (var secret in new[] { FileName, "Klarissa", "Beispielfrau", Content, Belegnummer })
        {
            var leaked = lines.FirstOrDefault(line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.IsNull(leaked, $"A log line contains something it must not: {leaked?[..Math.Min(leaked.Length, 160)]}");
        }
    }

    /// <summary>
    /// A file far above the limit of the upload is stopped by the server itself while it arrives:
    /// 413, and no error in the log. Needs Kestrel; signs in by hand, because the session cookie of
    /// real operation is sent over HTTPS only and this test server speaks HTTP.
    /// </summary>
    [TestMethod]
    public async Task OversizedUpload_Is413_AndNoErrorInTheLog()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory
        {
            Environment = "Production",
            ConfigureTestServices = services => services.AddLogging(logging => logging.AddProvider(logs)),
        };
        await factory.InitializeOnKestrelAsync();
        var email = ApiFactory.NewEmail();
        var (key, _) = await factory.CreateUserWithSecondFactorAsync(email);
        var user = (await factory.FindUserAsync(email))!;
        Guid mandantId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var administration = scope.ServiceProvider.GetRequiredService<HumerBuchhaltung.Application.Mandanten.IMandantAdministrationService>();
            mandantId = (await administration.CreateAsync(new("Mandant mit großer Datei", HumerBuchhaltung.Domain.Mandanten.MandantType.Personengemeinschaft), CancellationToken.None)).Mandant!.Id;
            await administration.SetUsersAsync(mandantId, [user.Id], CancellationToken.None);
        }

        using var probe = factory.CreateClient();
        using var client = new HttpClient(new SocketsHttpHandler { UseCookies = false }) { BaseAddress = probe.BaseAddress };
        client.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "web");
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var codeRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login/code")
        {
            Content = JsonContent.Create(new { code = Totp.Compute(key), useRecoveryCode = false, rememberMe = false, rememberDevice = false }),
        };
        codeRequest.Headers.Add("Cookie", Cookies(login));
        using var code = await client.SendAsync(codeRequest);
        Assert.AreEqual(HttpStatusCode.OK, code.StatusCode, "The test user could not sign in.");

        // The file itself is stopped by the service at 25 MB; a field in front of it reaches the limit of the server.
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(new byte[27 * 1024 * 1024]), "padding" },
            { new ByteArrayContent(TestFiles.Pdf("hinter dem Riesenfeld")), "file", "Riesenscan.pdf" },
        };
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/mandanten/{mandantId}/belege") { Content = form };
        upload.Headers.Add("Cookie", Cookies(code));
        upload.Headers.ExpectContinue = true;
        using var response = await client.SendAsync(upload);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.AreEqual("Zu groß", problem?.Title);
        var error = logs.Lines.FirstOrDefault(line =>
            line.Contains("unhandled exception", StringComparison.OrdinalIgnoreCase) || line.Contains(nameof(BadHttpRequestException), StringComparison.Ordinal));
        Assert.IsNull(error, $"Logged as an error: {error?[..Math.Min(error.Length, 160)]}");

        static string Cookies(HttpResponseMessage response) =>
            string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]));
    }

    private static async Task<string> CreateBackupTokenAsync(ApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IBackupAdministrationService>().CreateTokenAsync("Probe", CancellationToken.None);
        return created!.Value.Token;
    }

    private sealed class BrokenDatabaseStatus : IDatabaseStatus
    {
        public const string Secret = "Server=geheim.example.invalid;Password=nicht-zeigen";

        public Task<DatabaseState> CheckAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Could not connect: {Secret}");
    }
}
