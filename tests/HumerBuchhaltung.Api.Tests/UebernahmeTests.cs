using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The takeover of the quarterly workbooks (S1-11): trial run, assignments, hand-in as Vorschläge,
/// repeated upload, and the comparison of each quarter with the books and the UVA. All values invented.
/// </summary>
[TestClass]
public sealed partial class UebernahmeTests
{
    private const string Strom = "Strom Muster AG";
    private const string Elektro = "Elektro Probe";
    private const string Baumarkt = "Baumarkt Beispiel KG";
    private const string Wiese = "PV-Anlage Musterwiese";

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Elektro, Guid Einspeisung, Guid Instandhaltung, Guid Tracker) : IDisposable
    {
        public string Uebernahme => $"{Path}/uebernahme";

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

    [TestMethod]
    public async Task Pruefen_ShowsEveryRowAndWhatToAssign_AndStoresNothing()
    {
        using var books = await NewBooksAsync();

        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(Q1(), Q2()) }));

        Assert.AreEqual(2026, probe.GetProperty("jahr").GetInt32());
        Assert.AreEqual(8, probe.GetProperty("neu").GetInt32());
        Assert.AreEqual(1, probe.GetProperty("nichtUebernommen").GetInt32());
        var q1 = probe.GetProperty("quartale")[0];
        Assert.AreEqual("1. Quartal 2026", q1.GetProperty("bezeichnung").GetString());
        var eigenleistung = Row(q1, "2026-Q1/Tabelle1/35");
        Assert.AreEqual("NichtUebernommen", eigenleistung.GetProperty("status").GetString());
        StringAssert.Contains(eigenleistung.GetProperty("hinweise")[0].GetString(), "keine Ausgabe");
        Assert.AreEqual(1, q1.GetProperty("nichtZugeordnet").GetArrayLength());
        Assert.AreEqual(350.55m, q1.GetProperty("mappe").GetProperty("einnahmenNetto").GetDecimal());

        // Partners: the existing one is found by its name, the others are to be created.
        var partner = probe.GetProperty("partner").EnumerateArray().ToDictionary(entry => entry.GetProperty("name").GetString()!);
        Assert.HasCount(3, partner);
        Assert.AreEqual(books.Elektro, partner[Elektro].GetProperty("geschaeftspartnerId").GetGuid());
        Assert.AreEqual(books.Instandhaltung, partner[Elektro].GetProperty("kategorieAusgabeId").GetGuid(), "The partner's default Kategorie is suggested.");
        Assert.AreEqual(JsonValueKind.Null, partner[Strom].GetProperty("geschaeftspartnerId").ValueKind);
        Assert.AreEqual(5, partner[Strom].GetProperty("einnahmen").GetInt32());

        // The heading names the site of exactly one Anlage.
        var anlage = probe.GetProperty("anlagen").EnumerateArray().Single();
        Assert.AreEqual(Wiese, anlage.GetProperty("anlage").GetString());
        Assert.AreEqual(books.Tracker, anlage.GetProperty("technischeAnlageId").GetGuid());

        // The Storno and the note of the workbook are shown on the rows.
        var storno = Row(probe.GetProperty("quartale")[1], "2026-Q2/Tabelle1/8");
        Assert.IsTrue(storno.GetProperty("hinweise").EnumerateArray().Any(hinweis => hinweis.GetString()!.StartsWith("Storniert den Beleg Übernahme 1/2026 Z8 vom 26.02.2026", StringComparison.Ordinal)));

        Assert.AreEqual(0, await CountAsync<UebernahmeZeile>(books), "A trial run stores nothing.");
        Assert.AreEqual(0, (await ListVorschlaegeAsync(books)).Length);
    }

    [TestMethod]
    public async Task Einreichen_MakesVorschlaegeOnly_WithTheNotesOfTheWorkbook_AndCreatesTheNewPartners()
    {
        using var books = await NewBooksAsync();

        var ergebnis = await OkAsync(await EinreichenAsync(books, Datei(Q1(), Q2())));

        Assert.AreEqual(8, ergebnis.GetProperty("eingereicht").GetInt32());
        Assert.AreEqual(1, ergebnis.GetProperty("nichtUebernommen").GetInt32());
        CollectionAssert.AreEquivalent(new[] { Strom, Baumarkt }, ergebnis.GetProperty("neuePartner").EnumerateArray().Select(name => name.GetString()).ToArray());

        var vorschlaege = await ListVorschlaegeAsync(books);
        Assert.HasCount(8, vorschlaege);
        Assert.IsTrue(vorschlaege.All(entry => entry.GetProperty("buchung").GetProperty("status").GetString() == "Vorschlag"));
        Assert.IsTrue(vorschlaege.All(entry => entry.GetProperty("buchung").GetProperty("herkunft").GetString() == "Uebernahme"));
        var gutschrift = Vorschlag(vorschlaege, "Übernahme 1/2026 Z7");
        Assert.AreEqual("Übernahme 2026, 1. Quartal", gutschrift.GetProperty("bezeichnung").GetString());
        Assert.AreEqual("Bank", gutschrift.GetProperty("buchung").GetProperty("zahlungsweg").GetString());
        Assert.AreEqual(books.Tracker, gutschrift.GetProperty("buchung").GetProperty("technischeAnlageId").GetGuid());
        Assert.AreEqual("2025-12-31", gutschrift.GetProperty("buchung").GetProperty("leistungsdatum").GetString());
        Assert.AreEqual(books.Einspeisung, gutschrift.GetProperty("buchung").GetProperty("positionen")[0].GetProperty("kategorieId").GetGuid());

        // The notes for a person stand on the Vorschlag, apart from the Begründung.
        var schrauben = Vorschlag(vorschlaege, "Übernahme 1/2026 Z24");
        CollectionAssert.Contains(schrauben.GetProperty("hinweise").EnumerateArray().Select(hinweis => hinweis.GetString()).ToList(), "Das Datum liegt nicht im Quartal der Mappe.");
        Assert.AreEqual(JsonValueKind.Null, schrauben.GetProperty("buchung").GetProperty("begruendung").ValueKind);
        var neuAusgestellt = Vorschlag(vorschlaege, "Übernahme 2/2026 Z9");
        StringAssert.StartsWith(neuAusgestellt.GetProperty("hinweise")[0].GetString(), "Ersetzt den stornierten Beleg Übernahme 1/2026 Z8");

        // Nothing counts before a person confirms it.
        var vergleich = await VergleichAsync(books);
        var q1 = vergleich.GetProperty("quartale")[0];
        Assert.AreEqual(4, q1.GetProperty("offen").GetInt32());
        Assert.IsFalse(q1.GetProperty("stimmt").GetBoolean());
        Assert.AreEqual(0m, Wert(q1, "EinnahmenNetto").GetProperty("buchungen").GetDecimal());

        using var partner = await books.Client.GetAsync($"{books.Path}/geschaeftspartner");
        var namen = (await partner.Content.ReadFromJsonAsync<JsonElement[]>())!.Select(entry => entry.GetProperty("data").GetProperty("name").GetString()).ToList();
        CollectionAssert.IsSubsetOf(new[] { Strom, Baumarkt, Elektro }, namen);
    }

    [TestMethod]
    public async Task ConfirmedQuarters_EqualTheWorkbook_NegativeRowsNetted_AndCanBeReportedInOrder()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Q1(), Q2()))).StatusCode);
        await ConfirmAllAsync(books);

        var vergleich = await VergleichAsync(books);
        var q1 = vergleich.GetProperty("quartale")[0];
        var q2 = vergleich.GetProperty("quartale")[1];

        // Q1: the expense dated in Q2 (row 24) counts there; the workbook said Q1.
        Assert.AreEqual(350.55m, Wert(q1, "EinnahmenNetto").GetProperty("uva").GetDecimal());
        Assert.IsTrue(Wert(q1, "EinnahmenNetto").GetProperty("stimmt").GetBoolean());
        Assert.AreEqual("000", Wert(q1, "EinnahmenNetto").GetProperty("kennzahl").GetString());
        Assert.IsFalse(Wert(q1, "Vorsteuer").GetProperty("stimmt").GetBoolean());
        Assert.AreEqual(3.00m, Wert(q1, "Vorsteuer").GetProperty("differenz").GetDecimal());
        var erklaerung = q1.GetProperty("erklaerungen").EnumerateArray().Single();
        Assert.AreEqual("Tabelle1!24", erklaerung.GetProperty("quelle").GetString());
        StringAssert.Contains(erklaerung.GetProperty("text").GetString(), "2. Quartal 2026");

        // Q2: Storno, issued again and a negative expense are netted, as in the workbook; plus the row from Q1.
        Assert.AreEqual(319.90m, Wert(q2, "EinnahmenNetto").GetProperty("buchungen").GetDecimal());
        Assert.AreEqual(319.90m, Wert(q2, "EinnahmenNetto").GetProperty("uva").GetDecimal());
        Assert.IsTrue(Wert(q2, "EinnahmenNetto").GetProperty("stimmt").GetBoolean());
        Assert.AreEqual(-2.68m + 3.00m, Wert(q2, "Vorsteuer").GetProperty("uva").GetDecimal());
        Assert.AreEqual(-3.00m, Wert(q2, "Vorsteuer").GetProperty("differenz").GetDecimal());
        Assert.AreEqual(0, q2.GetProperty("offen").GetInt32());

        // The workbook dated the row wrong: once moved into its own quarter, both quarters equal the workbook.
        await MoveRowToQ1Async(books);
        vergleich = await VergleichAsync(books);
        Assert.IsTrue(vergleich.GetProperty("quartale")[0].GetProperty("stimmt").GetBoolean(), vergleich.GetProperty("quartale")[0].ToString());
        Assert.IsTrue(vergleich.GetProperty("quartale")[1].GetProperty("stimmt").GetBoolean(), vergleich.GetProperty("quartale")[1].ToString());

        // The Einnahmen-Ausgaben-Rechnung nets the negative rows as well.
        var ea = await OkAsync(await books.Client.GetAsync($"{books.Path}/einnahmen-ausgaben?jahr=2026"));
        Assert.AreEqual(350.55m + 319.90m, ea.GetProperty("summeEinnahmen").GetDecimal(), ea.ToString());
        Assert.AreEqual(100.00m + 30.00m - 13.40m, ea.GetProperty("summeAusgaben").GetDecimal());

        // Reporting the past quarters in order works on the taken-over data.
        using var q1Melden = await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q1/meldung", new { gemeldetAm = "2026-05-12" });
        Assert.AreEqual(HttpStatusCode.OK, q1Melden.StatusCode, await q1Melden.Content.ReadAsStringAsync());
        using var q2Melden = await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q2/meldung", new { gemeldetAm = "2026-08-11" });
        Assert.AreEqual(HttpStatusCode.OK, q2Melden.StatusCode, await q2Melden.Content.ReadAsStringAsync());
        vergleich = await VergleichAsync(books);
        Assert.AreEqual("Gemeldet", vergleich.GetProperty("quartale")[0].GetProperty("uvaStatus").GetString());
        Assert.AreEqual("Gemeldet", vergleich.GetProperty("quartale")[1].GetProperty("uvaStatus").GetString());
    }

    [TestMethod]
    public async Task SecondUpload_NeverHandsARowInTwice_AndReplacesOnlyUnconfirmedVorschlaegeOnRequest()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Q1()))).StatusCode);

        // The same file again: nothing new.
        var (status, problem, _) = await ProblemAsync(await EinreichenAsync(books, Datei(Q1())));
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        StringAssert.Contains(problem.GetProperty("title").GetString(), "Nichts zu übernehmen");

        // A corrected workbook: one row changed, Q2 added.
        var geaendert = Datei(Q1(reparatur: 110.00m), Q2());
        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = geaendert }));
        var q1 = probe.GetProperty("quartale")[0];
        Assert.AreEqual("SchonUebernommen", Row(q1, "2026-Q1/Tabelle1/7").GetProperty("status").GetString());
        var reparatur = Row(q1, "2026-Q1/Tabelle1/23");
        Assert.AreEqual("Geaendert", reparatur.GetProperty("status").GetString());
        Assert.IsTrue(reparatur.GetProperty("ersetzbar").GetBoolean());
        Assert.AreEqual(4, probe.GetProperty("neu").GetInt32());

        // Without the request the changed row is only reported.
        var ohne = await OkAsync(await EinreichenAsync(books, geaendert));
        Assert.AreEqual(4, ohne.GetProperty("eingereicht").GetInt32());
        Assert.AreEqual(1, ohne.GetProperty("geaendert").GetInt32());
        Assert.AreEqual(100.00m, Vorschlag(await ListVorschlaegeAsync(books), "Übernahme 1/2026 Z23").GetProperty("buchung").GetProperty("positionen")[0].GetProperty("netto").GetDecimal());

        // On request it replaces its unconfirmed Vorschlag.
        var mit = await OkAsync(await EinreichenAsync(books, geaendert, ersetzen: ["2026-Q1/Tabelle1/23"]));
        Assert.AreEqual(0, mit.GetProperty("eingereicht").GetInt32());
        Assert.AreEqual(1, mit.GetProperty("ersetzt").GetInt32());
        Assert.AreEqual(110.00m, Vorschlag(await ListVorschlaegeAsync(books), "Übernahme 1/2026 Z23").GetProperty("buchung").GetProperty("positionen")[0].GetProperty("netto").GetDecimal());
        Assert.AreEqual(8, (await ListVorschlaegeAsync(books)).Length);

        // A confirmed Buchung is never replaced; a rejected row is not handed in again.
        await ConfirmAllAsync(books);
        var nochmal = Datei(Q1(reparatur: 120.00m), Q2());
        var spaeter = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = nochmal }));
        var bestaetigt = Row(spaeter.GetProperty("quartale")[0], "2026-Q1/Tabelle1/23");
        Assert.AreEqual("Bestaetigt", bestaetigt.GetProperty("stand").GetString());
        Assert.IsFalse(bestaetigt.GetProperty("ersetzbar").GetBoolean());
        var (refused, _, errors) = await ProblemAsync(await EinreichenAsync(books, nochmal, ersetzen: ["2026-Q1/Tabelle1/23"]));
        Assert.AreEqual(HttpStatusCode.BadRequest, refused);
        Assert.IsTrue(errors.ContainsKey("ersetzen"));
        Assert.AreEqual(8, await CountAsync<UebernahmeZeile>(books));
        Assert.AreEqual(3, await CountAsync<Uebernahme>(books));
    }

    [TestMethod]
    public async Task RejectedRow_IsExplainedAndNeverHandedInAgain()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Q1()))).StatusCode);
        var vorschlag = Vorschlag(await ListVorschlaegeAsync(books), "Übernahme 1/2026 Z23").GetProperty("buchung");
        using var reject = await books.Client.PostAsJsonAsync(
            $"{books.Path}/vorschlaege/reject",
            new { vorschlaege = new[] { new { id = vorschlag.GetProperty("id").GetGuid(), version = vorschlag.GetProperty("version").GetInt32() } } });
        Assert.AreEqual(HttpStatusCode.OK, reject.StatusCode, await reject.Content.ReadAsStringAsync());

        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(Q1()) }));
        var row = Row(probe.GetProperty("quartale")[0], "2026-Q1/Tabelle1/23");
        Assert.AreEqual("SchonUebernommen", row.GetProperty("status").GetString());
        Assert.AreEqual("Entfernt", row.GetProperty("stand").GetString());
        Assert.IsTrue(row.GetProperty("erneut").GetBoolean());
        var q1 = (await VergleichAsync(books)).GetProperty("quartale")[0];
        Assert.AreEqual(1, q1.GetProperty("entfernt").GetInt32());
        Assert.IsTrue(q1.GetProperty("erklaerungen").EnumerateArray().Any(entry => entry.GetProperty("quelle").GetString() == "Tabelle1!23" && entry.GetProperty("text").GetString()!.StartsWith("Abgelehnt oder gelöscht", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task WrongAssignments_AreRefusedAtTheirLine_AndNothingIsStored()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Q1());
        var partner = new object[]
        {
            new { normalisiert = "strom muster ag", geschaeftspartnerId = (Guid?)null, neuAnlegen = false, kategorieEinnahmeId = books.Einspeisung, kategorieAusgabeId = (Guid?)null },
            new { normalisiert = "elektro probe", geschaeftspartnerId = (Guid?)books.Elektro, neuAnlegen = false, kategorieEinnahmeId = (Guid?)null, kategorieAusgabeId = (Guid?)books.Einspeisung },
        };
        var anlagen = new[] { new { anlage = Wiese, technischeAnlageId = (Guid?)Guid.CreateVersion7() } };

        using var response = await books.Client.PostAsJsonAsync(books.Uebernahme, new { datei, partner, anlagen, ersetzen = Array.Empty<string>() });
        var (status, _, errors) = await ProblemAsync(response);

        Assert.AreEqual(HttpStatusCode.BadRequest, status);
        StringAssert.Contains(errors["partner:strom muster ag"][0], "Geschäftspartner wählen");
        StringAssert.Contains(errors["partner:elektro probe"][0], "keine Ausgaben-Kategorie");
        StringAssert.Contains(errors["partner:baumarkt beispiel kg"][0], "Geschäftspartner wählen");
        StringAssert.Contains(errors[$"anlage:{Wiese}"][0], "Anlage gibt es");
        Assert.AreEqual(0, await CountAsync<UebernahmeZeile>(books));
        Assert.AreEqual(0, (await ListVorschlaegeAsync(books)).Length);
    }

    [TestMethod]
    public async Task BrokenFile_IsRefusedWithWhereAndWhat()
    {
        using var books = await NewBooksAsync();

        var (fremd, _, fremdErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = new { format = "etwas anderes", formatVersion = 1, jahr = 2026 } }));
        Assert.AreEqual(HttpStatusCode.BadRequest, fremd);
        StringAssert.Contains(fremdErrors["datei"][0], "keine Übergabedatei");

        var (ohneRegelwerk, _, jahrErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(2019, Q1()) }));
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneRegelwerk);
        StringAssert.Contains(jahrErrors["datei"][0], "kein Regelwerk");

        var kaputt = Datei(Quartal(1, [Zeile("2026-Q1/Tabelle1/7", 7, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 1, 28), "Strom", 10.00m, 0m, "RC", brutto: 10.01m)], 10.00m, 0m, 0m));
        var (betrag, _, betragErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = kaputt }));
        Assert.AreEqual(HttpStatusCode.BadRequest, betrag);
        Assert.AreEqual("1. Quartal, Tabelle1!7: Netto und Umsatzsteuer ergeben nicht den Bruttobetrag. Bitte die Beträge in der Mappe prüfen.", betragErrors["datei"][0]);

        var falscherSchluessel = Datei(Quartal(1, [Zeile("2026-Q1/Tabelle1/23", 23, "Ausgaben", "Ausgabe", Elektro, new DateOnly(2026, 2, 9), "Reparatur", 100.00m, 20.00m, "RC")], 0m, 100.00m, 20.00m));
        var (schluessel, _, schluesselErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = falscherSchluessel }));
        Assert.AreEqual(HttpStatusCode.BadRequest, schluessel);
        StringAssert.Contains(schluesselErrors["datei"][0], "Steuerschlüssel");
    }

    [TestMethod]
    public async Task ClosedYear_IsRefusedInTheTrialRun_AndWhenHandedIn()
    {
        using var books = await NewBooksAsync();
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);

        var (pruefen, _, pruefenErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(Q1()) }));
        using var einreichen = await books.Client.PostAsJsonAsync(books.Uebernahme, new { datei = Datei(Q1()), partner = Array.Empty<object>(), anlagen = Array.Empty<object>() });
        var vorschlaege = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/vorschlaege");

        Assert.AreEqual(HttpStatusCode.BadRequest, pruefen);
        StringAssert.Contains(pruefenErrors["datei"][0], "Das Jahr 2026 ist abgeschlossen");
        Assert.AreEqual(HttpStatusCode.Conflict, einreichen.StatusCode, await einreichen.Content.ReadAsStringAsync());
        StringAssert.Contains(await einreichen.Content.ReadAsStringAsync(), "abgeschlossen");
        Assert.AreEqual(0, vorschlaege.GetArrayLength(), "Nothing came into the Eingang.");
    }

    [TestMethod]
    public async Task Uebernahme_IsClosedToOtherMandanten_ToAdministrators_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Q1()))).StatusCode);
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using (await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword))
        {
        }

        var steps = new (HttpMethod Method, string Route, object? Body)[]
        {
            (HttpMethod.Post, "uebernahme/pruefen", new { datei = Datei(Q1()) }),
            (HttpMethod.Post, "uebernahme", new { datei = Datei(Q1(), Q2()), partner = Array.Empty<object>(), anlagen = Array.Empty<object>(), ersetzen = Array.Empty<string>() }),
            (HttpMethod.Get, "uebernahme?jahr=2026", null),
        };
        foreach (var (method, route, body) in steps)
        {
            foreach (var (caller, expected, who) in new[]
            {
                (admin, HttpStatusCode.NotFound, "an administrator without access"),
                (fremd.Client, HttpStatusCode.NotFound, "a person of another Mandant"),
                (passwordOnly, HttpStatusCode.Forbidden, "a session without second factor"),
                (anonymous, HttpStatusCode.Unauthorized, "no session"),
            })
            {
                using var request = new HttpRequestMessage(method, $"{books.Path}/{route}") { Content = body is null ? null : JsonContent.Create(body) };
                using var response = await caller.SendAsync(request);
                Assert.AreEqual(expected, response.StatusCode, $"{method} {route} by {who}");
            }
        }

        // The other Mandant sees nothing of this takeover through its own address.
        var eigener = await VergleichAsync(fremd);
        Assert.AreEqual(0, eigener.GetProperty("quartale").GetArrayLength());
        Assert.AreEqual(0, eigener.GetProperty("uebernahmen").GetArrayLength());
        Assert.AreEqual(4, await CountAsync<UebernahmeZeile>(books));
    }

    [TestMethod]
    public async Task ChangeLog_RecordsTheTakeover()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Q1()))).StatusCode);

        using var log = await books.Client.GetAsync($"{books.Path}/audit");
        var text = await log.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, log.StatusCode, text);
        StringAssert.Contains(text, "Übernahme 2026 vom");
        StringAssert.Contains(text, "Übernommene Zeile 2026-Q1/Tabelle1/7");
    }

    // --- The invented workbooks, as the tool would write them ---

    /// <summary>First quarter: two credit notes of the site, two expenses (one dated in Q2 by mistake), Eigenleistung, a row not mapped.</summary>
    private static object Q1(decimal reparatur = 100.00m) =>
        Quartal(
            1,
            [
                Zeile("2026-Q1/Tabelle1/7", 7, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 1, 28), "Stromerzeugung Dez 25", 120.40m, 0m, "RC", Wiese, new DateOnly(2025, 12, 31)),
                Zeile("2026-Q1/Tabelle1/8", 8, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 2, 26), "Stromerzeugung Jän 26", 230.15m, 0m, "RC", Wiese, new DateOnly(2026, 1, 31), storno: new { storniertDurch = "2026-Q2/Tabelle1/8", ersetztDurch = "2026-Q2/Tabelle1/9" }),
                Zeile("2026-Q1/Tabelle1/23", 23, "Ausgaben", "Ausgabe", Elektro, new DateOnly(2026, 2, 9), "Reparatur", reparatur, reparatur / 5, "VSt20"),
                Zeile("2026-Q1/Tabelle1/24", 24, "Ausgaben", "Ausgabe", Baumarkt, new DateOnly(2026, 4, 3), "Schrauben", 30.00m, 3.00m, "VSt10", hinweise: [Hinweis("DatumAusserhalbQuartal", "Pruefen", "Das Datum liegt nicht im Quartal der Mappe."), Hinweis("UStCentDifferenz", "Info", "Nur zur Info.")]),
                Zeile("2026-Q1/Tabelle1/35", 35, "Eigenleistung", "Ausgabe", null, new DateOnly(2026, 2, 1), "Wechselrichter tauschen", 80.00m, 0m, "VSt0"),
            ],
            350.55m,
            reparatur + 30.00m,
            (reparatur / 5) + 3.00m,
            nichtZugeordnet: [new { quelle = new { blatt = "Tabelle1", zeile = 14 }, grund = "OhneDatumUndBetrag", text = "In der Zeile steht Text, aber weder Datum noch Betrag.", zellen = new Dictionary<string, string> { ["B14"] = Strom } }]);

    /// <summary>Second quarter: a credit note, the Storno of a Q1 credit note and its new issue, and a negative expense from an annual settlement.</summary>
    private static object Q2() =>
        Quartal(
            2,
            [
                Zeile("2026-Q2/Tabelle1/7", 7, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 4, 28), "Stromerzeugung März 26", 310.05m, 0m, "RC", Wiese, new DateOnly(2026, 3, 31)),
                Zeile("2026-Q2/Tabelle1/8", 8, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 5, 5), "Stromerzeugung Jän 26 Storno", -230.15m, 0m, "RC", Wiese, new DateOnly(2026, 1, 31), storno: new { stornoVon = "2026-Q1/Tabelle1/8" }),
                Zeile("2026-Q2/Tabelle1/9", 9, "Einnahmen", "Einnahme", Strom, new DateOnly(2026, 5, 20), "Stromerzeugung Jän 26", 240.00m, 0m, "RC", Wiese, new DateOnly(2026, 1, 31), storno: new { ersetzt = "2026-Q1/Tabelle1/8" }),
                Zeile("2026-Q2/Tabelle1/23", 23, "Ausgaben", "Ausgabe", Elektro, new DateOnly(2026, 6, 11), "Jahresabrechnung Gutschrift", -13.40m, -2.68m, "VSt20", hinweise: [Hinweis("NegativerBetrag", "Pruefen", "Negativer Betrag ohne erkennbares Original, etwa eine Gutschrift; übernommen als eigene Buchung.")]),
            ],
            319.90m,
            -13.40m,
            -2.68m);

    private static object Datei(params object[] quartale) => Datei(2026, quartale);

    private static object Datei(int jahr, params object[] quartale) =>
        new { format = "humer-buchhaltung/uebernahme", formatVersion = 1, jahr, werkzeug = "hb-uebernahme 0.1.0", datumsrolle = "Zahlungsdatum", quartale };

    private static object Quartal(int quartal, object[] buchungen, decimal einnahmen, decimal ausgaben, decimal vorsteuer, object[]? nichtZugeordnet = null) =>
        new
        {
            quartal,
            quelle = new { datei = string.Create(CultureInfo.InvariantCulture, $"USTVoranmeldung {quartal}.Quartal 26.xlsx"), sha256 = new string('a', 64) },
            buchungen,
            kontrollsummen = new object[]
            {
                new { quelle = new { blatt = "Tabelle1", zeile = 18 }, zelle = "D18", bezeichnung = "Einnahmen netto", formel = "SUM(D5:D17)", bedeutung = "EinnahmenNetto", art = "Quartalssumme", wert = einnahmen },
                new { quelle = new { blatt = "Tabelle1", zeile = 30 }, zelle = "F30", bezeichnung = (string?)null, formel = "SUM(F23:F29)", bedeutung = "Vorsteuer", art = "Quartalssumme", wert = vorsteuer },
            },
            berechnet = new { einnahmenNetto = einnahmen, ausgabenNetto = ausgaben, vorsteuer },
            nichtZugeordnet = nichtZugeordnet ?? [],
            hinweise = Array.Empty<object>(),
        };

    private static object Zeile(
        string key,
        int zeile,
        string abschnitt,
        string art,
        string? partner,
        DateOnly datum,
        string text,
        decimal netto,
        decimal ust,
        string steuerschluessel,
        string? anlage = null,
        DateOnly? leistung = null,
        object? storno = null,
        object[]? hinweise = null,
        decimal? brutto = null) =>
        new
        {
            key,
            quelle = new { blatt = "Tabelle1", zeile },
            abschnitt,
            anlage,
            art,
            partner = partner is null ? null : new { name = partner, normalisiert = partner.ToLowerInvariant() },
            belegnummer = (string?)null,
            belegnummerVorschlag = string.Create(CultureInfo.InvariantCulture, $"Übernahme {key[6]}/2026 Z{zeile}"),
            belegdatum = datum,
            leistungsdatum = leistung,
            zahlungsdatum = datum,
            positionen = new[] { new { bezeichnung = text, steuerschluessel, netto, umsatzsteuer = ust, brutto = brutto ?? (netto + ust) } },
            storno,
            hinweise = hinweise ?? [],
        };

    private static object Hinweis(string code, string stufe, string text) => new { code, stufe, text };

    // --- Steps ---

    private static async Task<Books> NewBooksAsync(string? uvaZeitraum = "Quartal")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Sonnenstrom Übernahme Muster", type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        if (uvaZeitraum is not null)
        {
            await CreateAsync(client, $"{path}/steuerprofile", new
            {
                validFrom = "2012-04-01",
                gewinnermittlung = "EinnahmenAusgabenRechnung",
                umsatzsteuer = "Regelbesteuerung",
                verzichtAufKleinunternehmerbefreiung = true,
                uvaZeitraum,
                versteuerungsart = "Istbesteuerung",
            });
        }
        var einspeisung = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } } });
        var instandhaltung = await CreateAsync(client, $"{path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Instandhaltung" } } });
        var elektro = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = Elektro, isSupplier = true, isCustomer = false, defaultKategorieId = instandhaltung.Id });
        var standort = await CreateAsync(client, $"{path}/standorte", new { name = "Musterwiese" });
        var tracker = await CreateAsync(client, $"{path}/anlagen", new { standortId = standort.Id, name = "PV Tracker", kind = "Photovoltaik", einspeisung = "Volleinspeisung" });
        return new Books(client, user, mandantId, path, elektro.Id, einspeisung.Id, instandhaltung.Id, tracker.Id);
    }

    /// <summary>Hands the file in with what the trial run suggests, new partners created, Kategorien by Art.</summary>
    private static async Task<HttpResponseMessage> EinreichenAsync(Books books, object datei, string[]? ersetzen = null, string[]? erneut = null)
    {
        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei }));
        var partner = probe.GetProperty("partner").EnumerateArray().Select(entry => new
        {
            normalisiert = entry.GetProperty("normalisiert").GetString(),
            geschaeftspartnerId = entry.GetProperty("geschaeftspartnerId").ValueKind == JsonValueKind.Null ? (Guid?)null : entry.GetProperty("geschaeftspartnerId").GetGuid(),
            neuAnlegen = entry.GetProperty("geschaeftspartnerId").ValueKind == JsonValueKind.Null,
            kategorieEinnahmeId = entry.GetProperty("einnahmen").GetInt32() > 0 ? books.Einspeisung : (Guid?)null,
            kategorieAusgabeId = entry.GetProperty("ausgaben").GetInt32() > 0 ? books.Instandhaltung : (Guid?)null,
        }).ToArray();
        var anlagen = probe.GetProperty("anlagen").EnumerateArray().Select(entry => new
        {
            anlage = entry.GetProperty("anlage").GetString(),
            technischeAnlageId = entry.GetProperty("technischeAnlageId").ValueKind == JsonValueKind.Null ? (Guid?)null : entry.GetProperty("technischeAnlageId").GetGuid(),
        }).ToArray();
        return await books.Client.PostAsJsonAsync(books.Uebernahme, new { datei, partner, anlagen, ersetzen = ersetzen ?? [], erneut = erneut ?? [] });
    }

    private static async Task ConfirmAllAsync(Books books)
    {
        var vorschlaege = (await ListVorschlaegeAsync(books))
            .Select(entry => new { id = entry.GetProperty("buchung").GetProperty("id").GetGuid(), version = entry.GetProperty("buchung").GetProperty("version").GetInt32() })
            .ToArray();
        using var confirm = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new { vorschlaege });
        Assert.AreEqual(HttpStatusCode.OK, confirm.StatusCode, await confirm.Content.ReadAsStringAsync());
    }

    /// <summary>Corrects the expense the workbook dated in the wrong quarter, as a person does in the Buchungen.</summary>
    private static async Task MoveRowToQ1Async(Books books)
    {
        using var list = await books.Client.GetAsync($"{books.Path}/buchungen?jahr=2026");
        var buchung = (await list.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("buchungen").EnumerateArray()
            .Single(entry => entry.GetProperty("belegnummer").GetString() == "Übernahme 1/2026 Z24");
        var position = buchung.GetProperty("positionen")[0];
        using var update = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{buchung.GetProperty("id").GetGuid()}", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = buchung.GetProperty("geschaeftspartnerId").GetGuid(),
            belegnummer = "Übernahme 1/2026 Z24",
            belegdatum = "2026-03-14",
            zahlungsdatum = "2026-03-14",
            zahlungsweg = "Bank",
            positionen = new[]
            {
                new { bezeichnung = "Schrauben", kategorieId = position.GetProperty("kategorieId").GetGuid(), steuerschluessel = "VSt10", netto = 30.00m, umsatzsteuer = 3.00m, brutto = 33.00m },
            },
            version = buchung.GetProperty("version").GetInt32(),
        });
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode, await update.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> VergleichAsync(Books books) => await OkAsync(await books.Client.GetAsync($"{books.Uebernahme}?jahr=2026"));

    private static async Task<JsonElement[]> ListVorschlaegeAsync(Books books) => (await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/vorschlaege"))!;

    private static JsonElement Vorschlag(JsonElement[] vorschlaege, string belegnummer) =>
        vorschlaege.Single(entry => entry.GetProperty("buchung").GetProperty("belegnummer").GetString() == belegnummer);

    private static JsonElement Row(JsonElement quartal, string key) =>
        quartal.GetProperty("zeilen").EnumerateArray().Single(row => row.GetProperty("key").GetString() == key);

    private static JsonElement Wert(JsonElement quartal, string bedeutung) =>
        quartal.GetProperty("werte").EnumerateArray().Single(wert => wert.GetProperty("bedeutung").GetString() == bedeutung);

    private static async Task<int> CountAsync<T>(Books books)
        where T : class
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return await context.Set<T>().IgnoreQueryFilters().CountAsync(entity => EF.Property<Guid>(entity, "MandantId") == books.MandantId);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Problem, Dictionary<string, string[]> Errors)> ProblemAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var errors = body.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Object
                ? list.EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.EnumerateArray().Select(message => message.GetString()!).ToArray())
                : [];
            return (response.StatusCode, body, errors);
        }
    }
}
