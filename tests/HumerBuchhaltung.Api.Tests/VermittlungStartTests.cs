using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// What the screens of a Vermittlung need beyond the invoices themselves: the installer's credit notes to choose from, „Was
/// ist zu tun?“ with orders waiting for their invoice, overdue invoices, drafts and the Kleinunternehmer counter, and how the
/// Einnahmen-Ausgaben-Rechnung counts the Ausgaben. A fixed clock (15 December 2026); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class VermittlungStartTests
{
    private static readonly DateTimeOffset Heute = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id);

    private sealed record Stored(Guid Id);

    private sealed record Books(HttpClient Client, string Path, Guid Anlagenbau, Guid Haendler, Guid Provision, Guid Buero) : IDisposable
    {
        public string Faelle => $"{Path}/vermittlungsfaelle";

        public string Rechnungen => $"{Path}/rechnungen";

        public void Dispose() => Client.Dispose();
    }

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
    public async Task Gutschriften_OfTheAuftraggeber_AreItsConfirmedEinnahmen_ThatAreNoInvoiceNoStornoAndNotCancelled()
    {
        using var books = await NewBooksAsync();
        var gutschrift = await EinnahmeAsync(books, books.Anlagenbau, "GS-4711", "2026-12-05", 300m);
        var aeltere = await EinnahmeAsync(books, books.Anlagenbau, "GS-4650", "2026-11-05", 120m);
        await EinnahmeAsync(books, books.Haendler, "GS-9001", "2026-12-06", 80m);
        var storniert = await EinnahmeAsync(books, books.Anlagenbau, "GS-4700", "2026-12-01", 50m);
        await Bestandsdaten.StornoAsync(s_factory, Guid.Parse(books.Path["/api/mandanten/".Length..]), storniert, new DateOnly(2026, 12, 2), "Doppelt erfasst");
        var fall = await FallAsync(books, "PV-Anlage Probe", 10_000m, 3m);
        var entwurf = await EntwurfAsync(books, fall);
        var rechnung = await PostOkAsync(books.Client, $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { version = entwurf.GetProperty("version").GetInt32() });
        Assert.AreEqual("Ausgestellt", rechnung.GetProperty("status").GetString());
        var zweiter = await FallAsync(books, "PV-Anlage Beispiel", 5_000m, 2m);
        await PutOkAsync(books.Client, $"{books.Faelle}/gutschrift", new { buchungId = aeltere, fallIds = new[] { zweiter } });

        var liste = await GetOkAsync(books.Client, $"{books.Faelle}/gutschriften?auftraggeberId={books.Anlagenbau}");

        var eintraege = liste.GetProperty("kandidaten").EnumerateArray().ToList();
        Assert.IsFalse(liste.GetProperty("weitere").GetBoolean());
        CollectionAssert.AreEqual(new[] { "GS-4711", "GS-4650" }, eintraege.Select(entry => entry.GetProperty("belegnummer").GetString()).ToArray(), "Newest first; the invoice's own Buchung, the cancelled one, its Storno and the other partner's are left out.");
        Assert.AreEqual(gutschrift, eintraege[0].GetProperty("buchungId").GetGuid());
        Assert.AreEqual((300m, "2026-12-05", "2026-12-09", 0), (eintraege[0].GetProperty("brutto").GetDecimal(), eintraege[0].GetProperty("belegdatum").GetString(), eintraege[0].GetProperty("zahlungsdatum").GetString(), eintraege[0].GetProperty("faelle").GetInt32()));
        Assert.AreEqual(1, eintraege[1].GetProperty("faelle").GetInt32(), "It settles one case already.");
    }

    [TestMethod]
    public async Task Gutschriften_WithoutAuftraggeber_AreRefusedInGerman_AndOfAnotherMandantNotFound()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Vermittlung");
        await EinnahmeAsync(books, books.Anlagenbau, "GS-4711", "2026-12-05", 300m);
        var path = $"{books.Faelle}/gutschriften?auftraggeberId={books.Anlagenbau}";

        using var ohne = await books.Client.GetAsync($"{books.Faelle}/gutschriften");
        using var fremderMandant = await fremd.Client.GetAsync(path);
        var fremderPartner = await GetOkAsync(fremd.Client, $"{fremd.Faelle}/gutschriften?auftraggeberId={books.Anlagenbau}");
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var alsAdmin = await admin.GetAsync(path);
        using var anonym = s_factory.CreateWebClient();
        using var ohneSitzung = await anonym.GetAsync(path);

        Assert.AreEqual(HttpStatusCode.BadRequest, ohne.StatusCode);
        StringAssert.Contains(await ohne.Content.ReadAsStringAsync(), "Auftraggeber");
        Assert.AreEqual(HttpStatusCode.NotFound, fremderMandant.StatusCode);
        Assert.AreEqual(0, fremderPartner.GetProperty("kandidaten").GetArrayLength(), "Through its own address another Mandant finds nothing of this one.");
        Assert.AreEqual(HttpStatusCode.NotFound, alsAdmin.StatusCode, "The administrator right gives no access to a Mandant's data.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, ohneSitzung.StatusCode);
    }

    [TestMethod]
    public async Task OffenePunkte_OfAKleinunternehmer_SpeakOfOrdersWaitingOverdueInvoicesDraftsAndTheCounter()
    {
        using var books = await NewBooksAsync();
        var musterhof = await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m);
        var carport = await FallAsync(books, "PV-Carport Lindenau", 27_000m, 2m);
        var gartenweg = await FallAsync(books, "PV-Anlage Gartenweg", 10_000m, 2.5m);
        await FallAsync(books, "PV-Anlage Probe", 5_000m, 2m, stand: "Beraten");

        // Gartenweg is invoiced on 20 November and due on 4 December; Musterhof and Carport wait.
        var entwurf = await EntwurfAsync(books, gartenweg);
        var ueberfaellig = await PostOkAsync(books.Client, $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { rechnungsdatum = "2026-11-20", version = entwurf.GetProperty("version").GetInt32() });

        var vorher = await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2026");

        Assert.AreEqual((2, 1140.00m, 1), Abrechnen(vorher), "600,00 + 540,00 € for one installer; the advised case has no order yet.");
        var rechnungen = vorher.GetProperty("rechnungen");
        Assert.AreEqual((1, 250.00m, 1, 250.00m), (rechnungen.GetProperty("anzahl").GetInt32(), rechnungen.GetProperty("summe").GetDecimal(), rechnungen.GetProperty("ueberfaellig").GetInt32(), rechnungen.GetProperty("summeUeberfaellig").GetDecimal()));
        var aelteste = rechnungen.GetProperty("aelteste");
        Assert.AreEqual((ueberfaellig.GetProperty("id").GetGuid(), "2026-001", "2026-12-04", 11), (aelteste.GetProperty("id").GetGuid(), aelteste.GetProperty("nummer").GetString(), aelteste.GetProperty("faelligAm").GetString(), aelteste.GetProperty("ueberfaelligTage").GetInt32()));
        Assert.AreEqual(0, vorher.GetProperty("entwuerfe").GetProperty("anzahl").GetInt32());
        var zaehler = vorher.GetProperty("kleinunternehmer");
        Assert.AreEqual(("ImRahmen", 250.00m, 55_000m), (zaehler.GetProperty("stufe").GetString(), zaehler.GetProperty("umsatz").GetDecimal(), zaehler.GetProperty("umsatzgrenze").GetDecimal()));
        Assert.AreEqual("Ueberfaellig", vorher.GetProperty("naechsterSchritt").GetString(), "Money that is due comes before the paperwork.");

        // Paid, the invoice is done; a draft with both waiting cases is the next step then.
        await PutOkAsync(books.Client, $"{books.Rechnungen}/{ueberfaellig.GetProperty("id").GetGuid()}/zahlung", new { bezahltAm = "2026-12-10", zahlungsweg = "Bank", version = ueberfaellig.GetProperty("version").GetInt32() });
        var nachZahlung = await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2026");
        Assert.AreEqual("Abrechnen", nachZahlung.GetProperty("naechsterSchritt").GetString());

        var sammel = await EntwurfAsync(books, musterhof, carport);
        var nachher = await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2026");

        Assert.AreEqual((0, 0m, 0), Abrechnen(nachher), "Named by a draft, they no longer wait for one.");
        Assert.AreEqual((1, sammel.GetProperty("id").GetGuid()), (nachher.GetProperty("entwuerfe").GetProperty("anzahl").GetInt32(), nachher.GetProperty("entwuerfe").GetProperty("einzigerId").GetGuid()));
        Assert.AreEqual(0, nachher.GetProperty("rechnungen").GetProperty("anzahl").GetInt32());
        Assert.AreEqual("Entwurf", nachher.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task OffenePunkte_AboveTheKleinunternehmerLimit_PutTheCounterFirst_AndWithRegelbesteuerungThereIsNoCounter()
    {
        using var books = await NewBooksAsync();
        using var regel = await NewBooksAsync("Regelbesteuerte Vermittlung", regelbesteuerung: true);
        await EinnahmeAsync(books, books.Anlagenbau, "GS-5000", "2026-10-15", 56_000m);
        await EinnahmeAsync(regel, regel.Anlagenbau, "GS-5000", "2026-10-15", 56_000m, steuerschluessel: "USt20");

        var ueber = await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2026");
        var regelbesteuert = await GetOkAsync(regel.Client, $"{regel.Path}/offene-punkte?jahr=2026");
        var ohneRegelwerk = await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2010");

        Assert.AreEqual(("Ueberschritten", "EndetMitJahresende"), (ueber.GetProperty("kleinunternehmer").GetProperty("stufe").GetString(), ueber.GetProperty("kleinunternehmer").GetProperty("folge").GetString()));
        Assert.AreEqual("Kleinunternehmer", ueber.GetProperty("naechsterSchritt").GetString());
        Assert.AreEqual(JsonValueKind.Null, regelbesteuert.GetProperty("kleinunternehmer").ValueKind, "The counter speaks only to a Kleinunternehmer.");
        Assert.AreEqual(JsonValueKind.Null, ohneRegelwerk.GetProperty("kleinunternehmer").ValueKind, "No rule set, no limit; the page still answers.");
    }

    [TestMethod]
    public async Task EinnahmenAusgaben_SaysHowTheAusgabenCount_GrossForAKleinunternehmer_NetOtherwise()
    {
        using var books = await NewBooksAsync();
        using var regel = await NewBooksAsync("Regelbesteuerte Vermittlung", regelbesteuerung: true);

        var klein = await GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var regelbesteuert = await GetOkAsync(regel.Client, $"{regel.Path}/einnahmen-ausgaben?jahr=2026");

        Assert.AreEqual("Nein", klein.GetProperty("vorsteuerabzug").GetString());
        Assert.AreEqual("Ja", regelbesteuert.GetProperty("vorsteuerabzug").GetString());
    }

    private static (int Anzahl, decimal Provision, int Auftraggeber) Abrechnen(JsonElement offen)
    {
        var abrechnen = offen.GetProperty("abrechnen");
        return (abrechnen.GetProperty("anzahl").GetInt32(), abrechnen.GetProperty("provision").GetDecimal(), abrechnen.GetProperty("auftraggeber").GetInt32());
    }

    // --- The books ----------------------------------------------------------------------------------------------------------

    private static async Task<Books> NewBooksAsync(string name = "Beispiel Vermittlung", bool regelbesteuerung = false)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        Guid mandantId;
        using (admin)
        {
            (client, var user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Einzelunternehmen" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        await PutOkAsync(client, $"{path}/stammdaten", new { officialName = "Bernd Beispiel", legalForm = "Einzelunternehmen", street = "Musterweg 1", postalCode = "4000", city = "Musterdorf", steuernummer = "00 000/0099", uid = regelbesteuerung ? "ATU99999999" : null });
        await CreateAsync(client, $"{path}/steuerprofile", regelbesteuerung
            ? new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal" }
            : new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Kleinunternehmer", verzichtAufKleinunternehmerbefreiung = false, uvaZeitraum = "Keiner" });
        var konto = await CreateAsync(client, $"{path}/bankkonten", new { label = "Privatkonto", iban = "AT61 1904 3002 3457 3201", accountHolder = "Bernd Beispiel", isActive = true });
        var provision = await CreateAsync(client, $"{path}/kategorien", new { name = "Provision", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } } });
        var buero = await CreateAsync(client, $"{path}/kategorien", new { name = "Büro", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeAufwendungen" } } });
        var anlagenbau = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Anlagenbau Muster GmbH", street = "Industriestraße 3", postalCode = "4600", city = "Wels", country = "AT", isCustomer = true, defaultKategorieId = provision });
        var haendler = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Speicherhandel Probe", isCustomer = true });
        await PutOkAsync(client, $"{path}/stammdaten/rechnungen", new { kategorieId = provision, bankkontoId = konto });
        return new Books(client, path, anlagenbau, haendler, provision, buero);
    }

    private static async Task<Guid> FallAsync(Books books, string bezeichnung, decimal summe, decimal satz, string stand = "AuftragErteilt")
    {
        var fall = await PostOkAsync(books.Client, books.Faelle, new
        {
            bezeichnung,
            endkunde = "Paula Probe",
            endkundeOrt = "Musterau",
            auftraggeberId = stand == "Beraten" ? (Guid?)null : books.Anlagenbau,
            auftragsnummer = stand == "Beraten" ? null : $"AB-{(int)(summe / 100):D3}",
            auftragsdatum = stand == "Beraten" ? null : "2026-11-10",
            auftragssumme = summe,
            provisionssatzProzent = satz,
            stand,
        });
        return fall.GetProperty("id").GetGuid();
    }

    private static Task<JsonElement> EntwurfAsync(Books books, params Guid[] faelle) =>
        PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungVon = "2026-11-01",
            leistungBis = "2026-11-19",
            positionen = faelle.Select(fall => new { vermittlungsfallId = fall }).ToArray(),
        });

    private static async Task<Guid> EinnahmeAsync(Books books, Guid partner, string belegnummer, string belegdatum, decimal betrag, string steuerschluessel = "KU")
    {
        var steuer = steuerschluessel == "USt20" ? betrag / 5m : 0m;
        var buchung = await PostOkAsync(books.Client, $"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = partner,
            belegnummer,
            belegdatum,
            leistungsdatum = belegdatum,
            zahlungsdatum = belegnummer == "GS-4711" ? "2026-12-09" : belegdatum,
            zahlungsweg = "Bank",
            positionen = new[] { new { bezeichnung = "Provision laut Gutschrift", kategorieId = books.Provision, steuerschluessel, netto = betrag, umsatzsteuer = steuer, brutto = betrag + steuer } },
        });
        return buchung.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!.Id;
    }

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

    private static async Task<JsonElement> PutOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PutAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
