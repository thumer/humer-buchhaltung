using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>The Prüflauf through the API (I-04, I-05): a run with its hints, decisions „bewusst so“ and their end, and who may do it. All values fictitious.</summary>
[TestClass]
public sealed class PruefungTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with a supplier, a Kategorie of the year, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Partner, Guid Kategorie) : IDisposable
    {
        public string Pruefung => $"{Path}/pruefung";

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

    private static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster", AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds });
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
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true });
        return new Books(client, user, mandantId, path, partner.Id, kategorie.Id);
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

    /// <summary>An invoice of the electrician; the same number twice is a duplicate the books only take when told so.</summary>
    private static Dictionary<string, object?> Rechnung(Books books, decimal netto = 200m, string belegdatum = "2026-06-18") =>
        new()
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = books.Partner,
            ["belegnummer"] = "RE-2026-0142",
            ["belegdatum"] = belegdatum,
            ["zahlungsdatum"] = "2026-06-30",
            ["zahlungsweg"] = "Bank",
            ["trotzdemSpeichern"] = true,
            ["positionen"] = new object[] { new { bezeichnung = "Überspannungsableiter", kategorieId = books.Kategorie, steuerschluessel = "VSt20", netto, umsatzsteuer = netto / 5m, brutto = netto * 1.2m } },
        };

    private static Task<JsonElement> LaufAsync(Books books, int jahr = 2026, string? zeitraum = null) =>
        PostOkAsync(books.Client, $"{books.Pruefung}/laeufe", new { jahr, zeitraum });

    private static JsonElement? Hinweis(JsonElement lauf, string liste, string regel) =>
        lauf.GetProperty(liste).EnumerateArray().Where(hinweis => hinweis.GetProperty("regel").GetString() == regel).Select(hinweis => (JsonElement?)hinweis).FirstOrDefault();

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    [TestMethod]
    public async Task Lauf_FindsTheDuplicate_RecordsTheRun_AndADecisionHoldsUntilTheBuchungChanges()
    {
        using var books = await NewBooksAsync();
        var erste = await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books, belegdatum: "2026-06-19"));

        var lauf = await LaufAsync(books);
        var dublette = Hinweis(lauf, "offen", "DubletteBelegnummer")!.Value;
        var schluessel = dublette.GetProperty("schluessel").GetString()!;
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Pruefung}/stand?jahr=2026");

        Assert.AreEqual(("Fehler", "Belegnummer doppelt", "Offen"), (dublette.GetProperty("schwere").GetString(), dublette.GetProperty("titel").GetString(), dublette.GetProperty("zustand").GetString()));
        Assert.HasCount(2, dublette.GetProperty("verweise").EnumerateArray());
        Assert.IsGreaterThanOrEqualTo(1, lauf.GetProperty("zahlen").GetProperty("fehler").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, lauf.GetProperty("vorherigerLauf").ValueKind, "The first run has none before it.");
        Assert.IsFalse(stand.GetProperty("sauber").GetBoolean());
        Assert.AreEqual(books.User.DisplayName, stand.GetProperty("letzterLauf").GetProperty("von").GetString());

        var entschieden = await PostOkAsync(books.Client, $"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Zwei Teilrechnungen mit derselben Nummer, vom Lieferanten bestätigt." });
        var danach = await LaufAsync(books);

        Assert.AreEqual(schluessel, entschieden[0].GetProperty("schluessel").GetString());
        Assert.IsNull(Hinweis(danach, "offen", "DubletteBelegnummer"));
        Assert.AreEqual("Entschieden", Hinweis(danach, "entschieden", "DubletteBelegnummer")!.Value.GetProperty("zustand").GetString());
        Assert.AreEqual(1, danach.GetProperty("zahlen").GetProperty("entschieden").GetInt32());
        Assert.AreNotEqual(JsonValueKind.Null, danach.GetProperty("vorherigerLauf").ValueKind);

        // A change of one of the Buchungen: the decision no longer holds, the hint is open again with the old decision beside it.
        var change = Rechnung(books, netto: 210m);
        change["version"] = erste.GetProperty("version").GetInt32();
        using var update = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{erste.GetProperty("id").GetGuid()}", change);
        Assert.AreEqual(HttpStatusCode.OK, update.StatusCode, await update.Content.ReadAsStringAsync());
        var geaendert = Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value;

        Assert.AreEqual("GeaendertSeitEntscheidung", geaendert.GetProperty("zustand").GetString());
        Assert.AreEqual("Zwei Teilrechnungen mit derselben Nummer, vom Lieferanten bestätigt.", geaendert.GetProperty("entscheidung").GetProperty("begruendung").GetString());

        // Taking the decision back.
        var entscheidung = geaendert.GetProperty("entscheidung");
        using var zurueck = await books.Client.DeleteAsync($"{books.Pruefung}/entscheidungen/{entscheidung.GetProperty("id").GetGuid()}?version={entscheidung.GetProperty("version").GetInt32()}");
        using var nochmal = await books.Client.DeleteAsync($"{books.Pruefung}/entscheidungen/{entscheidung.GetProperty("id").GetGuid()}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual("Entscheidung nicht gefunden", (await ProblemAsync(nochmal, HttpStatusCode.NotFound)).Title);
        Assert.AreEqual("Offen", Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value.GetProperty("zustand").GetString());

        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=200");
        var entries = log!.Entries.Where(entry => entry.EntityType == "Pruefentscheidung").Select(entry => entry.Action).ToList();
        CollectionAssert.AreEquivalent(new[] { "Created", "Deleted" }, entries, "Decisions are in the change log; runs are not.");
        Assert.IsFalse(log.Entries.Any(entry => entry.EntityType == "Prueflauf"));
    }

    [TestMethod]
    public async Task Entscheiden_NeedsAReasonAndAScope_AndOnlyTakesHintsFoundNow()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        var schluessel = Hinweis(await LaufAsync(books), "offen", "DubletteBelegnummer")!.Value.GetProperty("schluessel").GetString();

        using var ohneGrund = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = " " });
        using var ohneJahr = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { schluessel = new[] { schluessel }, begruendung = "Grund." });
        using var ohneHinweis = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = Array.Empty<string>(), begruendung = "Grund." });
        using var unbekannt = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel, "DubletteBelegnummer|Buchung:erfunden" }, begruendung = "Grund." });
        using var falscherZeitraum = await books.Client.PostAsJsonAsync($"{books.Pruefung}/laeufe", new { jahr = 2026, zeitraum = "2026-Q9" });
        using var keinUvaZeitraum = await books.Client.GetAsync($"{books.Pruefung}/stand?jahr=2026&zeitraum=2026-Q2");
        using var ohneJahrLauf = await books.Client.PostAsJsonAsync($"{books.Pruefung}/laeufe", new { zeitraum = (string?)null });

        Assert.AreEqual(HttpStatusCode.BadRequest, ohneGrund.StatusCode);
        StringAssert.Contains(await ohneGrund.Content.ReadAsStringAsync(), "begruendung");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
        StringAssert.Contains(await ohneJahr.Content.ReadAsStringAsync(), "jahr");
        StringAssert.Contains(await ohneHinweis.Content.ReadAsStringAsync(), "schluessel");
        Assert.AreEqual("Nicht mehr aktuell", (await ProblemAsync(unbekannt, HttpStatusCode.Conflict)).Title);
        StringAssert.Contains((await ProblemAsync(falscherZeitraum, HttpStatusCode.BadRequest)).Title, "nicht übernommen");
        Assert.AreEqual(HttpStatusCode.BadRequest, keinUvaZeitraum.StatusCode, "A Mandant without UVA has no periods to choose.");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahrLauf.StatusCode);
        Assert.AreEqual(0, (await LaufAsync(books)).GetProperty("zahlen").GetProperty("entschieden").GetInt32(), "Nothing was decided.");
    }

    [TestMethod]
    public async Task Entscheiden_SeveralAtOnce_OnlyForPlainHints()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", Rechnung(books));
        var lauf = await LaufAsync(books);
        var fehler = Hinweis(lauf, "offen", "DubletteBelegnummer")!.Value.GetProperty("schluessel").GetString();
        var hinweise = lauf.GetProperty("offen").EnumerateArray().Where(hinweis => hinweis.GetProperty("schwere").GetString() == "Hinweis").Select(hinweis => hinweis.GetProperty("schluessel").GetString()).ToList();

        // An error together with plain hints: refused, nothing decided.
        using var gemischt = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = hinweise.Append(fehler).ToArray(), begruendung = "Alles bewusst so." });
        var nachher = await LaufAsync(books);
        using var nurHinweise = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = hinweise.ToArray(), begruendung = "Belege liegen im Ordner." });
        using var einzeln = await books.Client.PostAsJsonAsync($"{books.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { fehler }, begruendung = "Zwei Teilrechnungen." });

        Assert.IsGreaterThanOrEqualTo(2, hinweise.Count, "Both Buchungen lack their Beleg.");
        Assert.AreEqual(HttpStatusCode.BadRequest, gemischt.StatusCode);
        StringAssert.Contains(await gemischt.Content.ReadAsStringAsync(), "einzeln");
        Assert.AreEqual(0, nachher.GetProperty("zahlen").GetProperty("entschieden").GetInt32());
        Assert.AreEqual(HttpStatusCode.OK, nurHinweise.StatusCode, await nurHinweise.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.OK, einzeln.StatusCode, await einzeln.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task T4a_AllDatesInTheWrongYear_AreFoundInTheRunOfTheYearTheyCameIn()
    {
        using var books = await NewBooksAsync();
        var jetzt = DateTimeOffset.UtcNow;
        var zeile = Guid.CreateVersion7();
        var erkannt = Guid.CreateVersion7();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            BuchungData Daten(string nummer, DateOnly belegdatum, DateOnly? zahlung) => new(
                BuchungArt.Ausgabe,
                books.Partner,
                nummer,
                belegdatum,
                null,
                zahlung,
                Zahlungsweg.Bank,
                null,
                null,
                [new BuchungPositionData("Kabel", books.Kategorie, "VSt20", 100m, 20m, 120m, null)]);

            // A row of the workbook of the first quarter 2026, dated 2023 by a typo – its only date.
            var durch = new Confirmation(books.User.Id, jetzt);
            var uebernahme = Uebernahme.Create(Guid.CreateVersion7(), books.MandantId, 2026, new string('e', 64), "hb-uebernahme 0.1.0", durch, 1, 0);
            context.AddRange(
                uebernahme,
                Buchung.Record(zeile, books.MandantId, Daten("Übernahme 1/2026 Z7", new DateOnly(2023, 3, 14), new DateOnly(2023, 3, 14)), Herkunft.Uebernahme, durch),
                UebernahmeZeile.Create(Guid.CreateVersion7(), books.MandantId, 2026, "2026-Q1/Tabelle1/7", 1, "Tabelle1!7", zeile, uebernahme.Id, BuchungArt.Ausgabe, 100m, 20m, new string('f', 64), []),

                // A Vorschlag of the recognition that read the year wrong, handed in now.
                Buchung.Propose(erkannt, books.MandantId, Daten("RE-8812", new DateOnly(2023, 10, 8), null), Herkunft.Erkennung, "Test-Erkennung", jetzt));
            await context.SaveChangesAsync();
        }

        // Typed by hand a year back: the date of today, the year before.
        var heute = DateOnly.FromDateTime(DateTime.Today);
        var getippt = Rechnung(books, belegdatum: heute.AddYears(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        getippt["belegnummer"] = "RE-2026-0999";
        getippt["zahlungsdatum"] = null;
        var vonHand = await PostOkAsync(books.Client, $"{books.Path}/buchungen", getippt);

        var lauf2026 = await LaufAsync(books, 2026);
        var laufHeute = await LaufAsync(books, heute.Year);
        string?[] Gefunden(JsonElement lauf) => [.. lauf.GetProperty("offen").EnumerateArray().Where(hinweis => hinweis.GetProperty("regel").GetString() == "DatumJahr").Select(hinweis => hinweis.GetProperty("verweise")[0].GetProperty("kennung").GetString())];

        CollectionAssert.Contains(Gefunden(lauf2026), zeile.ToString(), "The row of the takeover belongs to 2026 by its workbook.");
        if (heute.Year == 2026)
        {
            CollectionAssert.Contains(Gefunden(lauf2026), erkannt.ToString(), "The Vorschlag came in in 2026.");
        }

        CollectionAssert.Contains(Gefunden(laufHeute), vonHand.GetProperty("id").GetGuid().ToString(), "Entered this year, dated the year before.");
    }

    [TestMethod]
    public async Task Lauf_OfSeveralHundredBuchungen_TakesAFixedNumberOfQueries()
    {
        using var books = await NewBooksAsync();
        await StammdatenAsync(books);
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var durch = new Confirmation(books.User.Id, DateTimeOffset.UtcNow);
            for (var nummer = 0; nummer < 700; nummer++)
            {
                var jahr = nummer < 300 ? 2025 : 2026;
                var tag = new DateOnly(jahr, (nummer % 12) + 1, (nummer % 27) + 1);
                var netto = 20m + (nummer % 37);
                context.Add(Buchung.Record(
                    Guid.CreateVersion7(),
                    books.MandantId,
                    new BuchungData(BuchungArt.Ausgabe, books.Partner, $"RE-{nummer:D4}", tag, null, tag, Zahlungsweg.Bank, null, null, [new BuchungPositionData("Material", books.Kategorie, "VSt20", netto, netto / 5m, netto * 1.2m, null)]),
                    Herkunft.Manuell,
                    durch));
            }

            await context.SaveChangesAsync();
        }

        await LaufAsync(books);
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        var lauf = await LaufAsync(books);
        var jahr2026 = uhr.ElapsedMilliseconds;
        uhr.Restart();
        using var stand = await books.Client.GetAsync($"{books.Pruefung}/stand?jahr=2026&zeitraum=2026-Q4");
        var quartal = uhr.ElapsedMilliseconds;
        Console.WriteLine($"Prüflauf 2026 mit 400 Buchungen (und 300 des Vorjahres): {jahr2026} ms; Stand 4. Quartal: {quartal} ms.");

        Assert.AreEqual(HttpStatusCode.OK, stand.StatusCode, await stand.Content.ReadAsStringAsync());
        Assert.IsGreaterThanOrEqualTo(400, lauf.GetProperty("zahlen").GetProperty("hinweise").GetInt32(), "Every Buchung lacks its Beleg.");
        Assert.IsLessThan(20_000, jahr2026, "A year of a small business in one round of queries, not one per Buchung.");
    }

    /// <summary>A quarterly UVA under Regelbesteuerung, so that the year has periods.</summary>
    private static async Task StammdatenAsync(Books books) =>
        await CreateAsync(books.Client, $"{books.Path}/steuerprofile", new
        {
            validFrom = "2025-01-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            uvaZeitraum = "Quartal",
            versteuerungsart = "Istbesteuerung",
        });

    [TestMethod]
    public async Task Pruefung_OfAnotherMandant_CanNeitherBeRunNorDecidedNorTakenBack()
    {
        using var first = await NewBooksAsync("Mandant mit Prüfung");
        using var second = await NewBooksAsync("Mandant ohne Prüfung", alsoFor: first.User);
        using var stranger = await NewBooksAsync("Fremder Mandant");
        await PostOkAsync(first.Client, $"{first.Path}/buchungen", Rechnung(first));
        await PostOkAsync(first.Client, $"{first.Path}/buchungen", Rechnung(first));
        var schluessel = Hinweis(await LaufAsync(first), "offen", "DubletteBelegnummer")!.Value.GetProperty("schluessel").GetString();
        var entscheidung = (await PostOkAsync(first.Client, $"{first.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Bewusst so." }))[0];
        var id = entscheidung.GetProperty("id").GetGuid();

        // The user of both Mandanten sees in each address only that Mandant: the key is not a hint there, the decision unknown.
        using var decideViaSecond = await first.Client.PostAsJsonAsync($"{second.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Bewusst so." });
        using var deleteViaSecond = await first.Client.DeleteAsync($"{second.Pruefung}/entscheidungen/{id}");
        var laufSecond = await PostOkAsync(first.Client, $"{second.Pruefung}/laeufe", new { jahr = 2026 });

        // Someone without access to the first Mandant gets nothing at all.
        using var foreignRun = await stranger.Client.PostAsJsonAsync($"{first.Pruefung}/laeufe", new { jahr = 2026 });
        using var foreignStand = await stranger.Client.GetAsync($"{first.Pruefung}/stand?jahr=2026");
        using var foreignDecide = await stranger.Client.PostAsJsonAsync($"{first.Pruefung}/entscheidungen", new { jahr = 2026, schluessel = new[] { schluessel }, begruendung = "Fremd." });
        using var foreignDelete = await stranger.Client.DeleteAsync($"{first.Pruefung}/entscheidungen/{id}");

        Assert.AreEqual(HttpStatusCode.Conflict, decideViaSecond.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deleteViaSecond.StatusCode);
        Assert.AreEqual(0, laufSecond.GetProperty("offen").GetArrayLength() + laufSecond.GetProperty("entschieden").GetArrayLength());
        foreach (var response in new[] { foreignRun, foreignStand, foreignDecide, foreignDelete })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
        }

        Assert.AreEqual(1, (await LaufAsync(first)).GetProperty("zahlen").GetProperty("entschieden").GetInt32(), "The decision of the first Mandant stays.");
    }

    [TestMethod]
    public async Task DemoMode_ShowsADuplicate_AHundredfoldAmount_AndANearlyEqualPartner_ButNoErrorOfTheFirstQuarter()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var sonnenstrom = (await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten"))!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");
        var path = $"/api/mandanten/{sonnenstrom.Id}/pruefung";

        var jahr = await PostOkAsync(demo, $"{path}/laeufe", new { jahr = 2026 });
        var q1 = await demo.GetFromJsonAsync<JsonElement>($"{path}/stand?jahr=2026&zeitraum=2026-Q1");

        var regeln = jahr.GetProperty("offen").EnumerateArray().Select(hinweis => hinweis.GetProperty("regel").GetString()).ToList();
        CollectionAssert.IsSubsetOf(new[] { "DubletteBelegnummer", "BetragFaktor", "PartnerAehnlich" }, regeln, string.Join(", ", regeln));
        StringAssert.Contains(Hinweis(jahr, "offen", "BetragFaktor")!.Value.GetProperty("text").GetString(), "415,80 €");
        Assert.HasCount(4, jahr.GetProperty("zeitraeume").EnumerateArray(), "The quarters of the year to choose from.");
        Assert.AreEqual(0, q1.GetProperty("zahlen").GetProperty("fehler").GetInt32(), "The reported first quarter is in order.");

        // The review by the stand-in of the model: one or two sensible conjectures, never an error, beside the fixed rules.
        var durchsicht = await PostOkAsync(demo, $"{path}/durchsichten", new { jahr = 2026 });
        var danach = await PostOkAsync(demo, $"{path}/laeufe", new { jahr = 2026 });
        var vermutungen = danach.GetProperty("offen").EnumerateArray().Where(hinweis => hinweis.GetProperty("quelle").GetString() == "Assistent").ToList();

        Assert.AreEqual(JsonValueKind.Null, durchsicht.GetProperty("problem").ValueKind, durchsicht.ToString());
        Assert.IsTrue(vermutungen.Count is 1 or 2, string.Join(", ", vermutungen.Select(hinweis => hinweis.GetProperty("titel").GetString())));
        Assert.IsTrue(vermutungen.All(hinweis => hinweis.GetProperty("schwere").GetString() != "Fehler"));
        Assert.AreEqual(jahr.GetProperty("zahlen").GetProperty("fehler").GetInt32(), danach.GetProperty("zahlen").GetProperty("fehler").GetInt32());
    }

    [TestMethod]
    public async Task Pruefung_IsClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var stand = $"{books.Pruefung}/stand?jahr=2026";
        var lauf = $"{books.Pruefung}/laeufe";

        using var standAdmin = await admin.GetAsync(stand);
        using var standPasswordOnly = await passwordOnly.GetAsync(stand);
        using var standAnonymous = await anonymous.GetAsync(stand);
        using var laufAdmin = await admin.PostAsJsonAsync(lauf, new { jahr = 2026 });
        using var laufPasswordOnly = await passwordOnly.PostAsJsonAsync(lauf, new { jahr = 2026 });
        using var laufAnonymous = await anonymous.PostAsJsonAsync(lauf, new { jahr = 2026 });

        Assert.AreEqual(HttpStatusCode.NotFound, standAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, standPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, standAnonymous.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, laufAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, laufPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, laufAnonymous.StatusCode);
    }
}
