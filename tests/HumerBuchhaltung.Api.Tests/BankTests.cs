using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Bank statements through the API (docs/BANKIMPORT.md): import without duplicates, assigning lines to Buchungen through the
/// books' own steps, part and collective payments, „kein Geschäftsfall“ with learned rules, Vorschläge, returned payments,
/// open items, and who may do it. Every name, IBAN and amount is invented.
/// </summary>
[TestClass]
public sealed class BankTests
{
    private const string KontoIban = "AT611904300234573201";
    private const string ElektroIban = "AT680000000000007733";
    private const string PrivatIban = "AT510000000000002025";

    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");
    private static ApiFactory s_factory = null!;
    private static int s_zeitstempel;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Konto, Guid Elektro, Guid Ausgabe, Guid Einnahme) : IDisposable
    {
        public string Bank => $"{Path}/bank";

        public string Zeilen(string filter = "Alle") => $"{Bank}/konten/{Konto}/zeilen?filter={filter}";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Books> NewBooksAsync()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Sonnenstrom Muster", type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        await CreateAsync(client, $"{path}/steuerprofile", new
        {
            validFrom = "2012-04-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            verzichtAufKleinunternehmerbefreiung = true,
            uvaZeitraum = "Quartal",
            versteuerungsart = "Istbesteuerung",
        });
        var ausgabe = await CreateAsync(client, $"{path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true });
        var einnahme = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });
        var elektro = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true, isCustomer = true, ibans = new[] { ElektroIban }, defaultKategorieId = ausgabe.Id, defaultSteuerschluessel = "VSt20" });
        var konto = await CreateAsync(client, $"{path}/bankkonten", new { label = "Firmenkonto", iban = "AT61 1904 3002 3457 3201", isActive = true });
        return new Books(client, user, mandantId, path, konto.Id, elektro.Id, ausgabe.Id, einnahme.Id);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    // --- Files ----------------------------------------------------------------------------------------------------------------

    private static string Zeile(string tag, decimal betrag, string text, string? zeitstempel = null) =>
        $"{tag};\"{text}\";{tag};{betrag.ToString("0.00", Austrian)};EUR;{zeitstempel ?? $"{tag} 06:00:00:{Interlocked.Increment(ref s_zeitstempel) % 1000:D3}"}";

    private static byte[] Datei(params string[] zeilen) => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(string.Join("\n", zeilen) + "\n")];

    private static string AnElektro(string referenz) => $"Online Banking vom 01.10 um 08:00 Empfänger: Elektro Probe Zahlungsreferenz: {referenz} IBAN Empfänger: {ElektroIban} BIC Empfänger: BSPLATW1XXX";

    private static string Pruefsumme(byte[] datei) => Convert.ToHexStringLower(SHA256.HashData(datei));

    private static async Task<HttpResponseMessage> VorschauAsync(Books books, byte[] datei, string name = "auszug.csv", Guid? konto = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(datei);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        return await books.Client.PostAsync($"{books.Bank}/konten/{konto ?? books.Konto}/vorschau", form);
    }

    private static async Task<HttpResponseMessage> ImportAsync(Books books, byte[] datei, string? pruefsumme = null, string[]? fraglich = null, string name = "auszug.csv", Guid? konto = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(new { pruefsumme = pruefsumme ?? Pruefsumme(datei), fraglichUebernehmen = fraglich ?? [] })), "bestaetigung");
        var file = new ByteArrayContent(datei);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        return await books.Client.PostAsync($"{books.Bank}/konten/{konto ?? books.Konto}/importe", form);
    }

    private static async Task<JsonElement> ImportOkAsync(Books books, byte[] datei, Guid? konto = null)
    {
        using var response = await ImportAsync(books, datei, konto: konto);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement[]> ZeilenAsync(Books books, string filter = "Alle", Guid? konto = null) =>
        [.. (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Bank}/konten/{konto ?? books.Konto}/zeilen?filter={filter}")).GetProperty("zeilen").EnumerateArray()];

    private static async Task<JsonElement> ZeileAsync(Books books, decimal betrag, string tag) =>
        (await ZeilenAsync(books)).Single(zeile => zeile.GetProperty("betrag").GetDecimal() == betrag && zeile.GetProperty("buchungsdatum").GetString() == tag);

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static int Version(JsonElement element) => element.GetProperty("version").GetInt32();

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    // --- Buchungen ------------------------------------------------------------------------------------------------------------

    private static async Task<JsonElement> AusgabeAsync(Books books, string belegnummer, string belegdatum, string? zahlungsdatum, decimal netto, string zahlungsweg = "Bank") =>
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", new Dictionary<string, object?>
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = books.Elektro,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = belegdatum,
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = zahlungsweg,
            ["positionen"] = new[] { new { bezeichnung = "Reparatur", kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto, umsatzsteuer = netto * 0.2m, brutto = netto * 1.2m } },
        });

    private static async Task<JsonElement> BuchungAsync(Books books, Guid id) => await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{id}");

    /// <summary>Assigns the line; without <paramref name="posten"/> to the Buchungen of its best proposal, as the page sends them.</summary>
    private static async Task<JsonElement> ZuordnenOkAsync(Books books, JsonElement zeile, object? posten = null, bool zahlungsdatumUebernehmen = false, bool merken = false) =>
        (await PostOkAsync(books.Client, $"{books.Bank}/zuordnungen", new { zuordnungen = new[] { Zuordnung(zeile, posten, zahlungsdatumUebernehmen, merken) } }))[0];

    private static object Zuordnung(JsonElement zeile, object? posten = null, bool zahlungsdatumUebernehmen = false, bool merken = false) =>
        new { bewegungId = Id(zeile), version = Version(zeile), posten = posten ?? GezeigtePosten(zeile), zahlungsdatumUebernehmen, merken };

    private static object[] GezeigtePosten(JsonElement zeile) =>
        [.. zeile.GetProperty("vorschlaege")[0].GetProperty("posten").EnumerateArray().Select(posten => new { buchungId = posten.GetProperty("buchungId").GetGuid(), betrag = posten.GetProperty("betrag").GetDecimal() })];

    /// <summary>Reports a quarter of 2026 through the UVA, with the figures the books give: the snapshot the comparison reads.</summary>
    private static async Task ReportAsync(Books books, int quartal)
    {
        using var response = await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q{quartal}/meldung", new { gemeldetAm = "2026-11-10" });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    // --- Import ---------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Import_PreviewStoresNothing_ImportTakesThatFile_AndTheSameFileAgainAddsNothing()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Zeile("01.10.2026", -336m, AnElektro("RE-1")), Zeile("02.10.2026", 158.59m, "Auftraggeber: Stromabnehmer Muster AG Verwendungszweck: Gutschrift"));

        using (var vorschau = await VorschauAsync(books, datei))
        {
            Assert.AreEqual(HttpStatusCode.OK, vorschau.StatusCode, await vorschau.Content.ReadAsStringAsync());
            var body = await vorschau.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual(2, body.GetProperty("neu").GetInt32());
            Assert.AreEqual(Pruefsumme(datei), body.GetProperty("pruefsumme").GetString());
            Assert.AreEqual(158.59m, body.GetProperty("summeEingaenge").GetDecimal());
            Assert.AreEqual(-336m, body.GetProperty("summeAusgaenge").GetDecimal());
            Assert.IsFalse(body.GetProperty("ausPdf").GetBoolean());
        }

        Assert.IsEmpty(await ZeilenAsync(books), "The preview stores nothing.");

        var ergebnis = await ImportOkAsync(books, datei);
        Assert.AreEqual(2, ergebnis.GetProperty("neu").GetInt32());
        Assert.HasCount(2, await ZeilenAsync(books));

        using var nochmal = await ImportAsync(books, datei);
        Assert.AreEqual("Nichts Neues", (await ProblemAsync(nochmal)).Title);
        using var vorschauNochmal = await VorschauAsync(books, datei);
        var zweite = await vorschauNochmal.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(2, zweite.GetProperty("schonVorhanden").GetInt32());
        Assert.IsTrue(zweite.GetProperty("dateiSchonImportiert").GetBoolean());
        Assert.HasCount(2, await ZeilenAsync(books));

        var uebersicht = await books.Client.GetFromJsonAsync<JsonElement>(books.Bank);
        var konto = uebersicht.GetProperty("konten").EnumerateArray().Single();
        Assert.AreEqual(2, konto.GetProperty("offen").GetInt32());
        Assert.AreEqual("2026-10-01", konto.GetProperty("auszuegeAb").GetString());
    }

    [TestMethod]
    public async Task Import_LaterStatementOverlapping_AddsOnlyNewLines_AndAQuestionableOneOnlyWhenAsked()
    {
        using var books = await NewBooksAsync();
        var erste = Zeile("01.10.2026", -336m, AnElektro("RE-1"));
        var zweite = Zeile("05.10.2026", -50m, AnElektro("RE-2"));
        await ImportOkAsync(books, Datei(erste, zweite));

        // The same booking with another time stamp (as if the bank had changed it), and a new line.
        var anders = Zeile("05.10.2026", -50m, AnElektro("RE-2"), "05.10.2026 09:09:09:999");
        var neu = Zeile("07.10.2026", -12m, AnElektro("RE-3"));
        var datei = Datei(erste, anders, neu);
        using var vorschau = await VorschauAsync(books, datei);
        var body = await vorschau.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(1, body.GetProperty("neu").GetInt32());
        Assert.AreEqual(1, body.GetProperty("schonVorhanden").GetInt32());
        Assert.AreEqual(1, body.GetProperty("fraglich").GetInt32());
        var fraglich = body.GetProperty("zeilen").EnumerateArray().Single(zeile => zeile.GetProperty("stand").GetString() == "Fraglich");
        Assert.AreEqual(-50m, fraglich.GetProperty("vorhanden").GetProperty("betrag").GetDecimal());

        await ImportOkAsync(books, datei);
        Assert.HasCount(3, await ZeilenAsync(books), "The questionable line is not imported unless asked.");

        var mitFraglich = Datei(anders, Zeile("08.10.2026", -1m, AnElektro("RE-4")));
        using var import = await ImportAsync(books, mitFraglich, fraglich: [fraglich.GetProperty("fingerabdruck").GetString()!]);
        Assert.AreEqual(HttpStatusCode.OK, import.StatusCode, await import.Content.ReadAsStringAsync());
        Assert.HasCount(5, await ZeilenAsync(books));
    }

    [TestMethod]
    public async Task Import_FileOfAnotherAccount_IsRefused_ByTheIbanInItsName()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Zeile("01.10.2026", -336m, AnElektro("RE-1")));

        using var fremd = await VorschauAsync(books, datei, $"meinElba_umsaetze_{ElektroIban}_01_10_2026.csv");
        var problem = await ProblemAsync(fremd);
        Assert.AreEqual("Anderes Konto", problem.Title);
        StringAssert.Contains(problem.Detail, "7733");

        using var eigenes = await VorschauAsync(books, datei, $"meinElba_umsaetze_{KontoIban}_01_10_2026.csv");
        Assert.AreEqual(HttpStatusCode.OK, eigenes.StatusCode);
    }

    [TestMethod]
    public async Task Import_UnreadableOtherOrTooLargeFile_IsRefusedWithASentence_AndNothingStored()
    {
        using var books = await NewBooksAsync();

        var kaputt = Datei(Zeile("01.10.2026", -336m, AnElektro("RE-1")), "02.10.2026;\"Text\";02.10.2026;-5,00");
        var fehler = await ErrorsAsync(await VorschauAsync(books, kaputt));
        StringAssert.StartsWith(fehler["datei"].Single(), "Zeile 2: Erwartet wurden sechs");

        var bild = await ErrorsAsync(await VorschauAsync(books, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0], "auszug.csv"));
        StringAssert.Contains(bild["datei"].Single(), "CSV");

        var scan = await ErrorsAsync(await VorschauAsync(books, TestFiles.Pdf("kein Auszug"), "auszug.pdf"));
        StringAssert.Contains(scan["datei"].Single(), "CSV exportieren");

        var gross = new byte[(5 * 1024 * 1024) + 10];
        Array.Fill(gross, (byte)'a');
        await ProblemAsync(await VorschauAsync(books, gross), HttpStatusCode.RequestEntityTooLarge);

        var datei = Datei(Zeile("01.10.2026", -336m, AnElektro("RE-1")));
        Assert.AreEqual("Andere Datei", (await ProblemAsync(await ImportAsync(books, datei, pruefsumme: new string('0', 64)))).Title);
        Assert.IsEmpty(await ZeilenAsync(books));
    }

    [TestMethod]
    public async Task Import_SameFileAtTheSameTime_StoresEachLineOnce()
    {
        using var books = await NewBooksAsync();
        var datei = Datei([.. Enumerable.Range(1, 30).Select(tag => Zeile($"{tag:D2}.10.2026", -tag, AnElektro($"RE-{tag}")))]);

        var antworten = await Task.WhenAll(ImportAsync(books, datei), ImportAsync(books, datei), ImportAsync(books, datei));
        try
        {
            Assert.AreEqual(1, antworten.Count(antwort => antwort.StatusCode == HttpStatusCode.OK));
            Assert.IsTrue(antworten.All(antwort => antwort.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
            Assert.HasCount(30, await ZeilenAsync(books));
        }
        finally
        {
            Array.ForEach(antworten, antwort => antwort.Dispose());
        }
    }

    // --- Assigning ------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Zuordnen_UnpaidBuchung_IsPaidOnTheDayOfTheLine_AndUndoTakesThePaymentBack()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0262", "2026-10-14", null, 280m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -336m, AnElektro("RE-2026-0262"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var vorschlag = zeile.GetProperty("vorschlaege")[0];
        Assert.AreEqual("Zuordnung", vorschlag.GetProperty("art").GetString());
        Assert.IsTrue(vorschlag.GetProperty("eindeutig").GetBoolean());
        Assert.AreEqual(Id(buchung), vorschlag.GetProperty("posten")[0].GetProperty("buchungId").GetGuid());
        CollectionAssert.Contains(vorschlag.GetProperty("begruendung").EnumerateArray().Select(text => text.GetString()).ToArray(), "Belegnummer RE-2026-0262 steht im Text");

        var zugeordnet = await ZuordnenOkAsync(books, zeile);
        Assert.AreEqual("Zugeordnet", zugeordnet.GetProperty("stand").GetString());
        Assert.IsTrue(zugeordnet.GetProperty("zuordnungen")[0].GetProperty("zahlungGesetzt").GetBoolean());
        var bezahlt = await BuchungAsync(books, Id(buchung));
        Assert.AreEqual("2026-10-20", bezahlt.GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual("Bank", bezahlt.GetProperty("zahlungsweg").GetString());

        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zeile)}/klaerung?version={Version(zugeordnet)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual("Offen", (await zurueck.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stand").GetString());
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").ValueKind);
    }

    // --- Closed year (S1-14) ----------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task ClosedYear_PayingABuchungInItFromALine_IsRefusedQuietly_NothingIsSet()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0900", "2026-09-30", null, 280m);
        await ImportOkAsync(books, Datei(Zeile("01.10.2026", -336m, AnElektro("RE-2026-0900"))));
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        using var zuordnen = await books.Client.PostAsJsonAsync($"{books.Bank}/zuordnungen", new { zuordnungen = new[] { new { bewegungId = Id(zeile), version = Version(zeile), posten = new[] { new { buchungId = Id(buchung), betrag = (decimal?)null } } } } });

        var problem = await ProblemAsync(zuordnen);
        StringAssert.Contains(problem.Detail ?? string.Join(" ", await ErrorTexteAsync(zuordnen)), "2026 ist abgeschlossen");
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").ValueKind, "Nothing was set.");
        Assert.AreEqual("Offen", (await ZeilenAsync(books, "Offen")).Single().GetProperty("stand").GetString());
    }

    [TestMethod]
    public async Task ClosedYear_TakingBackALineThatPaidABuchungInIt_IsRefusedQuietly_NothingChanges()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0901", "2026-09-30", null, 280m);
        await ImportOkAsync(books, Datei(Zeile("01.10.2026", -336m, AnElektro("RE-2026-0901"))));
        var zugeordnet = await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);

        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zugeordnet)}/klaerung?version={Version(zugeordnet)}");

        var problem = await ProblemAsync(zurueck);
        StringAssert.Contains(problem.Detail, "2026 ist abgeschlossen");
        Assert.AreEqual("2026-10-01", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString(), "The payment stays.");
        Assert.IsEmpty(await ZeilenAsync(books, "Offen"), "The line stays assigned.");
    }

    [TestMethod]
    public async Task ClosedYear_ABuchungFromALineInIt_IsRefusedQuietly()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("12.11.2026", -60m, AnElektro("Kleinteile"))));
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        using var erfassen = await books.Client.PostAsJsonAsync($"{books.Bank}/zeilen/{Id(zeile)}/buchung", new
        {
            version = Version(zeile),
            buchung = new
            {
                art = "Ausgabe",
                geschaeftspartnerId = books.Elektro,
                belegnummer = "KT-2",
                belegdatum = "2026-11-10",
                zahlungsweg = "Bank",
                positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 50m, umsatzsteuer = 10m, brutto = 60m } },
            },
        });
        var vorschlag = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });
        var vorschlagId = vorschlag.GetProperty("vorschlagBuchungId").GetGuid();
        var eingang = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{vorschlagId}");
        using var bestaetigen = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlagId, version = eingang.GetProperty("buchung").GetProperty("version").GetInt32() } } });

        StringAssert.Contains((await ProblemAsync(erfassen)).Detail, "2026 ist abgeschlossen");
        Assert.IsFalse(bestaetigen.IsSuccessStatusCode);
        StringAssert.Contains(await bestaetigen.Content.ReadAsStringAsync(), "2026 ist abgeschlossen");
    }

    [TestMethod]
    public async Task Jahresabschluss_ChecklistNamesTheOpenLinesOfTheYear_AsAHint()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("01.10.2026", -336m, AnElektro("RE-2026-0902")), Zeile("02.10.2026", -12m, AnElektro("RE-2026-0903"))));
        var kleinteil = await ZeileAsync(books, -12m, "2026-10-02");
        await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(kleinteil)}/kein-geschaeftsfall", new { version = Version(kleinteil), grund = "Sonstiges" });

        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/jahresabschluss/2026");
        var stand2025 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/jahresabschluss/2025");

        var bank = stand.GetProperty("punkte").EnumerateArray().Single(punkt => punkt.GetProperty("art").GetString() == "Bank");
        Assert.AreEqual(("Hinweis", 1), (bank.GetProperty("stand").GetString(), bank.GetProperty("anzahl").GetInt32()));
        Assert.AreEqual("Erledigt", stand2025.GetProperty("punkte").EnumerateArray().Single(punkt => punkt.GetProperty("art").GetString() == "Bank").GetProperty("stand").GetString());
    }

    private static async Task<string[]> ErrorTexteAsync(HttpResponseMessage response) =>
        [.. (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Values.SelectMany(texte => texte)];

    [TestMethod]
    public async Task Zuordnen_BuchungPaidOnAnotherDay_KeepsItsDayUnlessAsked()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-7", "2026-10-10", "2026-10-15", 100m);
        await ImportOkAsync(books, Datei(Zeile("17.10.2026", -120m, AnElektro("RE-7"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        StringAssert.Contains(zeile.GetProperty("vorschlaege")[0].GetProperty("posten")[0].GetProperty("hinweis").GetString(), "15.10.2026");

        var zugeordnet = await ZuordnenOkAsync(books, zeile);
        Assert.IsFalse(zugeordnet.GetProperty("zuordnungen")[0].GetProperty("zahlungGesetzt").GetBoolean());
        Assert.AreEqual("2026-10-15", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());

        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zeile)}/klaerung?version={Version(zugeordnet)}");
        var offen = await zurueck.Content.ReadFromJsonAsync<JsonElement>();
        await ZuordnenOkAsync(books, offen, zahlungsdatumUebernehmen: true);
        Assert.AreEqual("2026-10-17", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task Teilzahlung_TwoLines_PayTheBuchungOnTheDayOfTheLast_AndAcrossQuartersAreRefused()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0300", "2026-10-01", null, 400m);
        await ImportOkAsync(books, Datei(
            Zeile("05.10.2026", -100m, AnElektro("RE-2026-0300 Anzahlung")),
            Zeile("20.11.2026", -380m, AnElektro("RE-2026-0300 Rest"))));

        var erste = await ZeileAsync(books, -100m, "2026-10-05");
        Assert.AreEqual("Teilzahlung", erste.GetProperty("vorschlaege")[0].GetProperty("art").GetString());
        await ZuordnenOkAsync(books, erste, new[] { new { buchungId = Id(buchung), betrag = -100m } });
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").ValueKind, "A part leaves it unpaid.");

        var zweite = await ZeileAsync(books, -380m, "2026-11-20");
        Assert.AreEqual(-380m, zweite.GetProperty("vorschlaege")[0].GetProperty("posten")[0].GetProperty("offen").GetDecimal());
        await ZuordnenOkAsync(books, zweite);
        Assert.AreEqual("2026-11-20", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());

        // The first part can only go back after the one that completed the payment.
        var ersteJetzt = await ZeileAsync(books, -100m, "2026-10-05");
        Assert.IsFalse(ersteJetzt.GetProperty("zuruecknehmbar").GetBoolean());

        // Parts in two quarters: one day of payment would be wrong for one of them.
        var quer = await AusgabeAsync(books, "RE-2026-0400", "2026-09-01", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("28.09.2026", -60m, AnElektro("RE-2026-0400")), Zeile("02.10.2026", -60m, AnElektro("RE-2026-0400"))));
        await ZuordnenOkAsync(books, await ZeileAsync(books, -60m, "2026-09-28"), new[] { new { buchungId = Id(quer), betrag = -60m } });
        var oktober = await ZeileAsync(books, -60m, "2026-10-02");
        using var abgelehnt = await books.Client.PostAsJsonAsync($"{books.Bank}/zuordnungen", new { zuordnungen = new[] { new { bewegungId = Id(oktober), version = Version(oktober), posten = new[] { new { buchungId = Id(quer), betrag = -60m } } } } });
        Assert.AreEqual("Teilzahlungen in verschiedenen Zeiträumen", (await ProblemAsync(abgelehnt)).Title);
    }

    [TestMethod]
    public async Task Sammelzahlung_OneLineForTwoBuchungen_PaysBoth()
    {
        using var books = await NewBooksAsync();
        var erste = await AusgabeAsync(books, "RE-2026-0501", "2026-10-01", null, 100m);
        var zweite = await AusgabeAsync(books, "RE-2026-0502", "2026-10-03", null, 50m);
        await ImportOkAsync(books, Datei(Zeile("10.10.2026", -180m, AnElektro("RE-2026-0501 RE-2026-0502"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        var arbeitsliste = await books.Client.GetFromJsonAsync<JsonElement>(books.Zeilen("Offen"));
        Assert.AreEqual(1, arbeitsliste.GetProperty("eindeutig").GetInt32());
        Assert.AreEqual("Sammelzahlung", zeile.GetProperty("vorschlaege")[0].GetProperty("art").GetString());

        // „Alle eindeutigen zuordnen“: the best proposal as shown.
        var zugeordnet = await ZuordnenOkAsync(books, zeile);

        Assert.HasCount(2, zugeordnet.GetProperty("zuordnungen").EnumerateArray());
        Assert.AreEqual("2026-10-10", (await BuchungAsync(books, Id(erste))).GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual("2026-10-10", (await BuchungAsync(books, Id(zweite))).GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task Zuordnen_ReportedPayment_CanBeTakenBackAndAssignedAgain_WhileTheReportStays()
    {
        // Arrange: a payment set from the bank, its quarter reported.
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0177", "2026-07-10", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("05.08.2026", -120m, AnElektro("RE-2026-0177"))));
        var zugeordnet = await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());
        await ReportAsync(books, 3);

        // Act: taken back, then assigned again.
        var zeile = (await ZeilenAsync(books, "Geklaert")).Single();
        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zugeordnet)}/klaerung?version={Version(zeile)}");
        var ohneZahlung = await BuchungAsync(books, Id(buchung));
        var q3 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3");
        var wieder = await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());

        // Assert: until its year is closed a reported payment is changed like any other; the report keeps its figures.
        Assert.IsTrue(zeile.GetProperty("zuruecknehmbar").GetBoolean());
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual(JsonValueKind.Null, ohneZahlung.GetProperty("zahlungsdatum").ValueKind);
        Assert.AreEqual("Gemeldet", ohneZahlung.GetProperty("status").GetString(), "Still reported: an information, no lock.");
        Assert.IsTrue(q3.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "Without the payment the Vorsteuer is out of Q3: the books differ from the report.");
        Assert.AreEqual(20.00m, q3.GetProperty("vergleich").GetProperty("kennzahlen").EnumerateArray().Single(kennzahl => kennzahl.GetProperty("nummer").GetString() == "060").GetProperty("gemeldet").GetDecimal());
        Assert.AreEqual("Zugeordnet", wieder.GetProperty("stand").GetString());
        Assert.AreEqual("2026-08-05", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
        Assert.IsFalse((await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3")).GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "Paid again on the same day: as reported.");
    }

    [TestMethod]
    public async Task Zuordnen_CashBuchung_IsNoCandidate_AndNeverMissesABankLine()
    {
        using var books = await NewBooksAsync();
        await AusgabeAsync(books, "Bon-1", "2026-10-08", "2026-10-08", 40m, zahlungsweg: "Bar");
        var bank = await AusgabeAsync(books, "RE-9", "2026-10-02", "2026-10-09", 10m);
        await ImportOkAsync(books, Datei(Zeile("08.10.2026", -48m, AnElektro("Bon-1")), Zeile("10.10.2026", -3m, AnElektro("Spesen"))));

        var zeile = await ZeileAsync(books, -48m, "2026-10-08");
        Assert.IsTrue(zeile.GetProperty("vorschlaege").EnumerateArray().All(vorschlag => vorschlag.GetProperty("posten").GetArrayLength() == 0));

        var posten = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Bank}/konten/{books.Konto}/offene-posten");
        Assert.AreEqual(Id(bank), posten.GetProperty("buchungenOhneBankzeile").EnumerateArray().Single().GetProperty("buchungId").GetGuid(), "Paid through the bank in the covered days, without a line; the cash receipt never counts.");
        Assert.HasCount(2, posten.GetProperty("bankzeilen").EnumerateArray());
    }

    // --- Other ways to clear a line -------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task KeinGeschaeftsfall_Remembered_IsProposedForTheNextLine_AndTheRuleCanBeDeleted()
    {
        using var books = await NewBooksAsync();
        var privat = $"Online Banking vom 10.11 um 20:15 Empfänger: Anna Muster Zahlungsreferenz: Privatentnahme IBAN Empfänger: {PrivatIban}";
        await ImportOkAsync(books, Datei(Zeile("10.11.2026", -300m, privat)));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var geklaert = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/kein-geschaeftsfall", new { version = Version(zeile), grund = "Privat", notiz = "Entnahme Anna", merken = true });
        Assert.AreEqual("KeinGeschaeftsfall", geklaert.GetProperty("stand").GetString());
        Assert.AreEqual("Privat", geklaert.GetProperty("grund").GetString());

        await ImportOkAsync(books, Datei(Zeile("10.12.2026", -200m, privat)));
        var naechste = (await ZeilenAsync(books, "Offen")).Single();
        var vorschlag = naechste.GetProperty("vorschlaege")[0];
        Assert.AreEqual("KeinGeschaeftsfall", vorschlag.GetProperty("art").GetString());
        Assert.AreEqual("Privat", vorschlag.GetProperty("grund").GetString());

        var regel = (await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Bank}/regeln"))!.Single();
        Assert.AreEqual("GegenIban", regel.GetProperty("merkmal").GetString());
        Assert.AreEqual(PrivatIban, regel.GetProperty("wert").GetString());
        using var geloescht = await books.Client.DeleteAsync($"{books.Bank}/regeln/{Id(regel)}?version={Version(regel)}");
        Assert.AreEqual(HttpStatusCode.OK, geloescht.StatusCode);
        Assert.IsEmpty((await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Bank}/regeln"))!);
        Assert.AreNotEqual("KeinGeschaeftsfall", (await ZeilenAsync(books, "Offen")).Single().GetProperty("vorschlaege")[0].GetProperty("art").GetString());
    }

    [TestMethod]
    public async Task Vorschlag_GoesToTheEingangFromTheBank_AndRejectingItThereOpensTheLineAgain()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("16.11.2026", -12.48m, AnElektro("Ersatzteil"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        var neu = zeile.GetProperty("vorschlaege").EnumerateArray().Single(vorschlag => vorschlag.GetProperty("art").GetString() == "NeueBuchung").GetProperty("neueBuchung");
        Assert.IsTrue(neu.GetProperty("vollstaendig").GetBoolean(), "Partner by IBAN, its Kategorie and Steuerschlüssel.");
        Assert.AreEqual("Elektro Probe", neu.GetProperty("partnerName").GetString());

        var imEingang = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });
        Assert.AreEqual("ImEingang", imEingang.GetProperty("stand").GetString());
        var vorschlagId = imEingang.GetProperty("vorschlagBuchungId").GetGuid();
        var eingang = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{vorschlagId}");
        Assert.AreEqual("Bank", eingang.GetProperty("buchung").GetProperty("herkunft").GetString());
        Assert.AreEqual("2026-11-16", eingang.GetProperty("buchung").GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(12.48m, eingang.GetProperty("buchung").GetProperty("positionen")[0].GetProperty("brutto").GetDecimal());

        await PostOkAsync(books.Client, $"{books.Path}/vorschlaege/reject", new { vorschlaege = new[] { new { id = vorschlagId, version = eingang.GetProperty("buchung").GetProperty("version").GetInt32() } } });

        var wieder = (await ZeilenAsync(books, "Offen")).Single();
        Assert.AreEqual("Offen", wieder.GetProperty("stand").GetString());
        StringAssert.Contains(wieder.GetProperty("hinweis").GetString(), "abgelehnt");
        await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(wieder)}/kein-geschaeftsfall", new { version = Version(wieder), grund = "Sonstiges" });
    }

    [TestMethod]
    public async Task Vorschlag_WithoutPartner_SaysWhatIsMissing()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("30.11.2026", -6.20m, "Zahlungsreferenz: Kontoführung November 2026")));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        using var response = await books.Client.PostAsJsonAsync($"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });

        var fehler = await ErrorsAsync(response);
        CollectionAssert.IsSubsetOf(new[] { "geschaeftspartnerId", "kategorieId" }, fehler.Keys.ToArray());
    }

    [TestMethod]
    public async Task BuchungErfassen_ForALine_IsPaidOnItsDayAndAssigned_AndAWrongAmountIsRefused()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("12.11.2026", -60m, AnElektro("Kleinteile"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        object Buchung(decimal netto) => new
        {
            version = Version(zeile),
            merken = true,
            buchung = new
            {
                art = "Ausgabe",
                geschaeftspartnerId = books.Elektro,
                belegnummer = "KT-1",
                belegdatum = "2026-11-10",
                zahlungsweg = "Bar",
                positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto, umsatzsteuer = netto * 0.2m, brutto = netto * 1.2m } },
            },
        };

        var falsch = await ErrorsAsync(await books.Client.PostAsJsonAsync($"{books.Bank}/zeilen/{Id(zeile)}/buchung", Buchung(40m)));
        Assert.IsTrue(falsch.ContainsKey("positionen"));

        var erfasst = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/buchung", Buchung(50m));
        Assert.AreEqual("Zugeordnet", erfasst.GetProperty("stand").GetString());
        var buchung = await BuchungAsync(books, erfasst.GetProperty("zuordnungen")[0].GetProperty("buchungId").GetGuid());
        Assert.AreEqual("2026-11-12", buchung.GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual("Bank", buchung.GetProperty("zahlungsweg").GetString(), "Paid with the line, whatever the form said.");
        Assert.AreEqual("Geprueft", buchung.GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Rueckbuchung_PairsBothLines_TakesTheEarlierPaymentBack_AndUndoOpensBoth()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0611", "2026-10-01", null, 100m);
        var lastschrift = $"Zahlungsempfänger: Elektro Probe Zahlungsreferenz: RE-2026-0611 IBAN Zahlungsempfänger: {ElektroIban} Mandat: EP-1, 01.01.2025";
        var zurueck = $"Auftraggeber: Elektro Probe Verwendungszweck: Rücklastschrift IBAN Auftraggeber: {ElektroIban} Mandat: EP-1, 01.01.2025";
        await ImportOkAsync(books, Datei(Zeile("02.10.2026", -120m, lastschrift), Zeile("06.10.2026", 120m, zurueck)));
        await ZuordnenOkAsync(books, await ZeileAsync(books, -120m, "2026-10-02"));
        Assert.AreEqual("2026-10-02", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());

        var rueck = await ZeileAsync(books, 120m, "2026-10-06");
        var vorschlag = rueck.GetProperty("vorschlaege").EnumerateArray().Single(entry => entry.GetProperty("art").GetString() == "Rueckbuchung");
        var gepaart = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(rueck)}/rueckbuchung", new { version = Version(rueck), gegenzeileId = vorschlag.GetProperty("rueckbuchungZuId").GetGuid() });

        Assert.AreEqual("Rueckbuchung", gepaart.GetProperty("grund").GetString());
        Assert.AreEqual("Rueckbuchung", (await ZeileAsync(books, -120m, "2026-10-02")).GetProperty("grund").GetString());
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").ValueKind, "The money came back: the Buchung is unpaid again.");

        using var undo = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(rueck)}/klaerung?version={Version(gepaart)}");
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());
        Assert.HasCount(2, await ZeilenAsync(books, "Offen"));
    }

    [TestMethod]
    public async Task OffenePunkte_CountTheLinesToClear()
    {
        using var books = await NewBooksAsync();
        var vorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        Assert.AreEqual(JsonValueKind.Null, vorher.GetProperty("bankzeilen").ValueKind);

        await ImportOkAsync(books, Datei(Zeile("03.10.2026", -1m, AnElektro("A")), Zeile("04.10.2026", -2m, AnElektro("B"))));

        var nachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        Assert.AreEqual(2, nachher.GetProperty("bankzeilen").GetProperty("anzahl").GetInt32());
        Assert.AreEqual("2026-10-03", nachher.GetProperty("bankzeilen").GetProperty("aeltester").GetString());
    }

    // --- After the review ---------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task AlleEindeutigen_TwoLinesShownForOneBuchung_RefuseTheWholeStep_AndNothingIsSet()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0700", "2026-10-01", null, 100m);
        var zweite = await AusgabeAsync(books, "RE-2026-0701", "2026-10-02", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("05.10.2026", -120m, AnElektro("RE-2026-0700")), Zeile("06.10.2026", -120m, AnElektro("RE-2026-0700 nochmals"))));
        var zeilen = await ZeilenAsync(books, "Offen");
        Assert.IsTrue(zeilen.All(zeile => GezeigtePosten(zeile).Length == 1 && zeile.GetProperty("vorschlaege")[0].GetProperty("posten")[0].GetProperty("buchungId").GetGuid() == Id(buchung)));

        using var sammel = await books.Client.PostAsJsonAsync($"{books.Bank}/zuordnungen", new { zuordnungen = zeilen.Select(zeile => Zuordnung(zeile)).ToArray() });

        Assert.AreEqual(HttpStatusCode.BadRequest, sammel.StatusCode, await sammel.Content.ReadAsStringAsync());
        Assert.HasCount(2, await ZeilenAsync(books, "Offen"));
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, (await BuchungAsync(books, Id(zweite))).GetProperty("zahlungsdatum").ValueKind, "Never the next best one.");

        using var ohnePosten = await books.Client.PostAsJsonAsync($"{books.Bank}/zuordnungen", new { zuordnungen = new[] { new { bewegungId = Id(zeilen[0]), version = Version(zeilen[0]) } } });
        Assert.IsTrue((await ErrorsAsync(ohnePosten)).ContainsKey("posten"), "Nothing is assigned the person has not seen.");
    }

    [TestMethod]
    public async Task Teilzahlung_TwoPartsInOneStep_TheFirstCannotGoBackAlone()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0800", "2026-10-01", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("05.10.2026", -60m, AnElektro("RE-2026-0800 Teil 1")), Zeile("05.10.2026", -60m, AnElektro("RE-2026-0800 Teil 2"))));
        var zeilen = await ZeilenAsync(books, "Offen");

        var geklaert = await PostOkAsync(books.Client, $"{books.Bank}/zuordnungen", new { zuordnungen = zeilen.Select(zeile => Zuordnung(zeile, new[] { new { buchungId = Id(buchung), betrag = -60m } })).ToArray() });

        Assert.AreEqual("2026-10-05", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
        var ohneZahlung = geklaert.EnumerateArray().Single(zeile => !zeile.GetProperty("zuordnungen")[0].GetProperty("zahlungGesetzt").GetBoolean());
        Assert.IsFalse((await ZeilenAsync(books)).Single(zeile => Id(zeile) == Id(ohneZahlung)).GetProperty("zuruecknehmbar").GetBoolean());
        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(ohneZahlung)}/klaerung?version={Version(ohneZahlung)}");
        await ProblemAsync(zurueck);
        Assert.AreEqual("2026-10-05", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task Teilzahlung_EarlierPartOnAnotherAccount_CountsWithItsOwnDay()
    {
        using var books = await NewBooksAsync();
        var zweitesKonto = (await CreateAsync(books.Client, $"{books.Path}/bankkonten", new { label = "Sparkonto", iban = "AT51 0000 0000 0000 2025", isActive = true })).Id;
        var buchung = await AusgabeAsync(books, "RE-2026-0900", "2026-09-01", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("28.09.2026", -60m, AnElektro("RE-2026-0900"))), zweitesKonto);
        var september = (await ZeilenAsync(books, "Offen", zweitesKonto)).Single();
        await ZuordnenOkAsync(books, september, new[] { new { buchungId = Id(buchung), betrag = -60m } });
        await ImportOkAsync(books, Datei(Zeile("02.10.2026", -60m, AnElektro("RE-2026-0900"))));
        var oktober = (await ZeilenAsync(books, "Offen")).Single();

        using var abgelehnt = await books.Client.PostAsJsonAsync($"{books.Bank}/zuordnungen", new { zuordnungen = new[] { Zuordnung(oktober, new[] { new { buchungId = Id(buchung), betrag = -60m } }) } });

        Assert.AreEqual("Teilzahlungen in verschiedenen Zeiträumen", (await ProblemAsync(abgelehnt)).Title);
    }

    [TestMethod]
    public async Task Vorschlag_ConfirmedChangedInTheEingang_AsksToBeLookedAt()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("16.11.2026", -12.48m, AnElektro("Ersatzteil"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        var imEingang = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });
        var vorschlag = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{imEingang.GetProperty("vorschlagBuchungId").GetGuid()}");
        var buchung = vorschlag.GetProperty("buchung");
        var position = buchung.GetProperty("positionen")[0];

        await PostOkAsync(books.Client, $"{books.Path}/vorschlaege/confirm", new
        {
            vorschlaege = new[]
            {
                new
                {
                    id = buchung.GetProperty("id").GetGuid(),
                    version = buchung.GetProperty("version").GetInt32(),
                    buchung = new
                    {
                        art = "Ausgabe",
                        geschaeftspartnerId = books.Elektro,
                        belegnummer = "Ersatzteil",
                        belegdatum = "2026-11-16",
                        zahlungsdatum = "2026-11-16",
                        zahlungsweg = "Bar",
                        positionen = new[] { new { kategorieId = position.GetProperty("kategorieId").GetGuid(), steuerschluessel = "VSt20", netto = 10.40m, umsatzsteuer = 2.08m, brutto = 12.48m } },
                    },
                },
            },
        });

        var danach = (await ZeilenAsync(books)).Single();
        Assert.AreEqual("Zugeordnet", danach.GetProperty("stand").GetString());
        Assert.IsTrue(danach.GetProperty("bitteAnsehen").GetBoolean());
        StringAssert.Contains(danach.GetProperty("hinweis").GetString(), "Zahlungsweg");
    }

    [TestMethod]
    public async Task OffenePosten_GapBetweenStatements_IsNoDayWithoutBankLine()
    {
        using var books = await NewBooksAsync();
        var inDerLuecke = await AusgabeAsync(books, "RE-L-1", "2026-10-08", "2026-10-10", 10m);
        var abgedeckt = await AusgabeAsync(books, "RE-L-2", "2026-10-01", "2026-10-03", 20m);
        await ImportOkAsync(books, Datei(Zeile("01.10.2026", -1m, AnElektro("A")), Zeile("05.10.2026", -2m, AnElektro("B"))));
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -3m, AnElektro("C")), Zeile("25.10.2026", -4m, AnElektro("D"))));

        var posten = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Bank}/konten/{books.Konto}/offene-posten");

        var ohne = posten.GetProperty("buchungenOhneBankzeile").EnumerateArray().Select(entry => entry.GetProperty("buchungId").GetGuid()).ToArray();
        CollectionAssert.Contains(ohne, Id(abgedeckt));
        CollectionAssert.DoesNotContain(ohne, Id(inDerLuecke));
        Assert.HasCount(2, posten.GetProperty("abschnitte").EnumerateArray());
    }

    [TestMethod]
    public async Task Import_OnlyQuestionableLinesLeftOut_SaysSo_AndTheFileWithoutAccountIsNamedInThePreview()
    {
        using var books = await NewBooksAsync();
        var zeile = Zeile("05.10.2026", -50m, AnElektro("RE-2"));
        await ImportOkAsync(books, Datei(zeile));
        var anders = Datei(Zeile("05.10.2026", -50m, AnElektro("RE-2"), "05.10.2026 09:09:09:999"));

        using var vorschau = await VorschauAsync(books, anders);
        Assert.IsTrue((await vorschau.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("kontoNichtGenannt").GetBoolean());
        using var mitKonto = await VorschauAsync(books, anders, $"meinElba_umsaetze_{KontoIban}_01_10_2026.csv");
        Assert.IsFalse((await mitKonto.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("kontoNichtGenannt").GetBoolean());

        using var import = await ImportAsync(books, anders);
        Assert.AreEqual("Nur fragliche Zeilen", (await ProblemAsync(import)).Title);
    }

    [TestMethod]
    public async Task List_ShowsClearedLinesInPages()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("01.10.2026", -1m, AnElektro("A")), Zeile("02.10.2026", -2m, AnElektro("B")), Zeile("03.10.2026", -3m, AnElektro("C"))));
        foreach (var zeile in (await ZeilenAsync(books)).Take(2))
        {
            await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/kein-geschaeftsfall", new { version = Version(zeile), grund = "Sonstiges" });
        }

        var erste = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Bank}/konten/{books.Konto}/zeilen?filter=Alle&anzahl=1");

        Assert.HasCount(2, erste.GetProperty("zeilen").EnumerateArray(), "Every open line and one cleared.");
        Assert.AreEqual(1, erste.GetProperty("weitere").GetInt32());
        Assert.AreEqual(2, erste.GetProperty("geklaert").GetInt32());
    }

    [TestMethod]
    public async Task Stammdaten_PartnerWithALearnedRule_SaysTheRuleIsWhyItStays()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0262", "2026-10-14", null, 280m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -336m, AnElektro("RE-2026-0262"))));
        await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single(), merken: true);
        _ = buchung;

        using var loeschen = await books.Client.DeleteAsync($"{books.Path}/geschaeftspartner/{books.Elektro}");

        Assert.AreEqual("Wird von einer Bankregel verwendet", (await ProblemAsync(loeschen)).Title);
    }

    [TestMethod]
    public async Task BuchungErfassen_TakingBack_SaysTheBuchungStays()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("12.11.2026", -60m, AnElektro("Kleinteile"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/buchung", new
        {
            version = Version(zeile),
            buchung = new
            {
                art = "Ausgabe",
                geschaeftspartnerId = books.Elektro,
                belegnummer = "KT-2",
                belegdatum = "2026-11-10",
                zahlungsweg = "Bank",
                positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 50m, umsatzsteuer = 10m, brutto = 60m } },
            },
        });

        var geklaert = (await ZeilenAsync(books)).Single();

        Assert.IsTrue(geklaert.GetProperty("zuruecknehmbar").GetBoolean());
        StringAssert.Contains(geklaert.GetProperty("hinweis").GetString(), "bleibt stehen");
        StringAssert.Contains(geklaert.GetProperty("hinweis").GetString(), "Buchungsliste");
    }

    // --- The lines at the Buchung -------------------------------------------------------------------------------------------

    private static JsonElement[] Bankzeilen(JsonElement buchung) => [.. buchung.GetProperty("bankzeilen").EnumerateArray()];

    private static async Task<JsonElement> ImJahrAsync(Books books, Guid id) =>
        (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen?jahr=2026")).GetProperty("buchungen").EnumerateArray().Single(buchung => Id(buchung) == id);

    [TestMethod]
    public async Task Buchung_ShowsTheLineThatPaidIt_InTheListAndAlone_AndNotOnceTakenBack()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0711", "2026-10-14", null, 280m);
        var ohne = await AusgabeAsync(books, "RE-2026-0712", "2026-10-15", null, 10m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -336m, AnElektro("RE-2026-0711"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        Assert.IsEmpty(Bankzeilen(await BuchungAsync(books, Id(buchung))), "Nothing assigned yet.");

        var zugeordnet = await ZuordnenOkAsync(books, zeile);
        var einzeln = Bankzeilen(await BuchungAsync(books, Id(buchung))).Single();
        var inListe = Bankzeilen(await ImJahrAsync(books, Id(buchung))).Single();

        Assert.AreEqual(Id(zeile), Id(einzeln));
        Assert.AreEqual(books.Konto, einzeln.GetProperty("bankkontoId").GetGuid());
        Assert.AreEqual("Firmenkonto", einzeln.GetProperty("bankkontoLabel").GetString(), "Named as the bank page names the account.");
        Assert.AreEqual("2026-10-20", einzeln.GetProperty("buchungsdatum").GetString());
        Assert.AreEqual(-336m, einzeln.GetProperty("betrag").GetDecimal(), "With the sign of the account.");
        Assert.AreEqual(zeile.GetProperty("text").GetString(), einzeln.GetProperty("text").GetString());
        Assert.AreEqual(zugeordnet.GetProperty("zuruecknehmbar").GetBoolean(), einzeln.GetProperty("zuruecknehmbar").GetBoolean(), "The rule of the bank page.");
        Assert.IsTrue(einzeln.GetProperty("zuruecknehmbar").GetBoolean());
        Assert.AreEqual(einzeln.ToString(), inListe.ToString(), "The year list shows the same as the single read.");
        Assert.IsEmpty(Bankzeilen(await ImJahrAsync(books, Id(ohne))));

        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zeile)}/klaerung?version={Version(zugeordnet)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.IsEmpty(Bankzeilen(await BuchungAsync(books, Id(buchung))), "Taken back: gone.");
        Assert.IsEmpty(Bankzeilen(await ImJahrAsync(books, Id(buchung))));
    }

    [TestMethod]
    public async Task Sammelzahlung_EachBuchungShowsTheLine_WithItsOwnPart()
    {
        using var books = await NewBooksAsync();
        var erste = await AusgabeAsync(books, "RE-2026-0721", "2026-10-01", null, 100m);
        var zweite = await AusgabeAsync(books, "RE-2026-0722", "2026-10-03", null, 50m);
        await ImportOkAsync(books, Datei(Zeile("10.10.2026", -180m, AnElektro("RE-2026-0721 RE-2026-0722"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        await ZuordnenOkAsync(books, zeile);

        var beiErster = Bankzeilen(await ImJahrAsync(books, Id(erste))).Single();
        var beiZweiter = Bankzeilen(await ImJahrAsync(books, Id(zweite))).Single();
        Assert.AreEqual((Id(zeile), -120m), (Id(beiErster), beiErster.GetProperty("betrag").GetDecimal()));
        Assert.AreEqual((Id(zeile), -60m), (Id(beiZweiter), beiZweiter.GetProperty("betrag").GetDecimal()));
    }

    [TestMethod]
    public async Task Teilzahlung_TheBuchungShowsBothLines_AndOnlyTheLastCanBeTakenBack()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0731", "2026-10-01", null, 400m);
        await ImportOkAsync(books, Datei(
            Zeile("05.10.2026", -100m, AnElektro("RE-2026-0731 Anzahlung")),
            Zeile("20.11.2026", -380m, AnElektro("RE-2026-0731 Rest"))));
        await ZuordnenOkAsync(books, await ZeileAsync(books, -100m, "2026-10-05"), new[] { new { buchungId = Id(buchung), betrag = -100m } });
        await ZuordnenOkAsync(books, await ZeileAsync(books, -380m, "2026-11-20"));

        var zeilen = Bankzeilen(await BuchungAsync(books, Id(buchung)));

        CollectionAssert.AreEqual(new[] { "2026-10-05", "2026-11-20" }, zeilen.Select(zeile => zeile.GetProperty("buchungsdatum").GetString()).ToArray(), "Oldest first.");
        CollectionAssert.AreEqual(new[] { -100m, -380m }, zeilen.Select(zeile => zeile.GetProperty("betrag").GetDecimal()).ToArray());
        CollectionAssert.AreEqual(new[] { false, true }, zeilen.Select(zeile => zeile.GetProperty("zuruecknehmbar").GetBoolean()).ToArray(), "The first part goes back only after the one that completed the payment.");
        CollectionAssert.AreEqual(zeilen.Select(zeile => zeile.ToString()).ToArray(), Bankzeilen(await ImJahrAsync(books, Id(buchung))).Select(zeile => zeile.ToString()).ToArray());
    }

    [TestMethod]
    public async Task Vorschlag_FromALine_ShowsItsLine_InTheEingangAndOnceConfirmed_TakenBackBoth()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("16.11.2026", -12.48m, AnElektro("Ersatzteil"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        var imEingang = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });
        var vorschlagId = imEingang.GetProperty("vorschlagBuchungId").GetGuid();

        var vorschlag = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{vorschlagId}")).GetProperty("buchung");
        var wartend = Bankzeilen(vorschlag).Single();
        await PostOkAsync(books.Client, $"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlagId, version = vorschlag.GetProperty("version").GetInt32() } } });
        var bestaetigt = Bankzeilen(await BuchungAsync(books, vorschlagId)).Single();

        Assert.AreEqual((Id(zeile), -12.48m, true), (Id(wartend), wartend.GetProperty("betrag").GetDecimal(), wartend.GetProperty("zuruecknehmbar").GetBoolean()), "Zurücknehmen rejects the waiting Vorschlag.");
        Assert.AreEqual((Id(zeile), true), (Id(bestaetigt), bestaetigt.GetProperty("zuruecknehmbar").GetBoolean()), "Once confirmed, taking back lets go of the line while the Buchung may change.");
    }

    // --- Belegnummern as the bank prints them -----------------------------------------------------------------------------

    private static async Task<JsonElement> EinnahmeAsync(Books books, string belegnummer, string belegdatum, string? zahlungsdatum, decimal betrag) =>
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", new Dictionary<string, object?>
        {
            ["art"] = "Einnahme",
            ["geschaeftspartnerId"] = books.Elektro,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = belegdatum,
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = "Bank",
            ["positionen"] = new[] { new { bezeichnung = "Gutschrift", kategorieId = books.Einnahme, steuerschluessel = "USt20", netto = betrag, umsatzsteuer = betrag * 0.2m, brutto = betrag * 1.2m } },
        });

    private static async Task<int> BuchungenZahlAsync(Books books)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return await context.Set<Buchung>().IgnoreQueryFilters().CountAsync(buchung => buchung.MandantId == books.MandantId);
    }

    private static string[] Begruendung(JsonElement vorschlag) =>
        [.. vorschlag.GetProperty("begruendung").EnumerateArray().Select(text => text.GetString()!)];

    private static async Task<JsonElement> ZuruecknehmenOkAsync(Books books, JsonElement zeile)
    {
        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zeile)}/klaerung?version={Version(zeile)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        return await zurueck.Content.ReadFromJsonAsync<JsonElement>();
    }

    [TestMethod]
    public async Task Zuordnen_BelegWithLeadingZerosBookedFirst_TheStatementProposesItOnce_AndPaysIt()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "0000482915", "2026-10-28", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("03.11.2026", -120m, AnElektro("VT-77: 482915 30.10.2026/"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var vorschlag = zeile.GetProperty("vorschlaege").EnumerateArray().Single();
        Assert.AreEqual(("Zuordnung", true), (vorschlag.GetProperty("art").GetString(), vorschlag.GetProperty("eindeutig").GetBoolean()));
        Assert.AreEqual(Id(buchung), vorschlag.GetProperty("posten")[0].GetProperty("buchungId").GetGuid());
        CollectionAssert.Contains(Begruendung(vorschlag), "Belegnummer 0000482915 steht im Text");

        await ZuordnenOkAsync(books, zeile);

        Assert.AreEqual("2026-11-03", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(1, await BuchungenZahlAsync(books), "Still the one Buchung.");
        Assert.IsEmpty(await ZeilenAsync(books, "Offen"));
    }

    // --- A Buchung paid on a day far from its line ---------------------------------------------------------------------------

    [TestMethod]
    public async Task Zuordnen_PaidFarAway_IsProposedWithBothDays_TheLinesDayIsTakenOver_AndZuruecknehmenRestoresIt()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0811", "2026-08-03", "2026-08-05", 100m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -120m, AnElektro("RE-2026-0811"))));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var vorschlag = zeile.GetProperty("vorschlaege")[0];
        Assert.AreEqual(Id(buchung), vorschlag.GetProperty("posten")[0].GetProperty("buchungId").GetGuid());
        Assert.IsFalse(vorschlag.GetProperty("eindeutig").GetBoolean(), "Never clear: the day of payment says otherwise.");
        Assert.IsTrue(Begruendung(vorschlag).Any(text => text.Contains("05.08.2026", StringComparison.Ordinal) && text.Contains("20.10.2026", StringComparison.Ordinal)));
        Assert.IsTrue(vorschlag.GetProperty("posten")[0].GetProperty("zahlungsdatumUebernehmbar").GetBoolean());

        var zugeordnet = await ZuordnenOkAsync(books, zeile, zahlungsdatumUebernehmen: true);
        Assert.IsTrue(zugeordnet.GetProperty("zuordnungen")[0].GetProperty("zahlungGesetzt").GetBoolean());
        Assert.AreEqual("2026-10-20", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());

        await ZuruecknehmenOkAsync(books, zugeordnet);
        Assert.AreEqual("2026-08-05", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString(), "The day before is back.");
    }

    [TestMethod]
    public async Task ClosedYear_PaidFarAway_KeepsItsDayOfPayment_AndTheLineSaysWhy()
    {
        using var books = await NewBooksAsync();
        var buchung = await AusgabeAsync(books, "RE-2026-0812", "2026-08-03", "2026-08-05", 100m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -120m, AnElektro("RE-2026-0812"))));
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var posten = zeile.GetProperty("vorschlaege")[0].GetProperty("posten")[0];
        Assert.IsFalse(posten.GetProperty("zahlungsdatumUebernehmbar").GetBoolean());
        StringAssert.Contains(posten.GetProperty("hinweis").GetString(), "2026 ist abgeschlossen");

        var zugeordnet = await ZuordnenOkAsync(books, zeile, zahlungsdatumUebernehmen: true);

        Assert.IsFalse(zugeordnet.GetProperty("zuordnungen")[0].GetProperty("zahlungGesetzt").GetBoolean());
        Assert.AreEqual("2026-08-05", (await BuchungAsync(books, Id(buchung))).GetProperty("zahlungsdatum").GetString());
        StringAssert.Contains(zugeordnet.GetProperty("hinweis").GetString(), "der Tag der Buchung bleibt");
        StringAssert.Contains(zugeordnet.GetProperty("hinweis").GetString(), "2026 ist abgeschlossen");
    }

    // --- A credit and its reversal on one line --------------------------------------------------------------------------------

    [TestMethod]
    public async Task Zuordnen_NetOfACreditAndAnAusgabe_IsOneCollectivePayment_PayingBoth()
    {
        using var books = await NewBooksAsync();
        var gutschrift = await EinnahmeAsync(books, "GS-2026-0901", "2026-10-05", null, 100m);
        var korrektur = await AusgabeAsync(books, "KO-2026-0901", "2026-10-06", null, 14.30m);
        await ImportOkAsync(books, Datei(Zeile("12.10.2026", 102.84m, $"Auftraggeber: Elektro Probe Verwendungszweck: Abrechnung Oktober IBAN Auftraggeber: {ElektroIban}")));
        var zeile = (await ZeilenAsync(books, "Offen")).Single();

        var saldo = zeile.GetProperty("vorschlaege").EnumerateArray().Single(vorschlag => vorschlag.GetProperty("art").GetString() == "Sammelzahlung");
        Assert.IsFalse(saldo.GetProperty("eindeutig").GetBoolean());
        var gruende = Begruendung(saldo);
        Assert.IsTrue(gruende.Any(text => text.StartsWith("GS-2026-0901: +120,00", StringComparison.Ordinal)), string.Join(" | ", gruende));
        Assert.IsTrue(gruende.Any(text => text.StartsWith("KO-2026-0901: −17,16", StringComparison.Ordinal)), string.Join(" | ", gruende));
        var posten = saldo.GetProperty("posten").EnumerateArray().Select(entry => new { buchungId = entry.GetProperty("buchungId").GetGuid(), betrag = entry.GetProperty("betrag").GetDecimal() }).ToArray();
        CollectionAssert.AreEquivalent(new[] { 120m, -17.16m }, posten.Select(entry => entry.betrag).ToArray());

        await ZuordnenOkAsync(books, zeile, posten);

        Assert.AreEqual("2026-10-12", (await BuchungAsync(books, Id(gutschrift))).GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual("2026-10-12", (await BuchungAsync(books, Id(korrektur))).GetProperty("zahlungsdatum").GetString());
        Assert.IsEmpty(await ZeilenAsync(books, "Offen"));
    }

    // --- A deleted Buchung frees the line ------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Delete_OfAReportedBuchung_MakesItsLineUngeklaert_AndItCanBeAssignedAnew()
    {
        // Arrange: paid from a line, its quarter reported.
        using var books = await NewBooksAsync();
        var doppelt = await AusgabeAsync(books, "RE-2026-0178", "2026-07-14", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("20.08.2026", -120m, AnElektro("RE-2026-0178"))));
        await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());
        await ReportAsync(books, 3);
        var gemeldet = await BuchungAsync(books, Id(doppelt));

        // Act
        using var geloescht = await books.Client.DeleteAsync($"{books.Path}/buchungen/{Id(doppelt)}?version={Version(gemeldet)}");

        // Assert: the line waits again, for the right Buchung.
        Assert.AreEqual(HttpStatusCode.OK, geloescht.StatusCode, await geloescht.Content.ReadAsStringAsync());
        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        Assert.AreEqual("Offen", zeile.GetProperty("stand").GetString());
        var richtig = await AusgabeAsync(books, "RE-2026-0179", "2026-07-14", null, 100m);
        zeile = (await ZeilenAsync(books, "Offen")).Single();
        await ZuordnenOkAsync(books, zeile, new[] { new { buchungId = Id(richtig), betrag = -120m } });
        Assert.AreEqual("2026-08-20", (await BuchungAsync(books, Id(richtig))).GetProperty("zahlungsdatum").GetString());
        Assert.IsFalse((await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3")).GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "Deleted and entered anew alike: the books give what was reported.");
    }

    // --- An existing Storno frees the line -----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Storno_OfTheOnlyAssignedBuchung_MakesTheLineUngeklaert_WithASentence_AndItCanBeAssignedAnew()
    {
        // Arrange: a Storno pair as the books made it before (docs/AENDERN-STATT-STORNO.md: existing pairs stay valid).
        using var books = await NewBooksAsync();
        var doppelt = await AusgabeAsync(books, "RE-2026-0951", "2026-10-14", null, 100m);
        await ImportOkAsync(books, Datei(Zeile("20.10.2026", -120m, AnElektro("RE-2026-0951"))));
        await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());

        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, Id(doppelt), new DateOnly(2026, 11, 2), "Doppelt erfasst");

        var zeile = (await ZeilenAsync(books, "Offen")).Single();
        Assert.AreEqual("Offen", zeile.GetProperty("stand").GetString());
        Assert.IsFalse(zeile.GetProperty("zuruecknehmbar").GetBoolean());
        StringAssert.Contains(zeile.GetProperty("hinweis").GetString(), "Die zugeordnete Buchung RE-2026-0951 wurde storniert");
        Assert.IsEmpty(Bankzeilen(await BuchungAsync(books, Id(doppelt))), "The cancelled Buchung no longer shows the line.");
        Assert.IsFalse(
            zeile.GetProperty("vorschlaege").EnumerateArray().SelectMany(vorschlag => vorschlag.GetProperty("posten").EnumerateArray()).Any(posten => posten.GetProperty("buchungId").GetGuid() == Id(doppelt)),
            "The cancelled Buchung is no candidate.");

        var richtig = await AusgabeAsync(books, "RE-2026-0952", "2026-10-14", null, 100m);
        zeile = (await ZeilenAsync(books, "Offen")).Single();
        await ZuordnenOkAsync(books, zeile, new[] { new { buchungId = Id(richtig), betrag = -120m } });
        Assert.AreEqual("2026-10-20", (await BuchungAsync(books, Id(richtig))).GetProperty("zahlungsdatum").GetString());
        Assert.IsEmpty(await ZeilenAsync(books, "Offen"));
    }

    [TestMethod]
    public async Task Storno_OfOneOfTwoAssignedBuchungen_LeavesTheLineAssigned_AndSaysSo()
    {
        using var books = await NewBooksAsync();
        var erste = await AusgabeAsync(books, "RE-2026-0953", "2026-10-01", null, 100m);
        await AusgabeAsync(books, "RE-2026-0954", "2026-10-03", null, 50m);
        await ImportOkAsync(books, Datei(Zeile("10.10.2026", -180m, AnElektro("RE-2026-0953 RE-2026-0954"))));
        await ZuordnenOkAsync(books, (await ZeilenAsync(books, "Offen")).Single());

        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, Id(erste), new DateOnly(2026, 11, 2), "Falsch erfasst");

        var zeile = (await ZeilenAsync(books)).Single();
        Assert.AreEqual("Zugeordnet", zeile.GetProperty("stand").GetString());
        Assert.IsTrue(zeile.GetProperty("zuruecknehmbar").GetBoolean());
        StringAssert.Contains(zeile.GetProperty("hinweis").GetString(), "RE-2026-0953 wurde storniert; die Zeile bleibt zugeordnet");
    }

    // --- Taking back a line confirmed in the Eingang --------------------------------------------------------------------------

    [TestMethod]
    public async Task Zuruecknehmen_LineConfirmedInTheEingang_LetsGoOfTheLine_TheBuchungStaysPaid()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("16.11.2026", -12.48m, AnElektro("Ersatzteil"))));
        var offen = (await ZeilenAsync(books, "Offen")).Single();
        var imEingang = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(offen)}/vorschlag", new { version = Version(offen) });
        var vorschlagId = imEingang.GetProperty("vorschlagBuchungId").GetGuid();
        var vorschlag = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{vorschlagId}")).GetProperty("buchung");
        await PostOkAsync(books.Client, $"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlagId, version = vorschlag.GetProperty("version").GetInt32() } } });

        var bestaetigt = (await ZeilenAsync(books)).Single();
        Assert.AreEqual("Zugeordnet", bestaetigt.GetProperty("stand").GetString());
        Assert.IsTrue(bestaetigt.GetProperty("zuruecknehmbar").GetBoolean());
        StringAssert.Contains(bestaetigt.GetProperty("hinweis").GetString(), "Zurücknehmen löst nur die Zuordnung");

        var zurueck = await ZuruecknehmenOkAsync(books, bestaetigt);

        Assert.AreEqual("Offen", zurueck.GetProperty("stand").GetString());
        var buchung = await BuchungAsync(books, vorschlagId);
        Assert.AreEqual(("2026-11-16", "Bank"), (buchung.GetProperty("zahlungsdatum").GetString(), buchung.GetProperty("zahlungsweg").GetString()), "Paid, as entered.");
        Assert.IsEmpty(Bankzeilen(buchung));
    }

    // --- Everyday lines of the bank ------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task NeueBuchung_ForTheFeeOfTheAccount_TakesTheOneKategorieForFees_InterestIsLeftToThePerson()
    {
        using var books = await NewBooksAsync();
        await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Bankspesen", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "VersicherungenGebuehrenZinsen" } } });
        await ImportOkAsync(books, Datei(Zeile("30.11.2026", -7.90m, "Zahlungsreferenz: Kontoführung November 2026"), Zeile("30.11.2026", 0.42m, "Zahlungsreferenz: Habenzinsen")));

        var spesen = (await ZeileAsync(books, -7.90m, "2026-11-30")).GetProperty("vorschlaege")[0];
        var zinsen = (await ZeileAsync(books, 0.42m, "2026-11-30")).GetProperty("vorschlaege")[0];

        Assert.AreEqual("NeueBuchung", spesen.GetProperty("art").GetString());
        CollectionAssert.Contains(Begruendung(spesen), "Kontoführung oder Spesen der Bank");
        Assert.AreEqual("Bankspesen", spesen.GetProperty("neueBuchung").GetProperty("kategorieName").GetString());
        CollectionAssert.Contains(Begruendung(zinsen), "Habenzinsen der Bank");
        Assert.AreEqual(JsonValueKind.Null, zinsen.GetProperty("neueBuchung").GetProperty("kategorieName").ValueKind);
    }

    [TestMethod]
    public async Task NeueBuchung_TakesThePaymentReferenceAsBelegnummer_NeverThePayersOwnReference()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(
            Zeile("30.10.2026", 143.20m, "Auftraggeber: Stromabnehmer Muster AG Verwendungszweck: 7410: 5520817 30.10.2026/ IBAN Auftraggeber: AT320000000000000815 BIC Auftraggeber: BSPLATW1XXX Auftraggeberreferenz: 77003000112233"),
            Zeile("02.11.2026", -48.00m, "Zahlungsempfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: NB-2026-311 IBAN Zahlungsempfänger: DE89370400440532013000 BIC Zahlungsempfänger: BSPLDEF1XXX Auftraggeberreferenz: 88004000998877")));

        var gutschrift = NeueBuchung(await ZeileAsync(books, 143.20m, "2026-10-30"));
        var lastschrift = NeueBuchung(await ZeileAsync(books, -48.00m, "2026-11-02"));

        Assert.AreEqual("Bank 30.10.2026", gutschrift.GetProperty("eingabe").GetProperty("belegnummer").GetString(), "The payer's reference is not the number of a Beleg; without a payment reference the Buchung says it comes from the bank.");
        Assert.AreEqual("NB-2026-311", lastschrift.GetProperty("eingabe").GetProperty("belegnummer").GetString());

        static JsonElement NeueBuchung(JsonElement zeile) =>
            zeile.GetProperty("vorschlaege").EnumerateArray().Single(vorschlag => vorschlag.GetProperty("art").GetString() == "NeueBuchung").GetProperty("neueBuchung");
    }

    // --- Mandantentrennung --------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Vorschlaege_NeverNameABuchungOfAnotherMandant()
    {
        using var eigene = await NewBooksAsync();
        using var andere = await NewBooksAsync();
        var fremd = await AusgabeAsync(andere, "0000482961", "2026-10-14", null, 100m);
        var fremdBezahlt = await AusgabeAsync(andere, "RE-2026-0962", "2026-08-03", "2026-08-05", 100m);
        await ImportOkAsync(eigene, Datei(Zeile("20.10.2026", -120m, AnElektro("482961 RE-2026-0962"))));

        var zeile = (await ZeilenAsync(eigene, "Offen")).Single();

        var genannt = zeile.GetProperty("vorschlaege").EnumerateArray()
            .SelectMany(vorschlag => vorschlag.GetProperty("posten").EnumerateArray())
            .Select(posten => posten.GetProperty("buchungId").GetGuid())
            .ToArray();
        CollectionAssert.DoesNotContain(genannt, Id(fremd));
        CollectionAssert.DoesNotContain(genannt, Id(fremdBezahlt));
        Assert.IsFalse(zeile.GetProperty("vorschlaege").EnumerateArray().Any(vorschlag => vorschlag.GetProperty("art").GetString() is "Zuordnung" or "Sammelzahlung"));
    }

    [TestMethod]
    public async Task Buchung_NeverShowsALineOfAnotherMandant()
    {
        using var eigene = await NewBooksAsync();
        using var andere = await NewBooksAsync();
        var buchung = await AusgabeAsync(eigene, "RE-2026-0741", "2026-10-14", null, 280m);
        await ImportOkAsync(andere, Datei(Zeile("20.10.2026", -336m, AnElektro("RE-2026-0741"))));
        var fremdeZeile = (await ZeilenAsync(andere)).Single();

        // An assignment in the other Mandant naming this Buchung, as no step of the application would ever store it.
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            context.Add(Domain.Bank.Bankzuordnung.Create(Guid.CreateVersion7(), andere.MandantId, Id(fremdeZeile), Id(buchung), null, -336m, false, null, null, new Confirmation(andere.User.Id, DateTimeOffset.UtcNow)));
            await context.SaveChangesAsync();
        }

        Assert.IsEmpty(Bankzeilen(await BuchungAsync(eigene, Id(buchung))));
        Assert.IsEmpty(Bankzeilen(await ImJahrAsync(eigene, Id(buchung))));
    }

    // --- Access -----------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task EveryRoute_ForAPersonWithoutTheMandant_AnswersNotFound()
    {
        using var books = await NewBooksAsync();
        await ImportOkAsync(books, Datei(Zeile("03.10.2026", -1m, AnElektro("A"))));
        var zeile = (await ZeilenAsync(books)).Single();
        var (fremd, _) = await s_factory.SignInNewUserAsync();
        using (fremd)
        {
            var bank = books.Bank;
            var konto = $"{bank}/konten/{books.Konto}";
            var bewegung = $"{bank}/zeilen/{Id(zeile)}";
            HttpRequestMessage[] anfragen =
            [
                new(HttpMethod.Get, bank),
                new(HttpMethod.Post, $"{konto}/vorschau") { Content = new MultipartFormDataContent { { new ByteArrayContent(Datei(Zeile("05.10.2026", -1m, "x"))), "file", "a.csv" } } },
                new(HttpMethod.Post, $"{konto}/importe") { Content = new MultipartFormDataContent { { new ByteArrayContent(Datei(Zeile("05.10.2026", -1m, "x"))), "file", "a.csv" } } },
                new(HttpMethod.Get, $"{konto}/zeilen"),
                new(HttpMethod.Get, $"{konto}/offene-posten"),
                new(HttpMethod.Get, bewegung),
                new(HttpMethod.Post, $"{bewegung}/suche") { Content = JsonContent.Create(new { suche = "Elektro" }) },
                new(HttpMethod.Post, $"{bank}/zuordnungen") { Content = JsonContent.Create(new { zuordnungen = new[] { new { bewegungId = Id(zeile), version = Version(zeile) } } }) },
                new(HttpMethod.Post, $"{bewegung}/vorschlag") { Content = JsonContent.Create(new { version = Version(zeile) }) },
                new(HttpMethod.Post, $"{bewegung}/buchung") { Content = JsonContent.Create(new { version = Version(zeile) }) },
                new(HttpMethod.Post, $"{bewegung}/kein-geschaeftsfall") { Content = JsonContent.Create(new { version = Version(zeile), grund = "Privat" }) },
                new(HttpMethod.Post, $"{bewegung}/rueckbuchung") { Content = JsonContent.Create(new { version = Version(zeile), gegenzeileId = Id(zeile) }) },
                new(HttpMethod.Delete, $"{bewegung}/klaerung?version={Version(zeile)}"),
                new(HttpMethod.Get, $"{bank}/regeln"),
                new(HttpMethod.Delete, $"{bank}/regeln/{Guid.NewGuid()}?version=1"),
            ];
            foreach (var anfrage in anfragen)
            {
                using (anfrage)
                {
                    using var antwort = await fremd.SendAsync(anfrage);
                    Assert.AreEqual(HttpStatusCode.NotFound, antwort.StatusCode, $"{anfrage.Method} {anfrage.RequestUri}");
                }
            }
        }

        Assert.AreEqual("Offen", (await ZeilenAsync(books)).Single().GetProperty("stand").GetString(), "Nothing changed.");
    }

    [TestMethod]
    public async Task Lines_OfAnotherMandant_AreNotFoundInTheOwn()
    {
        using var eigene = await NewBooksAsync();
        using var andere = await NewBooksAsync();
        await ImportOkAsync(andere, Datei(Zeile("03.10.2026", -1m, AnElektro("A"))));
        var fremdeZeile = (await ZeilenAsync(andere)).Single();

        using var get = await eigene.Client.GetAsync($"{eigene.Bank}/zeilen/{Id(fremdeZeile)}");
        Assert.AreEqual(HttpStatusCode.NotFound, get.StatusCode);
        using var liste = await eigene.Client.GetAsync($"{eigene.Bank}/konten/{andere.Konto}/zeilen");
        Assert.AreEqual(HttpStatusCode.NotFound, liste.StatusCode);
        using var zuordnen = await eigene.Client.PostAsJsonAsync($"{eigene.Bank}/zuordnungen", new { zuordnungen = new[] { new { bewegungId = Id(fremdeZeile), version = Version(fremdeZeile) } } });
        Assert.AreEqual(HttpStatusCode.NotFound, zuordnen.StatusCode);
    }
}
