using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The demo statement of „Sonnenstrom Muster GesbR“ against the demo Buchungen: what the page shows when it is opened, and
/// that an invoice is paid through the invoices when a line is assigned to it. Everything invented.
/// </summary>
[TestClass]
public sealed class BankDemoTests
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

    private static async Task<(HttpClient Client, string Path, Guid Konto)> OeffnenAsync()
    {
        var client = s_factory.CreateWebClient();
        var mandant = (await client.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
        var path = $"/api/mandanten/{mandant}";
        var konto = (await client.GetFromJsonAsync<JsonElement>($"{path}/bank")).GetProperty("konten")[0].GetProperty("id").GetGuid();
        return (client, path, konto);
    }

    private static JsonElement Zeile(JsonElement liste, string tag, decimal betrag) =>
        liste.GetProperty("zeilen").EnumerateArray().Single(zeile => zeile.GetProperty("buchungsdatum").GetString() == tag && zeile.GetProperty("betrag").GetDecimal() == betrag);

    private static string Art(JsonElement zeile) => zeile.GetProperty("vorschlaege")[0].GetProperty("art").GetString()!;

    [TestMethod]
    public async Task DemoStatement_ShowsEveryCaseOfTheWorklist()
    {
        var (client, path, konto) = await OeffnenAsync();
        using (client)
        {
            var liste = await client.GetFromJsonAsync<JsonElement>($"{path}/bank/konten/{konto}/zeilen?filter=Alle");

            Assert.AreEqual(3, liste.GetProperty("geklaert").GetInt32(), "The grid invoice of September, the repair and the line of the duplicate pair (docs/DOPPELTE.md) are cleared.");
            Assert.AreEqual("Zugeordnet", Zeile(liste, "2026-10-17", -12.19m).GetProperty("stand").GetString());

            var sammel = Zeile(liste, "2026-10-12", 201.20m);
            Assert.AreEqual("Sammelzahlung", Art(sammel));
            Assert.IsTrue(sammel.GetProperty("vorschlaege")[0].GetProperty("eindeutig").GetBoolean());

            var mobilfunk = Zeile(liste, "2026-10-14", -71.82m);
            Assert.AreEqual("Zuordnung", Art(mobilfunk));
            StringAssert.Contains(mobilfunk.GetProperty("vorschlaege")[0].GetProperty("posten")[0].GetProperty("hinweis").GetString(), "Wird bezahlt am 14.10.2026");

            Assert.AreEqual("Zuordnung", Art(Zeile(liste, "2026-11-03", -640m)));
            Assert.AreEqual("Rueckbuchung", Art(Zeile(liste, "2026-10-06", 89.40m)));
            Assert.AreEqual("KeinGeschaeftsfall", Art(Zeile(liste, "2026-11-10", -300m)));

            var neu = Zeile(liste, "2026-11-16", -12.47m).GetProperty("vorschlaege")[0];
            Assert.AreEqual("NeueBuchung", neu.GetProperty("art").GetString());
            Assert.IsTrue(neu.GetProperty("neueBuchung").GetProperty("vollstaendig").GetBoolean());
            Assert.AreEqual("Netzbetreiber Beispiel GmbH", neu.GetProperty("neueBuchung").GetProperty("partnerName").GetString());
        }
    }

    [TestMethod]
    public async Task LineForAnOpenInvoice_IsAssigned_AndTheInvoiceIsPaidOnItsDay()
    {
        var (client, path, konto) = await OeffnenAsync();
        using (client)
        {
            var offen = await client.GetFromJsonAsync<JsonElement>($"{path}/rechnungen/offen");
            var rechnung = offen.GetProperty("rechnungen").EnumerateArray().Single(entry => entry.GetProperty("summeBrutto").GetDecimal() == 456m);
            var liste = await client.GetFromJsonAsync<JsonElement>($"{path}/bank/konten/{konto}/zeilen?filter=Alle");
            var zeile = Zeile(liste, "2026-11-25", 456m);
            var posten = zeile.GetProperty("vorschlaege")[0].GetProperty("posten")[0];
            Assert.AreEqual(rechnung.GetProperty("id").GetGuid(), posten.GetProperty("rechnungId").GetGuid());

            using var antwort = await client.PostAsJsonAsync($"{path}/bank/zuordnungen", new { zuordnungen = new[] { new { bewegungId = zeile.GetProperty("id").GetGuid(), version = zeile.GetProperty("version").GetInt32(), posten = new[] { new { buchungId = posten.GetProperty("buchungId").GetGuid(), betrag = posten.GetProperty("betrag").GetDecimal() } } } } });
            Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode, await antwort.Content.ReadAsStringAsync());

            var bezahlt = await client.GetFromJsonAsync<JsonElement>($"{path}/rechnungen/{rechnung.GetProperty("id").GetGuid()}");
            Assert.AreEqual("Bezahlt", bezahlt.GetProperty("status").GetString());
            Assert.AreEqual("2026-11-25", bezahlt.GetProperty("bezahltAm").GetString());

            // Taking the line back takes the payment back on the invoice.
            var zugeordnet = (await antwort.Content.ReadFromJsonAsync<JsonElement[]>())![0];
            using var zurueck = await client.DeleteAsync($"{path}/bank/zeilen/{zugeordnet.GetProperty("id").GetGuid()}/klaerung?version={zugeordnet.GetProperty("version").GetInt32()}");
            Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
            Assert.AreEqual("Ausgestellt", (await client.GetFromJsonAsync<JsonElement>($"{path}/rechnungen/{rechnung.GetProperty("id").GetGuid()}")).GetProperty("status").GetString());
        }
    }
}
