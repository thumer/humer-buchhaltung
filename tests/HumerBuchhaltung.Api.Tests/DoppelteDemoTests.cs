using System.Net.Http.Json;
using System.Text.Json;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>The invented duplicate pair of the demo mode (docs/DOPPELTE.md): listed for 2026, ready to be merged.</summary>
[TestClass]
public sealed class DoppelteDemoTests
{
    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = ApiFactory.Demo();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task DemoPair_TheRepairBookedFromTheBankAndFromItsInvoice_IsListedAndMergeable()
    {
        using var client = s_factory.CreateWebClient();
        var mandant = (await client.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();

        var liste = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{mandant}/buchungen/moegliche-doppelte?jahr=2026");
        var start = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{mandant}/offene-punkte?jahr=2026");

        var paar = liste.GetProperty("paare").EnumerateArray().Single(entry => entry.GetProperty("bleibt").GetProperty("belegnummer").GetString() == "0000482915");
        Assert.AreEqual("482915", paar.GetProperty("entfaellt").GetProperty("belegnummer").GetString());
        Assert.IsTrue(paar.GetProperty("bleibt").GetProperty("hatBeleg").GetBoolean());
        Assert.IsTrue(paar.GetProperty("entfaellt").GetProperty("hatBankzeile").GetBoolean());
        Assert.AreEqual("Sicher", paar.GetProperty("staerke").GetString());
        Assert.AreEqual(JsonValueKind.Null, paar.GetProperty("nichtMoeglich").ValueKind);
        Assert.AreEqual("2026-11-24", paar.GetProperty("folgen").GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(liste.GetProperty("paare").GetArrayLength(), start.GetProperty("moeglicheDoppelte").GetInt32());
    }
}
