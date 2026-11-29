using System.Net;
using System.Net.Http.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class HealthTests
{
    private sealed record HealthBody(string Status, string Version);

    private static ApiFactory s_demo = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_demo = ApiFactory.Demo();
        await s_demo.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_demo.DisposeAsync();

    [TestMethod]
    public async Task Health_IsPublic_AndReportsOk()
    {
        using var client = s_demo.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.IsNotNull(body);
        Assert.AreEqual("ok", body.Status);
        Assert.IsFalse(string.IsNullOrWhiteSpace(body.Version));
    }

    [TestMethod]
    public async Task Health_ReportsDegraded_WhenTheDatabaseDoesNotAnswer()
    {
        // Port 1 on localhost refuses connections immediately; no retry so the test stays fast.
        const string deadServer =
            "Server=tcp:127.0.0.1,1;Database=none;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0;TrustServerCertificate=true";
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Database", deadServer));
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.AreEqual("degraded", body?.Status);
    }

    [TestMethod]
    [DataRow("Normal")]
    [DataRow("Demo")]
    public void Startup_Fails_WithoutDatabase(string mode)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("App:Mode", mode));

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        StringAssert.Contains(exception.Message, "No database is configured");
    }

    [TestMethod]
    public async Task DemoMode_RefusesToStart_WhenItsDatabaseWasNotMigrated()
    {
        // Not initialized: the database of this factory does not exist yet.
        await using var factory = ApiFactory.Demo();

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        StringAssert.Contains(exception.Message, "DbMigrator", "The schema is never created at application start.");
    }

    [TestMethod]
    public async Task DemoMode_SignsEveryoneInAsTheDemoUser()
    {
        using var client = s_demo.CreateClient();

        var session = await client.GetFromJsonAsync<SessionBody>("/api/auth/me");

        Assert.AreEqual("demo@example.invalid", session?.User.Email);
        Assert.IsTrue(session!.SecondFactorVerified);
    }

    /// <summary>The web app shows the prototype screens only when the session says so.</summary>
    [TestMethod]
    public async Task DemoMode_IsReportedInTheSession()
    {
        using var client = s_demo.CreateClient();

        var session = await client.GetFromJsonAsync<SessionBody>("/api/auth/me");

        Assert.IsTrue(session!.DemoMode);
    }

    /// <summary>Every step of signing in is absent in demo mode and answers like any unknown path under /api.</summary>
    [TestMethod]
    [DataRow("POST", "/api/auth/login")]
    [DataRow("POST", "/api/auth/login/code")]
    [DataRow("POST", "/api/auth/password/options")]
    [DataRow("POST", "/api/auth/password/forgot")]
    [DataRow("POST", "/api/auth/password/set")]
    [DataRow("GET", "/api/auth/second-factor/setup")]
    [DataRow("POST", "/api/auth/second-factor/enable")]
    [DataRow("GET", "/api/auth/second-factor/recovery-codes")]
    [DataRow("POST", "/api/auth/passkey/options")]
    [DataRow("POST", "/api/auth/passkey/login")]
    public async Task DemoMode_OffersNoWayToSignIn(string method, string path)
    {
        using var client = s_demo.CreateWebClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "GET" ? null : JsonContent.Create(new { email = "a@example.invalid", password = "x" }),
        };

        using var response = await client.SendAsync(request);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual("Nicht gefunden", problem?.Title);
    }

    [TestMethod]
    public async Task DemoMode_UsesTheRealServices_OnFictitiousData()
    {
        using var client = s_demo.CreateWebClient();

        using var users = await client.GetAsync("/api/users");
        var text = await users.Content.ReadAsStringAsync();
        using var passkeys = await client.GetAsync("/api/account/passkeys");

        Assert.AreEqual(HttpStatusCode.OK, users.StatusCode);
        Assert.Contains("anna.muster@example.invalid", text);
        Assert.Contains("\"Invited\"", text);
        Assert.Contains("\"Deactivated\"", text);
        Assert.AreEqual(HttpStatusCode.OK, passkeys.StatusCode);
    }

    [TestMethod]
    public async Task DemoMode_SeedsOnlyOnce()
    {
        await using var scope = s_demo.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var before = await users.Users.CountAsync();

        // A restart runs the same start-up work again.
        foreach (var service in s_demo.Services.GetServices<IHostedService>())
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.AreEqual(5, before);
        Assert.AreEqual(before, await users.Users.CountAsync());
    }

    [TestMethod]
    public async Task UnknownApiPath_Returns404_NotTheWebApp()
    {
        using var client = s_demo.CreateClient();

        using var response = await client.GetAsync("/api/does-not-exist");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
