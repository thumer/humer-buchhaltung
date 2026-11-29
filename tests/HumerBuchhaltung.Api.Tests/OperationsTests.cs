using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using HumerBuchhaltung.Application.Diagnostics;
using Microsoft.AspNetCore.Hosting;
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
        s_factory = new ApiFactory(("App:PublicUrl", "https://buchhaltung.example.invalid"))
        {
            ConfigureTestServices = services => services.AddLogging(logging => logging.AddProvider(s_logs).SetMinimumLevel(LogLevel.Trace)),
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
        await using var factory = new ApiFactory
        {
            Environment = "Production",
            ConfigureTestServices = services =>
            {
                services.RemoveAll<IDatabaseStatus>();
                services.AddScoped<IDatabaseStatus, BrokenDatabaseStatus>();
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

        Assert.AreEqual(HttpStatusCode.NoContent, set.StatusCode);
        var lines = s_logs.Lines.ToArray();
        Assert.IsNotEmpty(lines, "The test must actually see the log.");
        foreach (var secret in new[] { invited, unknown, admin.Email!, token, Uri.EscapeDataString(token), ApiFactory.GoodPassword, "falsches Passwort 123" })
        {
            var leaked = lines.FirstOrDefault(line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.IsNull(leaked, $"A log line contains something it must not: {leaked?[..Math.Min(leaked.Length, 160)]}");
        }
    }

    private sealed class BrokenDatabaseStatus : IDatabaseStatus
    {
        public const string Secret = "Server=geheim.example.invalid;Password=nicht-zeigen";

        public Task<DatabaseState> CheckAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Could not connect: {Secret}");
    }

    /// <summary>Keeps every log line the application writes, as it would appear in the log.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Lines);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }
}
