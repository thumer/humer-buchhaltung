using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// A Kleinunternehmer in January 2027 with the year switched to 2027: the December invoice is overdue, an order waits, the
/// counter of the new year starts with last year beside it, and the Einnahmen-Ausgaben-Rechnung still counts the Ausgaben
/// gross. A fixed clock (12 January 2027); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class VermittlungJaenner2027Tests
{
    private static readonly DateTimeOffset Heute = new(2027, 1, 12, 9, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    private sealed record Row(Guid Id);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new EigenverbrauchTests.FixedTime(Heute));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task OffenePunkte2027_OfAKleinunternehmer_SpeakOfTheOverdueInvoice_TheWaitingOrder_AndTheNewCounter()
    {
        var (client, path, anlagenbau) = await NewBooksAsync();
        using var _ = client;
        var gartenweg = await FallAsync(client, path, anlagenbau, "PV-Anlage Gartenweg", "2026-11-20", 10_000m);
        await FallAsync(client, path, anlagenbau, "PV-Dach Musterhof", "2026-12-28", 20_000m);
        var entwurf = await PostOkAsync(client, $"{path}/rechnungen", new
        {
            geschaeftspartnerId = anlagenbau,
            leistungVon = "2026-11-20",
            leistungBis = "2026-11-20",
            positionen = new[] { new { vermittlungsfallId = gartenweg } },
        });
        await PostOkAsync(client, $"{path}/rechnungen/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { rechnungsdatum = "2026-12-15", version = entwurf.GetProperty("version").GetInt32() });

        var offen = await GetOkAsync(client, $"{path}/offene-punkte?jahr=2027");
        var ea = await GetOkAsync(client, $"{path}/einnahmen-ausgaben?jahr=2027");

        Assert.AreEqual("Ueberfaellig", offen.GetProperty("naechsterSchritt").GetString());
        Assert.AreEqual(("2026-001", 14), (offen.GetProperty("rechnungen").GetProperty("aelteste").GetProperty("nummer").GetString(), offen.GetProperty("rechnungen").GetProperty("aelteste").GetProperty("ueberfaelligTage").GetInt32()), "Due on 29 December.");
        Assert.AreEqual((1, 600.00m), (offen.GetProperty("abrechnen").GetProperty("anzahl").GetInt32(), offen.GetProperty("abrechnen").GetProperty("provision").GetDecimal()));
        var zaehler = offen.GetProperty("kleinunternehmer");
        Assert.AreEqual((2027, 0.00m, 250.00m, "ImRahmen"), (zaehler.GetProperty("jahr").GetInt32(), zaehler.GetProperty("umsatz").GetDecimal(), zaehler.GetProperty("umsatzVorjahr").GetDecimal(), zaehler.GetProperty("stufe").GetString()), "The invoice was performed in 2026.");
        Assert.AreEqual("1. Quartal 2027", offen.GetProperty("laufend").GetProperty("bezeichnung").GetString());
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("laufend").GetProperty("uva").ValueKind, "No UVA for a Kleinunternehmer.");
        Assert.AreEqual("Nein", ea.GetProperty("vorsteuerabzug").GetString());
    }

    private static async Task<(HttpClient Client, string Path, Guid Anlagenbau)> NewBooksAsync()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        Guid mandantId;
        using (admin)
        {
            (client, var user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Jänner Vermittlung", type = "Einzelunternehmen" });
            mandantId = (await create.Content.ReadFromJsonAsync<Row>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        using (var stammdaten = await client.PutAsJsonAsync($"{path}/stammdaten", new { officialName = "Bernd Beispiel", legalForm = "Einzelunternehmen", street = "Musterweg 1", postalCode = "4000", city = "Musterdorf", steuernummer = "00 000/0099" }))
        {
            Assert.AreEqual(HttpStatusCode.OK, stammdaten.StatusCode);
        }

        await CreateAsync(client, $"{path}/steuerprofile", new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Kleinunternehmer", verzichtAufKleinunternehmerbefreiung = false, uvaZeitraum = "Keiner" });
        var konto = await CreateAsync(client, $"{path}/bankkonten", new { label = "Privatkonto", iban = "AT61 1904 3002 3457 3201", accountHolder = "Bernd Beispiel", isActive = true });
        var provision = await CreateAsync(client, $"{path}/kategorien", new { name = "Provision", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" }, new { jahr = 2027, zeile = "Erloese" } } });
        var anlagenbau = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Anlagenbau Muster GmbH", street = "Industriestraße 3", postalCode = "4600", city = "Wels", country = "AT", isCustomer = true });
        using (var einstellungen = await client.PutAsJsonAsync($"{path}/stammdaten/rechnungen", new { kategorieId = provision, bankkontoId = konto }))
        {
            Assert.AreEqual(HttpStatusCode.OK, einstellungen.StatusCode, await einstellungen.Content.ReadAsStringAsync());
        }

        return (client, path, anlagenbau);
    }

    private static async Task<Guid> FallAsync(HttpClient client, string path, Guid anlagenbau, string bezeichnung, string auftragsdatum, decimal summe) =>
        (await PostOkAsync(client, $"{path}/vermittlungsfaelle", new
        {
            bezeichnung,
            endkunde = "Paula Probe",
            endkundeOrt = "Musterau",
            auftraggeberId = anlagenbau,
            auftragsnummer = "AB-2026-200",
            auftragsdatum,
            auftragssumme = summe,
            provisionssatzProzent = summe == 10_000m ? 2.5m : 3m,
            stand = "AuftragErteilt",
        })).GetProperty("id").GetGuid();

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object data) => (await PostOkAsync(client, path, data)).GetProperty("id").GetGuid();

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
