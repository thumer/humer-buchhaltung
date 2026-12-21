using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The same business case booked twice (docs/DOPPELTE.md) through the API: the stop when the second one is entered, the
/// matches between Belege and Buchungen, the possible duplicates of a year, merging two Buchungen into one and „ist nicht
/// doppelt“ – and who may do it. A bill of a network operator, booked from the bank line first and from its document later.
/// Every name, IBAN, number and amount is invented.
/// </summary>
[TestClass]
public sealed class DoppelteTests
{
    private const string NetzIban = "AT680000000000007733";

    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");
    private static ApiFactory s_factory = null!;
    private static int s_zeitstempel;

    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Konto, Guid Netz, Guid Ausgabe) : IDisposable
    {
        public string Bank => $"{Path}/bank";

        public string Buchungen => $"{Path}/buchungen";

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

    private static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        await PostOkAsync(client, $"{path}/steuerprofile", new
        {
            validFrom = "2012-04-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            verzichtAufKleinunternehmerbefreiung = true,
            uvaZeitraum = "Quartal",
            versteuerungsart = "Istbesteuerung",
        });
        var ausgabe = await PostOkAsync(client, $"{path}/kategorien", new { name = "Netzkosten", kind = "Ausgabe", isActive = true });
        var netz = await PostOkAsync(client, $"{path}/geschaeftspartner", new { name = "Netzbetreiber Beispiel GmbH", isSupplier = true, ibans = new[] { NetzIban }, defaultKategorieId = Id(ausgabe), defaultSteuerschluessel = "VSt20" });
        var konto = await PostOkAsync(client, $"{path}/bankkonten", new { label = "Firmenkonto", iban = "AT61 1904 3002 3457 3201", isActive = true });
        return new Books(client, user, mandantId, path, Id(konto), Id(netz), Id(ausgabe));
    }

    // --- Helpers --------------------------------------------------------------------------------------------------------------

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static int Version(JsonElement element) => element.GetProperty("version").GetInt32();

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string AnNetz(string referenz) =>
        $"Online Banking vom 12.10 um 06:00 Empfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: {referenz} IBAN Empfänger: {NetzIban} BIC Empfänger: BSPLATW1XXX";

    private static async Task<JsonElement> ImportAsync(Books books, string tag, decimal betrag, string text)
    {
        var zeile = $"{tag};\"{text}\";{tag};{betrag.ToString("0.00", Austrian)};EUR;{tag} 06:00:00:{Interlocked.Increment(ref s_zeitstempel) % 1000:D3}";
        byte[] datei = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(zeile + "\n")];
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(new { pruefsumme = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(datei)), fraglichUebernehmen = Array.Empty<string>() })), "bestaetigung");
        var file = new ByteArrayContent(datei);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", "auszug.csv");
        using var response = await books.Client.PostAsync($"{books.Bank}/konten/{books.Konto}/importe", form);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await ZeilenAsync(books)).Single(entry => entry.GetProperty("buchungsdatum").GetString() == DateOnly.ParseExact(tag, "dd.MM.yyyy", CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) && entry.GetProperty("betrag").GetDecimal() == betrag);
    }

    private static async Task<JsonElement[]> ZeilenAsync(Books books, string filter = "Alle") =>
        [.. (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Bank}/konten/{books.Konto}/zeilen?filter={filter}")).GetProperty("zeilen").EnumerateArray()];

    private static object Buchung(Books books, string belegnummer, string belegdatum, string? zahlungsdatum, decimal netto = 108.25m, Guid[]? belegIds = null, bool trotzdem = false, string zahlungsweg = "Bank") =>
        new Dictionary<string, object?>
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = books.Netz,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = belegdatum,
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = zahlungsweg,
            ["belegIds"] = belegIds,
            ["trotzdemSpeichern"] = trotzdem,
            ["positionen"] = new[] { new { bezeichnung = "Netzentgelt", kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto, umsatzsteuer = decimal.Round(netto * 0.2m, 2), brutto = netto + decimal.Round(netto * 0.2m, 2) } },
        };

    /// <summary>The Buchung entered for a bank line on the bank page: paid on the day of the line, another number.</summary>
    private static async Task<JsonElement> AusBankzeileAsync(Books books, JsonElement zeile, string belegnummer = "Lastschrift Oktober", decimal netto = 108.25m)
    {
        var tag = zeile.GetProperty("buchungsdatum").GetString()!;
        await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/buchung", new { version = Version(zeile), buchung = Buchung(books, belegnummer, tag, null, netto) });
        return (await JahrAsync(books)).Single(buchung => buchung.GetProperty("belegnummer").GetString() == belegnummer);
    }

    private static async Task<Guid> BelegAsync(Books books, string marker)
    {
        using var upload = await BelegeTests.UploadAsync(books.Client, books.Path, TestFiles.Pdf(marker), "Rechnung-Netz.pdf");
        Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode, await upload.Content.ReadAsStringAsync());
        return (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;
    }

    /// <summary>The bill booked in the Belegprüfung with its Beleg: the number with leading zeros, not paid yet.</summary>
    private static async Task<JsonElement> DokumentAsync(Books books, bool trotzdem = true, string? zahlungsdatum = null, decimal netto = 108.25m, string belegnummer = "0000482915") =>
        await PostOkAsync(books.Client, books.Buchungen, Buchung(books, belegnummer, "2026-10-02", zahlungsdatum, netto, [await BelegAsync(books, belegnummer + Guid.NewGuid())], trotzdem));

    private static async Task<JsonElement[]> JahrAsync(Books books) =>
        [.. (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}?jahr=2026")).GetProperty("buchungen").EnumerateArray()];

    private static async Task<JsonElement> DoppelteAsync(Books books) =>
        await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/moegliche-doppelte?jahr=2026");

    private static async Task<JsonElement> BuchungLesenAsync(Books books, Guid id) =>
        await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

    private static Task<HttpResponseMessage> ZusammenfuehrenAsync(Books books, JsonElement bleibt, JsonElement entfaellt) =>
        books.Client.PostAsJsonAsync($"{books.Buchungen}/{Id(bleibt)}/zusammenfuehren", new { andereBuchungId = Id(entfaellt), version = Version(bleibt), andereVersion = Version(entfaellt) });

    private static string[] Gruende(JsonElement treffer) => [.. treffer.GetProperty("gruende").EnumerateArray().Select(grund => grund.GetProperty("grund").GetString()!)];

    // --- Stop -----------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task BankFirst_TheBelegBookedAfterwards_IsStoppedWithTheBankBuchung_AndIsLaidToItInstead()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("Oktober"));
        var bank = await AusBankzeileAsync(books, zeile);
        var beleg = await BelegAsync(books, "Netz-482915");

        using var gestoppt = await books.Client.PostAsJsonAsync(books.Buchungen, Buchung(books, "0000482915", "2026-10-02", null, belegIds: [beleg]));
        var problem = await ProblemAsync(gestoppt);
        using var gelegt = await books.Client.PutAsJsonAsync($"{books.Path}/belege/{beleg}/buchung", new { buchungId = Id(bank) });
        var danach = await JahrAsync(books);

        Assert.AreEqual("Wahrscheinlich schon gebucht", problem.GetProperty("title").GetString());
        var doppelt = problem.GetProperty("doppelte")[0];
        Assert.AreEqual(Id(bank), doppelt.GetProperty("buchung").GetProperty("id").GetGuid());
        Assert.AreEqual(Id(bank), problem.GetProperty("bestehendeBuchung").GetProperty("id").GetGuid());
        Assert.AreEqual("Wahrscheinlich", doppelt.GetProperty("staerke").GetString());
        CollectionAssert.IsSubsetOf(new[] { "GleicherBetrag", "GleicherPartner", "ZahlungKurzDanach", "ErgaenzenSich" }, Gruende(doppelt));
        Assert.IsTrue(doppelt.GetProperty("buchung").GetProperty("hatBankzeile").GetBoolean());
        Assert.IsFalse(doppelt.GetProperty("buchung").GetProperty("hatBeleg").GetBoolean());
        Assert.AreEqual(-129.90m, doppelt.GetProperty("buchung").GetProperty("bankzeilen")[0].GetProperty("betrag").GetDecimal());
        Assert.IsTrue(problem.GetProperty("errors").TryGetProperty("trotzdemSpeichern", out _), "The page offers „Trotzdem speichern“.");
        StringAssert.Contains(problem.GetProperty("detail").GetString(), "Netzbetreiber Beispiel GmbH");

        Assert.AreEqual(HttpStatusCode.OK, gelegt.StatusCode, await gelegt.Content.ReadAsStringAsync());
        var einzige = danach.Single();
        CollectionAssert.AreEqual(new[] { beleg }, einzige.GetProperty("belegIds").EnumerateArray().Select(id => id.GetGuid()).ToArray());
        Assert.AreEqual(1, einzige.GetProperty("bankzeilen").GetArrayLength());
    }

    [TestMethod]
    public async Task MonthlyFee_TheSameAmountNextMonthWithAnotherNumber_IsNotStopped()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Buchungen, Buchung(books, "NB-2026-09", "2026-09-01", "2026-09-05"));

        using var oktober = await books.Client.PostAsJsonAsync(books.Buchungen, Buchung(books, "NB-2026-10", "2026-10-01", "2026-10-05"));

        Assert.AreEqual(HttpStatusCode.OK, oktober.StatusCode, await oktober.Content.ReadAsStringAsync());
        Assert.AreEqual(0, (await DoppelteAsync(books)).GetProperty("paare").GetArrayLength());
    }

    [TestMethod]
    public async Task BankVorschlag_ConfirmedWhileTheDocumentIsBooked_IsStopped_AndMergedTheLineStaysClearedAndCanBeTakenBack()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("RE 482915"));
        var imEingang = await PostOkAsync(books.Client, $"{books.Bank}/zeilen/{Id(zeile)}/vorschlag", new { version = Version(zeile) });
        var dokument = await DokumentAsync(books, trotzdem: false); // a Vorschlag waiting in the Eingang stops nothing
        var vorschlagId = imEingang.GetProperty("vorschlagBuchungId").GetGuid();
        var vorschlag = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege/{vorschlagId}")).GetProperty("buchung");

        var geprueft = Buchung(books, "Lastschrift 12.10.", "2026-10-12", "2026-10-12");

        using var gestoppt = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlagId, version = Version(vorschlag), buchung = geprueft, trotzdemSpeichern = false } } });
        var problem = await ProblemAsync(gestoppt);
        var bestaetigt = (await PostOkAsync(books.Client, $"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlagId, version = Version(vorschlag), buchung = geprueft, trotzdemSpeichern = true } } }))[0];
        var bank = await BuchungLesenAsync(books, vorschlagId);
        dokument = await BuchungLesenAsync(books, Id(dokument));

        Assert.AreEqual(Id(dokument), problem.GetProperty("doppelte")[0].GetProperty("buchung").GetProperty("id").GetGuid());
        Assert.AreEqual("Sicher", problem.GetProperty("doppelte")[0].GetProperty("staerke").GetString());
        CollectionAssert.Contains(Gruende(problem.GetProperty("doppelte")[0]), "BelegnummerInBankzeile");
        Assert.AreEqual("Geprueft", bestaetigt.GetProperty("status").GetString());
        Assert.AreEqual(1, bank.GetProperty("bankzeilen").GetArrayLength(), "The confirmed Vorschlag shows the line it was made from.");

        var zusammen = await PostOkAsync(books.Client, $"{books.Buchungen}/{Id(dokument)}/zusammenfuehren", new { andereBuchungId = Id(bank), version = Version(dokument), andereVersion = Version(bank) });
        var geklaert = (await ZeilenAsync(books)).Single();
        var buchung = zusammen.GetProperty("buchung");

        Assert.AreEqual("2026-10-12", buchung.GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(1, buchung.GetProperty("bankzeilen").GetArrayLength(), "The line the Vorschlag was made from moves once, not as assignment and as Vorschlag.");
        Assert.AreEqual(1, geklaert.GetProperty("zuordnungen").GetArrayLength(), "The line pays the staying Buchung once.");
        Assert.AreEqual(Id(dokument), geklaert.GetProperty("zuordnungen")[0].GetProperty("buchungId").GetGuid());
        Assert.AreEqual(Id(zeile), Id(buchung.GetProperty("bankzeilen")[0]));
        Assert.IsTrue(buchung.GetProperty("bankzeilen")[0].GetProperty("zuruecknehmbar").GetBoolean(), "The line can be taken back like any assigned one.");
        Assert.AreEqual("Zugeordnet", geklaert.GetProperty("stand").GetString());
        Assert.AreEqual(0, (await ZeilenAsync(books, "Offen")).Length, "The line stays cleared.");

        using var zurueck = await books.Client.DeleteAsync($"{books.Bank}/zeilen/{Id(zeile)}/klaerung?version={Version(geklaert)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        var nachRuecknahme = await BuchungLesenAsync(books, Id(dokument));
        Assert.AreEqual(JsonValueKind.Null, nachRuecknahme.GetProperty("zahlungsdatum").ValueKind, "Taking the line back takes back the payment it brought.");
        Assert.AreEqual(1, (await ZeilenAsync(books, "Offen")).Length);
    }

    // --- Matches --------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task PassendeBuchungen_AndPassendeBelege_FindEachOtherByWhatTheRecognitionRead()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("RE 482915"));
        var bank = await AusBankzeileAsync(books, zeile);
        await PostOkAsync(books.Client, books.Buchungen, Buchung(books, "NB-2026-07", "2026-07-01", "2026-07-05"));
        var beleg = await BelegAsync(books, "Netz-erkannt");
        var nieGelesen = await BelegAsync(books, "Netz-nie-gelesen");
        await ErkanntAsync(books, beleg, "0000482915", new DateOnly(2026, 10, 2), 108.25m);

        var buchungen = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/belege/{beleg}/passende-buchungen");
        var leer = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/belege/{nieGelesen}/passende-buchungen");
        var belege = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Buchungen}/{Id(bank)}/passende-belege");
        using var unbekannt = await books.Client.GetAsync($"{books.Path}/belege/{Guid.NewGuid()}/passende-buchungen");

        Assert.AreEqual(Id(bank), buchungen![0].GetProperty("buchung").GetProperty("id").GetGuid(), "The Buchung without Beleg first.");
        Assert.AreEqual("Sicher", buchungen[0].GetProperty("staerke").GetString());
        Assert.IsTrue(buchungen.All(treffer => treffer.GetProperty("buchung").GetProperty("belegnummer").GetString() != "NB-2026-07" || treffer.GetProperty("staerke").GetString() == "Moeglich"));
        Assert.IsEmpty(leer!, "A Beleg never read says nothing.");
        Assert.AreEqual(beleg, belege!.Single().GetProperty("beleg").GetProperty("id").GetGuid());
        Assert.AreEqual(HttpStatusCode.NotFound, unbekannt.StatusCode);
    }

    /// <summary>A recognition of the Beleg as the Belegerkennung keeps it: the Buchung it prepared, as JSON.</summary>
    private static async Task ErkanntAsync(Books books, Guid belegId, string belegnummer, DateOnly belegdatum, decimal netto)
    {
        var vorbereitung = new BelegErkennungVorbereitung(
            new BuchungData(BuchungArt.Ausgabe, books.Netz, belegnummer, belegdatum, null, null, null, null, null, [new BuchungPositionData("Netzentgelt", books.Ausgabe, "VSt20", netto, decimal.Round(netto * 0.2m, 2), netto + decimal.Round(netto * 0.2m, 2), null)]),
            [],
            [],
            [],
            []);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var erkennung = BelegErkennung.Create(Guid.CreateVersion7(), books.MandantId, belegId);
        erkennung.Record(DateTimeOffset.UtcNow, "Test", 1, null, JsonSerializer.Serialize(vorbereitung, BelegerkennungService.Json));
        context.Add(erkennung);
        await context.SaveChangesAsync();
    }

    // --- The list and merging -------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task BothBooked_AreListedPreviewedAndMerged_IntoOneWithTheBelegOfOneAndTheLineAndPaymentOfTheOther()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("RE 482915"));
        var bank = await AusBankzeileAsync(books, zeile);
        var dokument = await DokumentAsync(books);

        var liste = await DoppelteAsync(books);
        var start = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        var vorschau = await PostOkAsync(books.Client, $"{books.Buchungen}/{Id(dokument)}/zusammenfuehren/vorschau", new { andereBuchungId = Id(bank) });
        var unveraendert = await JahrAsync(books);

        var paar = liste.GetProperty("paare").EnumerateArray().Single();
        Assert.AreEqual(Id(dokument), Id(paar.GetProperty("bleibt")), "The one with the Beleg stays.");
        Assert.AreEqual(Id(bank), Id(paar.GetProperty("entfaellt")));
        Assert.AreEqual("Sicher", paar.GetProperty("staerke").GetString());
        Assert.AreEqual("Uebernommen", paar.GetProperty("folgen").GetProperty("zahlung").GetString());
        Assert.AreEqual("2026-10-12", paar.GetProperty("folgen").GetProperty("zahlungsdatum").GetString());
        StringAssert.Contains(paar.GetProperty("folgen").GetProperty("satz").GetString(), "12.10.2026");
        Assert.AreEqual(JsonValueKind.Null, paar.GetProperty("nichtMoeglich").ValueKind);
        Assert.AreEqual(1, start.GetProperty("moeglicheDoppelte").GetInt32());
        Assert.AreEqual("2026-10-12", vorschau.GetProperty("ergebnis").GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(1, vorschau.GetProperty("ergebnis").GetProperty("belegIds").GetArrayLength());
        Assert.AreEqual(1, vorschau.GetProperty("ergebnis").GetProperty("bankzeilen").GetArrayLength());
        Assert.HasCount(2, unveraendert, "The preview changes nothing.");

        // Read anew: the preview left no trace, the versions are those of the list.
        using var zusammen = await ZusammenfuehrenAsync(books, paar.GetProperty("bleibt"), paar.GetProperty("entfaellt"));
        Assert.AreEqual(HttpStatusCode.OK, zusammen.StatusCode, await zusammen.Content.ReadAsStringAsync());
        var ergebnis = await zusammen.Content.ReadFromJsonAsync<JsonElement>();
        var buchung = ergebnis.GetProperty("buchung");
        var jahr = await JahrAsync(books);
        var zeilen = await ZeilenAsync(books);
        using var nochmal = await ZusammenfuehrenAsync(books, paar.GetProperty("bleibt"), paar.GetProperty("entfaellt"));

        Assert.AreEqual(Id(dokument), Id(buchung));
        Assert.AreEqual(Id(bank), Id(ergebnis.GetProperty("entfallen")));
        Assert.AreEqual(dokument.GetProperty("belegIds")[0].GetGuid(), buchung.GetProperty("belegIds")[0].GetGuid());
        Assert.AreEqual("2026-10-12", buchung.GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual("0000482915", buchung.GetProperty("belegnummer").GetString(), "It keeps its own content.");
        Assert.AreEqual(Id(zeile), Id(buchung.GetProperty("bankzeilen")[0]));
        Assert.IsTrue(buchung.GetProperty("bankzeilen")[0].GetProperty("zuruecknehmbar").GetBoolean());
        Assert.AreEqual(Id(dokument), Id(jahr.Single()), "One Buchung, nothing cancelled.");
        Assert.AreEqual("Zugeordnet", zeilen.Single().GetProperty("stand").GetString());
        Assert.AreEqual(HttpStatusCode.NotFound, nochmal.StatusCode, "The other one is gone.");
        Assert.AreEqual(0, (await DoppelteAsync(books)).GetProperty("paare").GetArrayLength());
        Assert.IsFalse((await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026")).TryGetProperty("moeglicheDoppelte", out var anzahl) && anzahl.ValueKind == JsonValueKind.Number);

        // The change log shows the whole step: the Buchung deleted, the Beleg kept, the assignment moved.
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var eintraege = await context.AuditEntries.Where(entry => entry.MandantId == books.MandantId).ToListAsync();
        Assert.IsTrue(eintraege.Any(entry => entry.EntityId == Id(bank).ToString() && entry.Action == AuditAction.Deleted));
        Assert.IsTrue(eintraege.Any(entry => entry.EntityType == nameof(Bankzuordnung) && entry.Action == AuditAction.Deleted));
        Assert.AreEqual(2, eintraege.Count(entry => entry.EntityType == nameof(Bankzuordnung) && entry.Action == AuditAction.Created));
        Assert.IsTrue(eintraege.Any(entry => entry.EntityId == Id(dokument).ToString() && entry.Action == AuditAction.Changed));
    }

    [TestMethod]
    public async Task BothPaid_CountOnce_WithTheDayOfTheBankLine()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("RE 482915"));
        var bank = await AusBankzeileAsync(books, zeile);
        var dokument = await DokumentAsync(books, zahlungsdatum: "2026-10-09");
        var vorher = (await JahrAsync(books)).Sum(buchung => buchung.GetProperty("positionen").EnumerateArray().Sum(position => position.GetProperty("brutto").GetDecimal()));

        var paar = (await DoppelteAsync(books)).GetProperty("paare")[0];
        var zusammen = await PostOkAsync(books.Client, $"{books.Buchungen}/{Id(paar.GetProperty("bleibt"))}/zusammenfuehren", new { andereBuchungId = Id(paar.GetProperty("entfaellt")), version = Version(paar.GetProperty("bleibt")), andereVersion = Version(paar.GetProperty("entfaellt")) });
        var nachher = (await JahrAsync(books)).Sum(buchung => buchung.GetProperty("positionen").EnumerateArray().Sum(position => position.GetProperty("brutto").GetDecimal()));

        Assert.AreEqual(Id(dokument), Id(paar.GetProperty("bleibt")));
        Assert.AreEqual(Id(bank), Id(paar.GetProperty("entfaellt")));
        Assert.AreEqual(259.80m, vorher, "Twice before.");
        Assert.AreEqual(129.90m, nachher, "Once afterwards.");
        Assert.AreEqual("2026-10-12", zusammen.GetProperty("buchung").GetProperty("zahlungsdatum").GetString(), "The payment backed by the bank line counts.");
        StringAssert.Contains(zusammen.GetProperty("folgen").GetProperty("satz").GetString(), "12.10.2026");
    }

    // --- Refusals -------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Merge_DifferentAmounts_IsRefusedNamingBoth()
    {
        using var books = await NewBooksAsync();
        var eine = await DokumentAsync(books);
        var andere = await DokumentAsync(books, netto: 160.75m, belegnummer: "482915");

        var paar = (await DoppelteAsync(books)).GetProperty("paare").EnumerateArray().Single();
        var problem = await ProblemAsync(await ZusammenfuehrenAsync(books, eine, andere));

        Assert.AreEqual("BetragVerschieden", paar.GetProperty("nichtMoeglich").GetProperty("grund").GetString(), "The same document of the same partner is listed even with another amount.");
        Assert.AreEqual("BetragVerschieden", problem.GetProperty("ablehnung").GetProperty("grund").GetString());
        StringAssert.Contains(problem.GetProperty("detail").GetString(), "129,90 €");
        StringAssert.Contains(problem.GetProperty("detail").GetString(), "192,90 €");
        Assert.HasCount(2, await JahrAsync(books));
    }

    [TestMethod]
    public async Task Merge_WithTheReportedSideGoing_BecomesOne_WhileTheYearIsOpen_AndIsRefusedOnceItIsClosed()
    {
        // Arrange: the Buchung from the bank line is reported with Q3, the one with the Beleg came later.
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.08.2026", -129.90m, AnNetz("RE 482915"));
        var bank = await AusBankzeileAsync(books, zeile);
        var dokument = await PostOkAsync(books.Client, books.Buchungen, Buchung(books, "0000482915", "2026-08-02", null, belegIds: [await BelegAsync(books, "gemeldet")], trotzdem: true));
        await ReportAsync(books, 3);
        var gemeldet = await BuchungLesenAsync(books, Id(bank));

        // Act
        using var zusammen = await ZusammenfuehrenAsync(books, await BuchungLesenAsync(books, Id(dokument)), gemeldet);

        // Assert: one Buchung with the Beleg of one and the payment of the reported other.
        Assert.AreEqual("Gemeldet", gemeldet.GetProperty("status").GetString());
        Assert.AreEqual(HttpStatusCode.OK, zusammen.StatusCode, await zusammen.Content.ReadAsStringAsync());
        var buchung = (await zusammen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("buchung");
        Assert.AreEqual((Id(dokument), "2026-08-12"), (Id(buchung), buchung.GetProperty("zahlungsdatum").GetString()));
        Assert.AreEqual(Id(dokument), Id((await JahrAsync(books)).Single()));

        // A closed year refuses, with its sentence.
        var zweite = await ImportAsync(books, "14.08.2026", -60.00m, AnNetz("RE 482999"));
        var zweiteBank = await AusBankzeileAsync(books, zweite, "Lastschrift August", 50.00m);
        var zweitesDokument = await PostOkAsync(books.Client, books.Buchungen, Buchung(books, "0000482999", "2026-08-03", null, netto: 50.00m, trotzdem: true));
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);
        var vorschau = await PostOkAsync(books.Client, $"{books.Buchungen}/{Id(zweitesDokument)}/zusammenfuehren/vorschau", new { andereBuchungId = Id(zweiteBank) });
        Assert.AreEqual("JahrAbgeschlossen", vorschau.GetProperty("ablehnung").GetProperty("grund").GetString());
        Assert.AreEqual(JsonValueKind.Null, vorschau.GetProperty("ergebnis").ValueKind);
    }

    [TestMethod]
    public async Task Merge_InAClosedYear_IsRefusedWithItsSentence()
    {
        using var books = await NewBooksAsync();
        var zeile = await ImportAsync(books, "12.10.2026", -129.90m, AnNetz("RE 482915"));
        var bank = await AusBankzeileAsync(books, zeile);
        var dokument = await DokumentAsync(books);
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);

        var problem = await ProblemAsync(await ZusammenfuehrenAsync(books, dokument, bank));

        Assert.AreEqual("JahrAbgeschlossen", problem.GetProperty("ablehnung").GetProperty("grund").GetString());
        StringAssert.Contains(problem.GetProperty("detail").GetString(), "abgeschlossenen Jahr 2026");
        Assert.HasCount(2, await JahrAsync(books));
    }

    [TestMethod]
    public async Task Merge_AStornoPair_IsRefused()
    {
        using var books = await NewBooksAsync();
        var eine = await DokumentAsync(books);
        var andere = await DokumentAsync(books);
        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, Id(andere), new DateOnly(2026, 11, 2), "Doppelt erfasst");

        var problem = await ProblemAsync(await ZusammenfuehrenAsync(books, eine, await BuchungLesenAsync(books, Id(andere))));

        Assert.AreEqual("Storno", problem.GetProperty("ablehnung").GetProperty("grund").GetString());
        Assert.AreEqual(0, (await DoppelteAsync(books)).GetProperty("paare").GetArrayLength(), "A cancelled Buchung counts no more.");
    }

    [TestMethod]
    public async Task Merge_TheBuchungOfAnInvoice_StaysAndKeepsThePaymentConfirmedOnTheInvoice()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku(), "Probe Vermittlung Doppelt");
        var uebernommen = await books.PostOkAsync($"{books.Rechnungen}/uebernahme", new { nummer = "2026-001", rechnungsdatum = "2026-06-30", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provision", einzelpreis = 480m } } });
        var rechnung = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen?jahr=2026")).GetProperty("buchungen")[0];
        var position = rechnung.GetProperty("positionen")[0];
        var zahlung = await books.PostOkAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer = "Gutschrift Juli",
            belegdatum = "2026-07-08",
            zahlungsdatum = "2026-07-08",
            zahlungsweg = "Bank",
            trotzdemSpeichern = true,
            positionen = new[] { new { kategorieId = position.GetProperty("kategorieId").GetGuid(), steuerschluessel = position.GetProperty("steuerschluessel").GetString(), netto = 480m, umsatzsteuer = 0m, brutto = 480m } },
        });

        var paar = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/moegliche-doppelte?jahr=2026")).GetProperty("paare").EnumerateArray().Single();
        using var response = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{Id(zahlung)}/zusammenfuehren", new { andereBuchungId = Id(rechnung), version = Version(zahlung), andereVersion = Version(rechnung) });
        var problem = await ProblemAsync(response);

        Assert.AreEqual(Id(rechnung), Id(paar.GetProperty("bleibt")), "The Buchung of the invoice stays.");
        Assert.AreEqual("RechnungUnbezahlt", paar.GetProperty("nichtMoeglich").GetProperty("grund").GetString(), "Its payment is confirmed on the invoice.");
        StringAssert.Contains(paar.GetProperty("nichtMoeglich").GetProperty("satz").GetString(), "Rechnungen");
        Assert.AreEqual("AusRechnung", problem.GetProperty("ablehnung").GetProperty("grund").GetString());
        StringAssert.Contains(problem.GetProperty("detail").GetString(), "ausgestellten Rechnung");

        // Paid on the invoice – on another day than the payment entered – the two become one with the invoice's payment.
        await books.PutOkAsync($"{books.Rechnungen}/{Id(uebernommen)}/zahlung", new { bezahltAm = "2026-07-10", version = Version(uebernommen) });
        paar = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/moegliche-doppelte?jahr=2026")).GetProperty("paare").EnumerateArray().Single();
        var zusammen = await books.PostOkAsync($"{books.Path}/buchungen/{Id(paar.GetProperty("bleibt"))}/zusammenfuehren", new { andereBuchungId = Id(paar.GetProperty("entfaellt")), version = Version(paar.GetProperty("bleibt")), andereVersion = Version(paar.GetProperty("entfaellt")) });

        Assert.AreEqual(Id(rechnung), Id(zusammen.GetProperty("buchung")));
        Assert.AreEqual("Eigene", zusammen.GetProperty("folgen").GetProperty("zahlung").GetString());
        Assert.AreEqual("2026-07-10", zusammen.GetProperty("buchung").GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task Merge_WithoutVersionsOrWithAStaleOne_IsRefused()
    {
        using var books = await NewBooksAsync();
        var eine = await DokumentAsync(books);
        var andere = await DokumentAsync(books);

        using var ohne = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{Id(eine)}/zusammenfuehren", new { andereBuchungId = Id(andere) });
        using var alt = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{Id(eine)}/zusammenfuehren", new { andereBuchungId = Id(andere), version = Version(eine), andereVersion = Version(andere) + 1 });
        using var selbe = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{Id(eine)}/zusammenfuehren", new { andereBuchungId = Id(eine), version = Version(eine), andereVersion = Version(eine) });

        var fehler = await ProblemAsync(ohne, HttpStatusCode.BadRequest);
        Assert.IsTrue(fehler.GetProperty("errors").TryGetProperty("version", out _));
        Assert.IsTrue(fehler.GetProperty("errors").TryGetProperty("andereVersion", out _));
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(alt)).GetProperty("title").GetString());
        Assert.AreEqual("Selbe", (await ProblemAsync(selbe)).GetProperty("ablehnung").GetProperty("grund").GetString());
    }

    // --- Ist nicht doppelt ----------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task NichtDoppelt_TakesThePairOffTheList_AndTakenBackItReturns()
    {
        using var books = await NewBooksAsync();
        var eine = await DokumentAsync(books);
        var andere = await DokumentAsync(books);

        var entscheidung = await PostOkAsync(books.Client, $"{books.Buchungen}/nicht-doppelt", new { buchungId = Id(andere), andereBuchungId = Id(eine) });
        var nochmal = await PostOkAsync(books.Client, $"{books.Buchungen}/nicht-doppelt", new { buchungId = Id(eine), andereBuchungId = Id(andere) });
        var danach = await DoppelteAsync(books);
        var start = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        using var stoppt = await books.Client.PostAsJsonAsync(books.Buchungen, Buchung(books, "482915", "2026-10-02", null));
        using var zurueck = await books.Client.DeleteAsync($"{books.Buchungen}/nicht-doppelt/{Id(entscheidung)}");
        var wieder = await DoppelteAsync(books);
        using var zweimal = await books.Client.DeleteAsync($"{books.Buchungen}/nicht-doppelt/{Id(entscheidung)}");

        Assert.AreEqual(Id(entscheidung), Id(nochmal), "The same decision again is the existing one.");
        Assert.IsNotNull(entscheidung.GetProperty("entschiedenVon").GetString());
        Assert.AreEqual(0, danach.GetProperty("paare").GetArrayLength());
        Assert.AreEqual(Id(entscheidung), Id(danach.GetProperty("nichtDoppelt")[0].GetProperty("nichtDoppelt")));
        Assert.AreEqual(JsonValueKind.Null, start.GetProperty("moeglicheDoppelte").ValueKind);
        Assert.AreEqual(HttpStatusCode.Conflict, stoppt.StatusCode, "The decision is about the pair; a third one is still stopped.");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode);
        Assert.AreEqual(1, wieder.GetProperty("paare").GetArrayLength());
        Assert.AreEqual(0, wieder.GetProperty("nichtDoppelt").GetArrayLength());
        Assert.AreEqual(HttpStatusCode.NotFound, zweimal.StatusCode);
    }

    // --- Mandantentrennung ----------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task OtherMandant_IsNeitherTheOtherSideNorACounterpart_AndItsPersonGets404Everywhere()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Muster GesbR");
        var eigene = await DokumentAsync(books);
        var fremde = await DokumentAsync(fremd, trotzdem: false);

        using var zusammen = await ZusammenfuehrenAsync(books, eigene, fremde);
        using var vorschau = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{Id(eigene)}/zusammenfuehren/vorschau", new { andereBuchungId = Id(fremde) });
        using var nichtDoppelt = await books.Client.PostAsJsonAsync($"{books.Buchungen}/nicht-doppelt", new { buchungId = Id(eigene), andereBuchungId = Id(fremde) });
        var liste = await DoppelteAsync(books);

        Assert.AreEqual(HttpStatusCode.NotFound, zusammen.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, vorschau.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, nichtDoppelt.StatusCode);
        Assert.AreEqual(0, liste.GetProperty("paare").GetArrayLength(), "The same bill in another Mandant is no duplicate here.");
        Assert.HasCount(1, await JahrAsync(fremd), "Not stopped by a Buchung of another Mandant.");

        // The person of the other Mandant reaches nothing of this one, not even with a real ID.
        var beleg = eigene.GetProperty("belegIds")[0].GetGuid();
        foreach (var request in new[]
                 {
                     new HttpRequestMessage(HttpMethod.Get, $"{books.Buchungen}/moegliche-doppelte?jahr=2026"),
                     new HttpRequestMessage(HttpMethod.Get, $"{books.Buchungen}/{Id(eigene)}/passende-belege"),
                     new HttpRequestMessage(HttpMethod.Get, $"{books.Path}/belege/{beleg}/passende-buchungen"),
                     new HttpRequestMessage(HttpMethod.Post, $"{books.Buchungen}/{Id(eigene)}/zusammenfuehren/vorschau") { Content = JsonContent.Create(new { andereBuchungId = Id(eigene) }) },
                     new HttpRequestMessage(HttpMethod.Post, $"{books.Buchungen}/{Id(eigene)}/zusammenfuehren") { Content = JsonContent.Create(new { andereBuchungId = Id(eigene), version = 1, andereVersion = 1 }) },
                     new HttpRequestMessage(HttpMethod.Post, $"{books.Buchungen}/nicht-doppelt") { Content = JsonContent.Create(new { buchungId = Id(eigene), andereBuchungId = Id(fremde) }) },
                     new HttpRequestMessage(HttpMethod.Delete, $"{books.Buchungen}/nicht-doppelt/{Guid.NewGuid()}"),
                 })
        {
            using (request)
            {
                using var response = await fremd.Client.SendAsync(request);
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, $"{request.Method} {request.RequestUri}");
            }
        }
    }

    /// <summary>Marks a quarter as reported as the UVA does: a report, and every paid Buchung of the quarter Gemeldet with it.</summary>
    private static async Task ReportAsync(Books books, int quartal)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldung = UvaMeldung.Create(Guid.CreateVersion7(), books.MandantId, 2026, MeldezeitraumArt.Quartal, quartal, new DateOnly(2026, 11, 30), [new("000", 0m), new("095", 0m)], 0m, "Regelwerk 2026", new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
        context.Add(meldung);
        foreach (var buchung in await context.Set<Buchung>().Where(buchung => buchung.MandantId == books.MandantId && buchung.Status == BuchungStatus.Geprueft && buchung.Zahlungsdatum != null).ToListAsync())
        {
            if (meldung.Von <= buchung.Zahlungsdatum && buchung.Zahlungsdatum <= meldung.Bis)
            {
                buchung.MarkGemeldet(meldung.Id);
            }
        }

        await context.SaveChangesAsync();
    }
}
