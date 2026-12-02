using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The review of the Prüfung by the language model (I-04, second part) through the API, with a model the tests steer: what is
/// taken over of its answer, that it is never an error and never counted against „sauber“, that a decision outlives a new
/// review, that a conjecture about a corrected Buchung counts no more, the monthly limit and the estimate of a call without
/// answer, the bound per person, an answer that cannot be read, one review at a time, the slim question whether one runs, and
/// what reaches the log. All values invented.
/// </summary>
[TestClass]
public sealed class PruefDurchsichtTests
{
    private static ApiFactory s_factory = null!;
    private static readonly DurchsichtModell s_modell = new();
    private static readonly CapturingLoggerProvider s_log = new();

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    /// <summary>A Mandant with a supplier named uniquely (the model's script is found by it) and a Kategorie of the year.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, string PartnerName, Guid Partner, Guid Kategorie) : IDisposable
    {
        public string Pruefung => $"{Path}/pruefung";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, s_modell);
                services.AddSingleton<ILoggerProvider>(s_log);
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Books> NewBooksAsync(ApiFactory factory)
    {
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Sonnenstrom Muster", type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        var kategorie = await CreateAsync(client, $"{path}/kategorien", new
        {
            name = "Instandhaltung",
            kind = "Ausgabe",
            isActive = true,
            auswertungszeilen = new[] { new { jahr = 2026, zeile = "Instandhaltung" } },
        });
        var partnerName = $"Probe {Guid.NewGuid():N}";
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = partnerName, isSupplier = true });
        return new Books(client, user, mandantId, path, partnerName, partner.Id, kategorie.Id);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Dictionary<string, object?> Buchung(Books books, string nummer, string belegdatum, decimal netto = 200m) => new()
    {
        ["art"] = "Ausgabe",
        ["geschaeftspartnerId"] = books.Partner,
        ["belegnummer"] = nummer,
        ["belegdatum"] = belegdatum,
        ["zahlungsdatum"] = belegdatum,
        ["zahlungsweg"] = "Bank",
        ["positionen"] = new object[] { new { bezeichnung = "Überspannungsableiter", kategorieId = books.Kategorie, steuerschluessel = "VSt20", netto, umsatzsteuer = netto / 5m, brutto = netto * 1.2m } },
    };

    private static Task<JsonElement> BuchenAsync(Books books, string nummer, string belegdatum, decimal netto = 200m) =>
        PostOkAsync(books.Client, $"{books.Path}/buchungen", Buchung(books, nummer, belegdatum, netto));

    private static async Task<bool> LaeuftAsync(HttpClient client, string pruefung) =>
        (await client.GetFromJsonAsync<JsonElement>($"{pruefung}/durchsichten/laeuft")).GetProperty("laeuft").GetBoolean();

    private static Task<JsonElement> DurchsehenAsync(Books books, string? zeitraum = null) =>
        PostOkAsync(books.Client, $"{books.Pruefung}/durchsichten", new { jahr = 2026, zeitraum });

    private static Task<JsonElement> LaufAsync(Books books) => PostOkAsync(books.Client, $"{books.Pruefung}/laeufe", new { jahr = 2026 });

    private static List<JsonElement> VonDerKi(JsonElement lauf, string liste) =>
        [.. lauf.GetProperty(liste).EnumerateArray().Where(hinweis => hinweis.GetProperty("quelle").GetString() == "Assistent")];

    private static string Antwort(params object[] auffaelligkeiten) => JsonSerializer.Serialize(new { auffaelligkeiten });

    [TestMethod]
    public async Task Durchsicht_TakesOverOnlyWhatNamesSentBuchungen_NeverAnError_AndCountsApart()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        await BuchenAsync(books, "RE-2026-0143", "2026-05-18");
        s_modell.Skripte[books.PartnerName] = _ => new StrukturierteAntwort(
            Antwort(
                new { marken = new[] { "B1" }, art = "vermutlich_privat", gewicht = "bitte_ansehen", begruendung = "Klingt nach privatem Bedarf." },
                new { marken = new[] { "B77" }, art = "ungewoehnlicher_betrag", gewicht = "hinweis", begruendung = "Erfundene Buchung." },
                new { marken = new[] { "B2" }, art = "frei_erfunden", gewicht = "fehler", begruendung = "Soll ein Fehler sein." }),
            new ModellVerbrauch(1000, 0, 200));
        var vorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Pruefung}/stand?jahr=2026");

        var ergebnis = await DurchsehenAsync(books);
        var lauf = await LaufAsync(books);
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Pruefung}/stand?jahr=2026");

        Assert.AreEqual(JsonValueKind.Null, ergebnis.GetProperty("problem").ValueKind, ergebnis.ToString());
        var letzte = ergebnis.GetProperty("letzte");
        Assert.AreEqual((2, 2, 2, books.User.DisplayName), (letzte.GetProperty("durchgesehen").GetInt32(), letzte.GetProperty("gesamt").GetInt32(), letzte.GetProperty("vermutungen").GetInt32(), letzte.GetProperty("von").GetString()));

        var ki = VonDerKi(lauf, "offen");
        Assert.HasCount(2, ki, "The invented marker is dropped.");
        Assert.IsFalse(ki.Any(hinweis => hinweis.GetProperty("schwere").GetString() == "Fehler"), "A conjecture is never an error.");
        Assert.IsTrue(ki.All(hinweis => hinweis.GetProperty("titel").GetString()!.StartsWith("Von der KI vermutet", StringComparison.Ordinal)));
        Assert.AreEqual("KiSonstiges", ki.Single(hinweis => hinweis.GetProperty("schwere").GetString() == "Hinweis").GetProperty("regel").GetString(), "An unknown kind is „sonstiges“.");

        var durchsicht = lauf.GetProperty("durchsicht");
        Assert.IsTrue(durchsicht.GetProperty("verfuegbar").GetBoolean());
        Assert.IsFalse(durchsicht.GetProperty("letzte").GetProperty("geaendert").GetBoolean());
        Assert.AreEqual(2, stand.GetProperty("zahlen").GetProperty("vermutungen").GetInt32());
        foreach (var zahl in new[] { "fehler", "bitteAnsehen", "hinweise" })
        {
            Assert.AreEqual(vorher.GetProperty("zahlen").GetProperty(zahl).GetInt32(), stand.GetProperty("zahlen").GetProperty(zahl).GetInt32(), $"Conjectures do not count as {zahl}.");
        }

        Assert.AreEqual(vorher.GetProperty("sauber").GetBoolean(), stand.GetProperty("sauber").GetBoolean());

        // A Buchung added afterwards: the review stays, marked as made on other data.
        await BuchenAsync(books, "RE-2026-0144", "2026-07-18");
        var danach = await LaufAsync(books);
        Assert.IsTrue(danach.GetProperty("durchsicht").GetProperty("letzte").GetProperty("geaendert").GetBoolean());
        Assert.HasCount(2, VonDerKi(danach, "offen"));
    }

    [TestMethod]
    public async Task Decision_OnAConjecture_OutlivesTheNextReview()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        s_modell.Skripte[books.PartnerName] = _ => new StrukturierteAntwort(
            Antwort(new { marken = new[] { "B1" }, art = "vermutlich_anlage_statt_ausgabe", gewicht = "bitte_ansehen", begruendung = "Vielleicht eine Anschaffung." }),
            ModellVerbrauch.Keiner);
        await DurchsehenAsync(books);
        var schluessel = VonDerKi(await LaufAsync(books), "offen").Single().GetProperty("schluessel").GetString();

        await PostOkAsync(books.Client, $"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Ersatzteil, keine Anschaffung." });
        await DurchsehenAsync(books);
        var lauf = await LaufAsync(books);

        Assert.IsEmpty(VonDerKi(lauf, "offen"));
        Assert.AreEqual(schluessel, VonDerKi(lauf, "entschieden").Single().GetProperty("schluessel").GetString());
    }

    [TestMethod]
    public async Task UnreadableAnswer_StoresNothing_AndSaysSoCalmly()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        s_modell.Skripte[books.PartnerName] = _ => new StrukturierteAntwort("Das ist kein JSON.", new ModellVerbrauch(500, 0, 20));

        var ergebnis = await DurchsehenAsync(books);
        var lauf = await LaufAsync(books);

        StringAssert.Contains(ergebnis.GetProperty("problem").GetString(), "nicht lesen");
        Assert.AreEqual(JsonValueKind.Null, lauf.GetProperty("durchsicht").GetProperty("letzte").ValueKind);
        Assert.IsEmpty(VonDerKi(lauf, "offen"));
    }

    [TestMethod]
    public async Task MonthlyLimitReached_SendsNothing_AndKeepsTheLastReview()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        var aufrufe = 0;
        s_modell.Skripte[books.PartnerName] = _ =>
        {
            Interlocked.Increment(ref aufrufe);
            return new StrukturierteAntwort(Antwort(new { marken = new[] { "B1" }, art = "sonstiges", gewicht = "hinweis", begruendung = "Auffällig." }), new ModellVerbrauch(2_100_000, 0, 10));
        };

        await DurchsehenAsync(books);
        var zweite = await DurchsehenAsync(books);
        var lauf = await LaufAsync(books);

        Assert.AreEqual(1, aufrufe, "Nothing goes out once the limit of the Mandant is reached.");
        StringAssert.Contains(zweite.GetProperty("problem").GetString(), "Monatslimit");
        Assert.AreNotEqual(JsonValueKind.Null, lauf.GetProperty("durchsicht").GetProperty("letzte").ValueKind, "The review before stays.");
        Assert.HasCount(1, VonDerKi(lauf, "offen"));
    }

    [TestMethod]
    public async Task SecondReview_WhileOneRuns_IsRefused_AndTheFirstEndsEvenWhenItsRequestIsGone()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        var gestartet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var freigabe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s_modell.Skripte[books.PartnerName] = _ =>
        {
            gestartet.TrySetResult();
            freigabe.Task.Wait(TimeSpan.FromSeconds(30));
            return new StrukturierteAntwort(Antwort(new { marken = new[] { "B1" }, art = "sonstiges", gewicht = "hinweis", begruendung = "Auffällig." }), ModellVerbrauch.Keiner);
        };

        var vorher = await LaeuftAsync(books.Client, books.Pruefung);
        using var abbruch = new CancellationTokenSource();
        var erste = books.Client.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026 }, abbruch.Token);
        await gestartet.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var zweite = await books.Client.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026 });
        var laeuft = await LaufAsync(books);
        var laeuftKurz = await LaeuftAsync(books.Client, books.Pruefung);
        await abbruch.CancelAsync();
        freigabe.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => (await erste).Dispose());

        Assert.AreEqual(HttpStatusCode.Conflict, zweite.StatusCode);
        Assert.AreEqual("Durchsicht läuft", (await zweite.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
        Assert.IsTrue(laeuft.GetProperty("durchsicht").GetProperty("laeuft").GetBoolean());
        Assert.AreEqual((false, true), (vorher, laeuftKurz), "The slim question knows it as well.");

        // Waiting as the page does: the slim question until it ended, then one run.
        var nochAmLaufen = true;
        for (var versuch = 0; versuch < 50 && nochAmLaufen; versuch++)
        {
            await Task.Delay(100);
            nochAmLaufen = await LaeuftAsync(books.Client, books.Pruefung);
        }

        var letzte = (await LaufAsync(books)).GetProperty("durchsicht").GetProperty("letzte");
        Assert.IsFalse(nochAmLaufen);
        Assert.AreEqual(JsonValueKind.Object, letzte.ValueKind, "The review paid for is stored though nobody waits for it.");
    }

    [TestMethod]
    public async Task SlimQuestion_RecordsNoRun()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");

        var laeuft = await LaeuftAsync(books.Client, books.Pruefung);
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Pruefung}/stand?jahr=2026");

        Assert.IsFalse(laeuft);
        Assert.AreEqual(JsonValueKind.Null, stand.GetProperty("letzterLauf").ValueKind, "Asking whether a review runs is no Prüflauf.");
    }

    [TestMethod]
    public async Task NoAnswerInTime_IsCountedAsAnEstimate_SoTriesReachTheMonthlyLimit()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        StrukturierteAnfrage? gesendet = null;
        s_modell.Skripte[books.PartnerName] = anfrage =>
        {
            gesendet = anfrage;
            return new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.NichtErreichbar);
        };

        var ergebnis = await DurchsehenAsync(books);

        StringAssert.Contains(ergebnis.GetProperty("problem").GetString(), "nicht rechtzeitig");
        Assert.AreEqual(TimeSpan.FromSeconds(180), gesendet!.Zeitlimit, "The review has a time of its own.");
        await using var daten = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var zeilen = await daten.Set<AssistentVerbrauch>().IgnoreQueryFilters().Where(zeile => zeile.MandantId == books.MandantId).ToListAsync();
        var schaetzung = zeilen.Single();
        Assert.AreEqual("pruefung_durchsicht_geschaetzt", schaetzung.Zweck, "Marked as an estimate.");
        Assert.AreEqual(gesendet.MaxAusgabeTokens, schaetzung.AusgabeTokens);
        Assert.IsGreaterThanOrEqualTo((gesendet.Anweisungen.Length + gesendet.Eingabe.Length) / 4, schaetzung.EingabeTokens, "The input from the length of the request.");
    }

    [TestMethod]
    public async Task FourthReviewWithinTenMinutes_IsRefused_AndTheModelIsNotAsked()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        var aufrufe = 0;
        s_modell.Skripte[books.PartnerName] = _ =>
        {
            Interlocked.Increment(ref aufrufe);
            return new StrukturierteAntwort(Antwort(), ModellVerbrauch.Keiner);
        };

        for (var nr = 0; nr < 3; nr++)
        {
            await DurchsehenAsync(books);
        }

        using var vierte = await books.Client.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026 });

        Assert.AreEqual(HttpStatusCode.TooManyRequests, vierte.StatusCode);
        var problem = (await vierte.Content.ReadFromJsonAsync<ProblemDetails>())!;
        Assert.AreEqual("Zu viele Durchsichten", problem.Title);
        StringAssert.Contains(problem.Detail, "Durchsichten");
        Assert.AreEqual(3, aufrufe, "The fourth never reaches the model.");
    }

    [TestMethod]
    public async Task ConjectureOnACorrectedBuchung_CountsNoMore_AndIsShownApart()
    {
        using var books = await NewBooksAsync(s_factory);
        var buchung = await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        await BuchenAsync(books, "RE-2026-0143", "2026-05-18");
        s_modell.Skripte[books.PartnerName] = _ => new StrukturierteAntwort(
            Antwort(
                new { marken = new[] { "B1" }, art = "vermutlich_privat", gewicht = "bitte_ansehen", begruendung = "Klingt nach privatem Bedarf." },
                new { marken = new[] { "B2" }, art = "sonstiges", gewicht = "hinweis", begruendung = "Auffällig." }),
            ModellVerbrauch.Keiner);
        await DurchsehenAsync(books);

        var aenderung = Buchung(books, "RE-2026-0142", "2026-03-18", netto: 150m);
        aenderung["version"] = buchung.GetProperty("version").GetInt32();
        using var update = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{buchung.GetProperty("id").GetGuid()}", aenderung);
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode, await update.Content.ReadAsStringAsync());
        var lauf = await LaufAsync(books);

        var offen = VonDerKi(lauf, "offen");
        var ueberholt = lauf.GetProperty("ueberholt").EnumerateArray().ToList();
        Assert.AreEqual("KiSonstiges", offen.Single().GetProperty("regel").GetString(), "Only the conjecture about the unchanged Buchung stays open.");
        Assert.AreEqual(("KiVermutlichPrivat", "GeaendertSeitDurchsicht"), (ueberholt.Single().GetProperty("regel").GetString(), ueberholt.Single().GetProperty("zustand").GetString()));
        Assert.AreEqual(1, lauf.GetProperty("zahlen").GetProperty("vermutungen").GetInt32());
        Assert.IsEmpty(VonDerKi(lauf, "entschieden"));
    }

    [TestMethod]
    public async Task Log_NamesTheMandant_NeverTheBooksInputOrAnswer()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        var geheim = Guid.NewGuid().ToString("N");
        s_modell.Skripte[books.PartnerName] = _ => new StrukturierteAntwort(
            Antwort(new { marken = new[] { "B1" }, art = "sonstiges", gewicht = "hinweis", begruendung = $"Geheimnis {geheim}" }),
            ModellVerbrauch.Keiner);

        await DurchsehenAsync(books);

        Assert.IsTrue(s_log.Lines.Any(line => line.Contains(books.MandantId.ToString(), StringComparison.Ordinal) && line.Contains("Stored", StringComparison.Ordinal)), "The log names the Mandant and the outcome.");
        Assert.IsFalse(s_log.Lines.Any(line => line.Contains(geheim, StringComparison.Ordinal)), "No answer of the model is logged.");
        Assert.IsFalse(s_log.Lines.Any(line => line.Contains(books.PartnerName, StringComparison.Ordinal) || line.Contains("Überspannungsableiter", StringComparison.Ordinal)), "Nothing of the input is logged.");
    }

    [TestMethod]
    public async Task ForeignUser_AndAdministrator_GetNotFound_AndTheModelIsNotAsked()
    {
        using var books = await NewBooksAsync(s_factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");
        var aufrufe = 0;
        s_modell.Skripte[books.PartnerName] = _ =>
        {
            Interlocked.Increment(ref aufrufe);
            return new StrukturierteAntwort(Antwort(), ModellVerbrauch.Keiner);
        };
        var (fremderClient, _) = await s_factory.SignInNewUserAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var fremder = fremderClient;
        using var admin = adminClient;

        using var vomFremden = await fremder.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026 });
        using var vomAdmin = await admin.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026 });
        using var laeuftFremd = await fremder.GetAsync($"{books.Pruefung}/durchsichten/laeuft");
        using var laeuftAdmin = await admin.GetAsync($"{books.Pruefung}/durchsichten/laeuft");

        Assert.AreEqual((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (vomFremden.StatusCode, vomAdmin.StatusCode));
        Assert.AreEqual((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (laeuftFremd.StatusCode, laeuftAdmin.StatusCode), "Not even whether a review runs.");
        Assert.AreEqual(0, aufrufe);
    }

    [TestMethod]
    public async Task WrongPeriod_IsRefused_BeforeTheModelIsAsked()
    {
        using var books = await NewBooksAsync(s_factory);

        using var response = await books.Client.PostAsJsonAsync($"{books.Pruefung}/durchsichten", new { jahr = 2026, zeitraum = "2026-Q9" });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task ModelNotSetUp_SaysSo_AndThePageKnowsIt()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var books = await NewBooksAsync(factory);
        await BuchenAsync(books, "RE-2026-0142", "2026-03-18");

        var ergebnis = await DurchsehenAsync(books);
        var lauf = await LaufAsync(books);

        StringAssert.Contains(ergebnis.GetProperty("problem").GetString(), "nicht eingerichtet");
        Assert.IsFalse(lauf.GetProperty("durchsicht").GetProperty("verfuegbar").GetBoolean());
    }

    [TestMethod]
    public async Task AssistentThread_OpenedForAHint_KeepsTheWayBack_AndRefusesAWrongPeriod()
    {
        using var books = await NewBooksAsync(s_factory);
        var assistent = $"{books.Path}/assistent/threads";

        var thread = await PostOkAsync(books.Client, assistent, new { titel = "Prüfhinweis: Beleg fehlt", pruefhinweis = new { jahr = 2026, zeitraum = "2026-Q1", schluessel = $"BelegFehlt|Buchung:{Guid.NewGuid()}" } });
        using var falsch = await books.Client.PostAsJsonAsync(assistent, new { titel = "Falsch", pruefhinweis = new { jahr = 2026, zeitraum = "2025-Q1", schluessel = "BelegFehlt" } });
        var ohne = await PostOkAsync(books.Client, assistent, new { titel = "Ohne Bezug" });

        var bezug = thread.GetProperty("kopf").GetProperty("pruefhinweis");
        Assert.AreEqual((2026, "2026-Q1"), (bezug.GetProperty("jahr").GetInt32(), bezug.GetProperty("zeitraum").GetString()));
        StringAssert.StartsWith(bezug.GetProperty("schluessel").GetString(), "BelegFehlt|Buchung:");
        Assert.AreEqual(HttpStatusCode.BadRequest, falsch.StatusCode);
        Assert.AreEqual(JsonValueKind.Null, ohne.GetProperty("kopf").GetProperty("pruefhinweis").ValueKind);
        Assert.HasCount(0, thread.GetProperty("nachrichten").EnumerateArray(), "Nothing is asked until the person sends the question.");
    }
}

/// <summary>A model whose structured answer the tests script per Mandant, found by the name of its partner in the input.</summary>
internal sealed class DurchsichtModell : IAssistentModell
{
    public ConcurrentDictionary<string, Func<StrukturierteAnfrage, StrukturierteAntwort>> Skripte { get; } = new();

    public bool IsAvailable => true;

    public string Quelle => "Testmodell";

    public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken) =>
        Task.FromResult(new ModellAntwort("Ok.", [], [], ModellVerbrauch.Keiner));

    public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var skript = Skripte.FirstOrDefault(entry => anfrage.Eingabe.Contains(entry.Key, StringComparison.Ordinal)).Value;
        return Task.Run(() => skript?.Invoke(anfrage) ?? new StrukturierteAntwort("""{ "auffaelligkeiten": [] }""", ModellVerbrauch.Keiner), CancellationToken.None);
    }

    /// <summary>The review needs no vectors; Unterlagen stay searchable by words.</summary>
    public Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken) =>
        Task.FromResult(EinbettungsAntwort.Failed(ModellProblem.NichtEingerichtet));
}
