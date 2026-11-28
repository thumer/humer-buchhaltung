using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class HealthTests
{
    private sealed record HealthBody(string Status, string Version, string Mode, string Database);

    [TestMethod]
    public async Task Health_ReportsOkAndNormalMode()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.IsNotNull(body);
        Assert.AreEqual("ok", body.Status);
        Assert.AreEqual("Normal", body.Mode);
        Assert.IsFalse(string.IsNullOrWhiteSpace(body.Version));
    }

    [TestMethod]
    public async Task Health_ReportsDemoMode_WhenConfigured()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("App:Mode", "Demo"));
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.AreEqual("Demo", body?.Mode);
    }

    [TestMethod]
    public async Task Health_ReportsDatabaseNotConfigured_WithoutConnectionString()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.AreEqual("NotConfigured", body?.Database);
    }

    [TestMethod]
    public async Task Health_ReportsDatabaseUnreachable_WhenServerDoesNotAnswer()
    {
        // Port 1 on localhost refuses connections immediately; no retry so the test stays fast.
        const string deadServer =
            "Server=tcp:127.0.0.1,1;Database=none;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0;TrustServerCertificate=true";
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Database", deadServer));
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.AreEqual("ok", body?.Status);
        Assert.AreEqual("Unreachable", body?.Database);
    }

    [TestMethod]
    public async Task UnknownApiPath_Returns404_NotTheWebApp()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/does-not-exist");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
