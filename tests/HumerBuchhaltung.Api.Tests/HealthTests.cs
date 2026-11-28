using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class HealthTests
{
    private sealed record HealthBody(string Status, string Version);

    private sealed record UserBody(Guid Id, string Email, string DisplayName, bool IsAdmin);

    private static WebApplicationFactory<Program> DemoWithoutDatabase() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("App:Mode", "Demo"));

    [TestMethod]
    public async Task Health_IsPublic_AndReportsOkInDemoModeWithoutDatabase()
    {
        await using var factory = DemoWithoutDatabase();
        using var client = factory.CreateClient();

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
    public void Startup_Fails_InNormalModeWithoutDatabase()
    {
        using var factory = new WebApplicationFactory<Program>();

        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        StringAssert.Contains(exception.Message, "No database is configured");
    }

    [TestMethod]
    public async Task DemoMode_SignsEveryoneInAsTheDemoUser()
    {
        await using var factory = DemoWithoutDatabase();
        using var client = factory.CreateClient();

        var user = await client.GetFromJsonAsync<UserBody>("/api/auth/me");

        Assert.AreEqual("demo@example.invalid", user?.Email);
    }

    [TestMethod]
    public async Task DemoMode_HasNoPasswordEndpoints()
    {
        await using var factory = DemoWithoutDatabase();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "web");

        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "a@example.invalid", password = "x" });

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task UnknownApiPath_Returns404_NotTheWebApp()
    {
        await using var factory = DemoWithoutDatabase();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/does-not-exist");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
