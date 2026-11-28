using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HumerBuchhaltung.Api.Tests;

[TestClass]
public sealed class ZustandTests
{
    private sealed record ZustandAntwort(string Status, string Version, string Modus);

    [TestMethod]
    public async Task Zustand_MeldetOkUndNormalbetrieb()
    {
        await using var fabrik = new WebApplicationFactory<Program>();
        using var client = fabrik.CreateClient();

        var antwort = await client.GetFromJsonAsync<ZustandAntwort>("/api/zustand");

        Assert.IsNotNull(antwort);
        Assert.AreEqual("ok", antwort.Status);
        Assert.AreEqual("Normal", antwort.Modus);
        Assert.IsFalse(string.IsNullOrWhiteSpace(antwort.Version));
    }

    [TestMethod]
    public async Task Zustand_MeldetDemoModus_WennKonfiguriert()
    {
        await using var fabrik = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("Anwendung:Modus", "Demo"));
        using var client = fabrik.CreateClient();

        var antwort = await client.GetFromJsonAsync<ZustandAntwort>("/api/zustand");

        Assert.AreEqual("Demo", antwort?.Modus);
    }

    [TestMethod]
    public async Task UnbekannterApiPfad_Liefert404_UndNichtDieOberflaeche()
    {
        await using var fabrik = new WebApplicationFactory<Program>();
        using var client = fabrik.CreateClient();

        using var antwort = await client.GetAsync("/api/gibt-es-nicht");

        Assert.AreEqual(HttpStatusCode.NotFound, antwort.StatusCode);
        Assert.AreEqual("application/problem+json", antwort.Content.Headers.ContentType?.MediaType);
    }
}
