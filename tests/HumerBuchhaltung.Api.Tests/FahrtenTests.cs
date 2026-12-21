using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>The Fahrtenliste through the API: entering trips, their Kilometergeld, taking a year over into the books, and who may do it. All values fictitious.</summary>
[TestClass]
public sealed class FahrtenTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with two people, a travel Kategorie, the partners as Geschäftspartner and a saved route, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Anna, Guid Bernd, Guid Partner, Guid? Fahrtkosten, Guid Strecke) : IDisposable
    {
        public string Fahrten => $"{Path}/fahrten";

        public string Uebernahme(int jahr = 2026) => $"{Fahrten}/jahre/{jahr}/uebernahme";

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

    private static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster", bool mitReisekategorie = true, AppUser? alsoFor = null)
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
        var anna = await CreateAsync(client, $"{path}/personen", new { firstName = "Anna", lastName = "Muster" });
        var bernd = await CreateAsync(client, $"{path}/personen", new { firstName = "Bernd", lastName = "Beispiel" });
        Guid? fahrtkosten = mitReisekategorie
            ? (await CreateAsync(client, $"{path}/kategorien", new
            {
                name = "Fahrtkosten",
                kind = "Ausgabe",
                isActive = true,
                auswertungszeilen = new[] { new { jahr = 2025, zeile = "ReiseUndFahrtspesen" }, new { jahr = 2026, zeile = "ReiseUndFahrtspesen" } },
            })).Id
            : null;
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Beteiligte (privat bezahlt)", isSupplier = true, defaultKategorieId = fahrtkosten });
        var strecke = await CreateAsync(client, $"{path}/strecken", new { name = "Wohnhaus – Musterwiese", von = "Musterweg 1", nach = "Feldweg", kmEinfach = 8.4m, hinUndZurueck = true });
        return new Books(client, user, mandantId, path, anna.Id, bernd.Id, partner.Id, fahrtkosten, strecke.Id);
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

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static async Task<JsonElement> JahrAsync(Books books, int jahr = 2026) =>
        await books.Client.GetFromJsonAsync<JsonElement>($"{books.Fahrten}?jahr={jahr}");

    /// <summary>A trip to the meadow on the saved route, there and back.</summary>
    private static Dictionary<string, object?> ZurWiese(Books books, string datum = "2026-06-12", int mitfahrer = 0) =>
        new()
        {
            ["datum"] = datum,
            ["streckeId"] = books.Strecke,
            ["zweck"] = "Überspannungsableiter eingebaut",
            ["fahrerId"] = books.Bernd,
            ["mitfahrer"] = mitfahrer,
            ["mitfahrerNamen"] = mitfahrer > 0 ? "Anna Muster" : null,
        };

    /// <summary>A trip without a saved route: 21,7 km one way to the electrician, there and back.</summary>
    private static Dictionary<string, object?> ZumElektriker(Books books, string datum = "2026-08-11") =>
        new()
        {
            ["datum"] = datum,
            ["von"] = "Musterweg 1",
            ["nach"] = "Elektro Probe, Wels",
            ["kmEinfach"] = 21.7m,
            ["hinUndZurueck"] = true,
            ["zweck"] = "Ersatzwechselrichter ausgesucht",
            ["fahrerId"] = books.Anna,
        };

    /// <summary>
    /// Marks a quarter as reported as the UVA does: a report, and every paid Buchung whose payment
    /// falls into the quarter and that feeds a Kennzahl marked Gemeldet with it. With <paramref name="alle"/> also those
    /// that feed none, as a report made before that rule did. The figures do not matter here.
    /// </summary>
    private static async Task ReportAsync(Books books, int quartal, int jahr = 2026, bool alle = false)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldung = UvaMeldung.Create(
            Guid.CreateVersion7(),
            books.MandantId,
            jahr,
            MeldezeitraumArt.Quartal,
            quartal,
            new DateOnly(jahr, 12, 31),
            [new("000", 0m), new("095", 0m)],
            0m,
            "Regelwerk 2026",
            new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
        context.Add(meldung);
        var buchungen = await context.Set<Buchung>()
            .Where(buchung => buchung.MandantId == books.MandantId && buchung.Status == BuchungStatus.Geprueft && buchung.Zahlungsdatum != null)
            .ToListAsync();
        foreach (var buchung in buchungen.Where(buchung => meldung.Von <= buchung.Zahlungsdatum && buchung.Zahlungsdatum <= meldung.Bis
            && (alle || !BuchungPerioden.BeruehrtKeineKennzahl(buchung.Positionen.Select(position => position.Steuerschluessel), jahr))))
        {
            buchung.MarkGemeldet(meldung.Id);
        }

        await context.SaveChangesAsync();
    }

    [TestMethod]
    public async Task Trip_FromASavedRoute_TakesItsKilometres_AndGetsTheKilometergeldOfTheYear()
    {
        using var books = await NewBooksAsync();

        var wiese = await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books, mitfahrer: 1));
        var elektriker = await PostOkAsync(books.Client, books.Fahrten, ZumElektriker(books));
        var jahr = await JahrAsync(books);

        Assert.AreEqual(8.4m, wiese.GetProperty("kmEinfach").GetDecimal());
        Assert.IsTrue(wiese.GetProperty("hinUndZurueck").GetBoolean());
        Assert.AreEqual(16.8m, wiese.GetProperty("kmGefahren").GetDecimal());
        Assert.AreEqual(("Musterweg 1", "Feldweg", "Wohnhaus – Musterwiese"), (wiese.GetProperty("von").GetString(), wiese.GetProperty("nach").GetString(), wiese.GetProperty("streckeName").GetString()));
        Assert.AreEqual("Bernd Beispiel", wiese.GetProperty("fahrerName").GetString());
        Assert.AreEqual(10.92m, wiese.GetProperty("betrag").GetDecimal(), "16,8 km at 0,50 € plus 0,15 € for one passenger.");
        Assert.AreEqual(2.52m, wiese.GetProperty("mitfahrerZuschlag").GetDecimal());
        Assert.AreEqual(21.70m, elektriker.GetProperty("betrag").GetDecimal());
        Assert.AreEqual(JsonValueKind.Null, elektriker.GetProperty("streckeId").ValueKind);

        var summen = jahr.GetProperty("summen");
        Assert.AreEqual((2, 60.2m, 32.62m, 2.52m), (summen.GetProperty("anzahl").GetInt32(), summen.GetProperty("kmGefahren").GetDecimal(), summen.GetProperty("betrag").GetDecimal(), summen.GetProperty("mitfahrerZuschlag").GetDecimal()));
        Assert.AreEqual((0.50m, 0.15m, 30_000), (jahr.GetProperty("saetze").GetProperty("ratePerKm").GetDecimal(), jahr.GetProperty("saetze").GetProperty("mitfahrerSurchargePerKm").GetDecimal(), jahr.GetProperty("saetze").GetProperty("maxKmPerJahr").GetInt32()));
        CollectionAssert.AreEqual(new[] { "2026-06-12", "2026-08-11" }, jahr.GetProperty("fahrten").EnumerateArray().Select(fahrt => fahrt.GetProperty("datum").GetString()).ToArray());
        Assert.AreEqual("Fahrtkosten", jahr.GetProperty("reisekategorien")[0].GetProperty("name").GetString());
        Assert.AreEqual(books.Partner, jahr.GetProperty("vorgeschlagenerPartnerId").GetGuid(), "The one partner whose usual Kategorie is the travel Kategorie.");
        Assert.AreEqual(JsonValueKind.Null, jahr.GetProperty("uebernahme").ValueKind);
    }

    [TestMethod]
    public async Task Trip_WithWrongInput_IsRefusedField_ByField()
    {
        using var books = await NewBooksAsync();
        using var other = await NewBooksAsync("Anderer Mandant");
        var leer = new Dictionary<string, object?> { ["datum"] = "2026-06-12" };
        var zuGenau = ZumElektriker(books);
        zuGenau["kmEinfach"] = 21.75m;
        var fremderFahrer = ZurWiese(books);
        fremderFahrer["fahrerId"] = other.Anna;
        var fremdeStrecke = ZurWiese(books);
        fremdeStrecke["streckeId"] = other.Strecke;
        var ohneRegelwerk = ZurWiese(books, datum: $"{HumerBuchhaltung.Domain.Regelwerk.Regelwerke.ErstesJahrOhne}-01-08");
        var namenOhneMitfahrer = ZurWiese(books);
        namenOhneMitfahrer["mitfahrerNamen"] = "Anna Muster";

        using var empty = await books.Client.PostAsJsonAsync(books.Fahrten, leer);
        using var decimals = await books.Client.PostAsJsonAsync(books.Fahrten, zuGenau);
        using var driver = await books.Client.PostAsJsonAsync(books.Fahrten, fremderFahrer);
        using var route = await books.Client.PostAsJsonAsync(books.Fahrten, fremdeStrecke);
        using var year = await books.Client.PostAsJsonAsync(books.Fahrten, ohneRegelwerk);
        using var names = await books.Client.PostAsJsonAsync(books.Fahrten, namenOhneMitfahrer);

        CollectionAssert.AreEquivalent(new[] { "von", "nach", "kmEinfach", "zweck", "fahrerId" }, (await ErrorsAsync(empty)).Keys.ToArray());
        Assert.Contains("höchstens einer Nachkommastelle", (await ErrorsAsync(decimals))["kmEinfach"][0]);
        CollectionAssert.AreEqual(new[] { "fahrerId" }, (await ErrorsAsync(driver)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "streckeId" }, (await ErrorsAsync(route)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "datum" }, (await ErrorsAsync(year)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "mitfahrerNamen" }, (await ErrorsAsync(names)).Keys.ToArray());
        Assert.AreEqual(0, (await JahrAsync(books)).GetProperty("summen").GetProperty("anzahl").GetInt32());
    }

    [TestMethod]
    public async Task List_NeedsAYearWithARuleSet()
    {
        using var books = await NewBooksAsync();

        using var withoutYear = await books.Client.GetAsync(books.Fahrten);
        using var outOfRange = await books.Client.GetAsync($"{books.Fahrten}?jahr=1999");
        var ohne = HumerBuchhaltung.Domain.Regelwerk.Regelwerke.ErstesJahrOhne;
        using var withoutRules = await books.Client.GetAsync($"{books.Fahrten}?jahr={ohne}");

        Assert.AreEqual(HttpStatusCode.BadRequest, withoutYear.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, outOfRange.StatusCode);
        Assert.Contains($"{ohne}", (await ProblemAsync(withoutRules, HttpStatusCode.UnprocessableEntity)).Detail!);
    }

    [TestMethod]
    public async Task ChangeAndDelete_FollowTheVersionRead()
    {
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books));
        var id = created.GetProperty("id").GetGuid();
        var change = ZurWiese(books, mitfahrer: 1);
        change["version"] = 0;

        using var withoutVersion = await books.Client.PutAsJsonAsync($"{books.Fahrten}/{id}", ZurWiese(books));
        using var changed = await books.Client.PutAsJsonAsync($"{books.Fahrten}/{id}", change);
        using var stale = await books.Client.PutAsJsonAsync($"{books.Fahrten}/{id}", change);
        using var staleDelete = await books.Client.DeleteAsync($"{books.Fahrten}/{id}?version=0");
        using var deleted = await books.Client.DeleteAsync($"{books.Fahrten}/{id}?version=1");
        using var gone = await books.Client.DeleteAsync($"{books.Fahrten}/{id}");

        CollectionAssert.AreEqual(new[] { "version" }, (await ErrorsAsync(withoutVersion)).Keys.ToArray());
        Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode);
        var afterChange = await changed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual((1, 10.92m), (afterChange.GetProperty("version").GetInt32(), afterChange.GetProperty("betrag").GetDecimal()));
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(stale)).Title);
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(staleDelete)).Title);
        Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode);
        Assert.AreEqual("Überspannungsableiter eingebaut", (await deleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("zweck").GetString(), "The answer returns the trip, for undoing.");
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [TestMethod]
    public async Task Transfer_BooksOneExpense_OnceOnly_LocksTheYear_AndCanBeTakenBack()
    {
        using var books = await NewBooksAsync();
        var fahrt = await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books, mitfahrer: 1));
        await PostOkAsync(books.Client, books.Fahrten, ZumElektriker(books));
        var change = ZurWiese(books);
        change["version"] = fahrt.GetProperty("version").GetInt32();

        var jahr = await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        var uebernahme = jahr.GetProperty("uebernahme");
        var buchungId = uebernahme.GetProperty("buchungId").GetGuid();
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");

        // One expense of the year's Kilometergeld, without Vorsteuer, paid privately, its origin in the Belegnummer.
        Assert.AreEqual(32.62m, uebernahme.GetProperty("summen").GetProperty("betrag").GetDecimal());
        Assert.AreEqual("Fahrtenliste 2026", uebernahme.GetProperty("belegnummer").GetString());
        Assert.IsTrue(uebernahme.GetProperty("zuruecknehmbar").GetBoolean());
        Assert.AreEqual(0.50m, uebernahme.GetProperty("saetze").GetProperty("ratePerKm").GetDecimal());
        Assert.AreEqual(("Ausgabe", "PrivatAusgelegt", "Fahrtenliste 2026", "2026-12-31", "Geprueft"), (
            buchung.GetProperty("art").GetString(),
            buchung.GetProperty("zahlungsweg").GetString(),
            buchung.GetProperty("belegnummer").GetString(),
            buchung.GetProperty("zahlungsdatum").GetString(),
            buchung.GetProperty("status").GetString()));
        var position = buchung.GetProperty("positionen").EnumerateArray().Single();
        Assert.AreEqual(("Fahrtkosten", "VSt0", 32.62m, 0m, 32.62m), (
            position.GetProperty("kategorieName").GetString(),
            position.GetProperty("steuerschluessel").GetString(),
            position.GetProperty("netto").GetDecimal(),
            position.GetProperty("umsatzsteuer").GetDecimal(),
            position.GetProperty("brutto").GetDecimal()));
        Assert.Contains("2 Fahrten, 60,2 km", buchung.GetProperty("begruendung").GetString()!);

        // Once only, and the trips of the year stay as taken over.
        using var again = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        using var add = await books.Client.PostAsJsonAsync(books.Fahrten, ZurWiese(books, datum: "2026-11-20"));
        using var update = await books.Client.PutAsJsonAsync($"{books.Fahrten}/{fahrt.GetProperty("id").GetGuid()}", change);
        using var delete = await books.Client.DeleteAsync($"{books.Fahrten}/{fahrt.GetProperty("id").GetGuid()}");
        using var deleteBuchung = await books.Client.DeleteAsync($"{books.Path}/buchungen/{buchungId}");
        using var otherYear = await books.Client.PostAsJsonAsync(books.Fahrten, ZurWiese(books, datum: "2025-12-02"));
        foreach (var refused in new[] { again, add, update, delete })
        {
            Assert.AreEqual("Jahr übernommen", (await ProblemAsync(refused)).Title, refused.RequestMessage!.Method.ToString());
        }

        Assert.AreEqual(HttpStatusCode.Conflict, deleteBuchung.StatusCode, "The Buchung of a transfer is not taken back alone.");
        Assert.AreEqual(HttpStatusCode.OK, otherYear.StatusCode, "Another year stays open.");

        // Taken back: the Buchung goes, the trips are open again.
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());
        using var buchungGone = await books.Client.GetAsync($"{books.Path}/buchungen/{buchungId}");
        using var addAfterUndo = await books.Client.PostAsJsonAsync(books.Fahrten, ZurWiese(books, datum: "2026-11-20"));
        using var undoAgain = await books.Client.DeleteAsync(books.Uebernahme());

        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());
        Assert.AreEqual(JsonValueKind.Null, (await undo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("uebernahme").ValueKind);
        Assert.AreEqual(HttpStatusCode.NotFound, buchungGone.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, addAfterUndo.StatusCode);
        Assert.AreEqual("Nicht übernommen", (await ProblemAsync(undoAgain)).Title);
    }

    [TestMethod]
    public async Task Transfer_SaysWhatIsMissing_InsteadOfGuessing()
    {
        using var ohneKategorie = await NewBooksAsync(mitReisekategorie: false);
        using var books = await NewBooksAsync();
        await PostOkAsync(ohneKategorie.Client, ohneKategorie.Fahrten, ZurWiese(ohneKategorie));
        var andere = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true });

        using var keineKategorie = await ohneKategorie.Client.PostAsJsonAsync(ohneKategorie.Uebernahme(), new { geschaeftspartnerId = ohneKategorie.Partner });
        using var keineFahrten = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books));
        using var ohnePartner = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { });
        using var falscheKategorie = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner, kategorieId = andere.Id });
        using var falschesDatum = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner, datum = "2027-01-15" });

        var problem = await ProblemAsync(keineKategorie);
        Assert.AreEqual("Keine Kategorie für Fahrtkosten", problem.Title);
        Assert.Contains("Stammdaten", problem.Detail!);
        Assert.AreEqual("Keine Fahrten", (await ProblemAsync(keineFahrten)).Title);
        CollectionAssert.AreEqual(new[] { "geschaeftspartnerId" }, (await ErrorsAsync(ohnePartner)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "kategorieId" }, (await ErrorsAsync(falscheKategorie)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "datum" }, (await ErrorsAsync(falschesDatum)).Keys.ToArray());
        Assert.AreEqual(JsonValueKind.Null, (await JahrAsync(books)).GetProperty("uebernahme").ValueKind);
    }

    [TestMethod]
    public async Task Transfer_WithoutVorsteuer_FeedsNoKennzahl_SoAReportedQuarterNeitherRefusesNorLocksIt()
    {
        using var gemeldet = await NewBooksAsync();
        await PostOkAsync(gemeldet.Client, gemeldet.Fahrten, ZurWiese(gemeldet, datum: "2026-03-06"));
        await ReportAsync(gemeldet, 1);
        var intoReported = await PostOkAsync(gemeldet.Client, gemeldet.Uebernahme(), new { geschaeftspartnerId = gemeldet.Partner, datum = "2026-03-31" });

        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books));
        await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        await ReportAsync(books, 4);
        var jahr = await JahrAsync(books);
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());

        Assert.AreEqual("2026-03-31", (await gemeldet.Client.GetFromJsonAsync<JsonElement>($"{gemeldet.Path}/buchungen/{intoReported.GetProperty("uebernahme").GetProperty("buchungId").GetGuid()}")).GetProperty("zahlungsdatum").GetString());
        Assert.AreEqual(("Zuruecknehmen", true), (jahr.GetProperty("uebernahme").GetProperty("ruecknahme").GetString(), jahr.GetProperty("uebernahme").GetProperty("zuruecknehmbar").GetBoolean()));
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, "Kilometergeld without Vorsteuer is part of no reported figure.");
    }

    [TestMethod]
    public async Task StornoOfTheTransferBuchung_IsRefused_AlsoOnceReported_AnExistingStornoReleasesTheYear()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books));
        var jahr = await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        var buchungId = jahr.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();

        using var zuFrueh = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{buchungId}/storno", new { datum = "2026-12-31" });
        var problem = await ProblemAsync(zuFrueh);
        Assert.AreEqual("Aus einer Jahresübernahme", problem.Title);
        Assert.Contains("„Fahrten“", problem.Detail!);

        // Reported with a UVA that still marked it (as a report made before the rule for Buchungen outside the UVA did):
        // while the year is open it is still taken back, not cancelled.
        await ReportAsync(books, 4, alle: true);
        var gemeldet = await JahrAsync(books);
        using var nochImmer = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{buchungId}/storno", new { datum = "2026-12-31" });
        Assert.AreEqual(("Zuruecknehmen", true), (gemeldet.GetProperty("uebernahme").GetProperty("ruecknahme").GetString(), gemeldet.GetProperty("uebernahme").GetProperty("zuruecknehmbar").GetBoolean()));
        Assert.AreEqual("Aus einer Jahresübernahme", (await ProblemAsync(nochImmer)).Title);

        // A Storno made under the earlier rule (docs/AENDERN-STATT-STORNO.md) stays valid and releases the year.
        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, buchungId, new DateOnly(2026, 12, 31));
        var storniert = await JahrAsync(books);
        using var freigeben = await books.Client.DeleteAsync(books.Uebernahme());
        await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books, datum: "2026-11-20"));
        var neu = await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        var alte = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");

        Assert.AreEqual("Freigeben", storniert.GetProperty("uebernahme").GetProperty("ruecknahme").GetString());
        Assert.AreEqual(HttpStatusCode.OK, freigeben.StatusCode, await freigeben.Content.ReadAsStringAsync());
        Assert.AreEqual(JsonValueKind.Object, alte.GetProperty("storniertDurch").ValueKind, "Buchung and Storno stay.");
        Assert.AreEqual(1, alte.GetProperty("belegIds").GetArrayLength(), "The PDF stays with the cancelled Buchung.");
        Assert.AreEqual("Fahrtenliste 2026 (2)", neu.GetProperty("uebernahme").GetProperty("belegnummer").GetString());
    }

    [TestMethod]
    public async Task Fahrten_OfAnotherMandant_CanNeitherBeSeenChangedNorTakenOver()
    {
        using var first = await NewBooksAsync("Mandant mit Fahrten");
        using var second = await NewBooksAsync("Mandant ohne Fahrten", alsoFor: first.User);
        using var stranger = await NewBooksAsync("Fremder Mandant");
        var created = await PostOkAsync(first.Client, first.Fahrten, ZurWiese(first));
        var id = created.GetProperty("id").GetGuid();
        var change = ZurWiese(first);
        change["version"] = 0;
        var secondFahrten = $"{second.Path}/fahrten";

        // The user of both Mandanten sees in each address only that Mandant.
        using var changeViaSecond = await first.Client.PutAsJsonAsync($"{secondFahrten}/{id}", change);
        using var deleteViaSecond = await first.Client.DeleteAsync($"{secondFahrten}/{id}");
        var listedInSecond = await first.Client.GetFromJsonAsync<JsonElement>($"{secondFahrten}?jahr=2026");

        // Someone without access to the first Mandant gets nothing at all.
        using var foreignList = await stranger.Client.GetAsync($"{first.Fahrten}?jahr=2026");
        using var foreignCreate = await stranger.Client.PostAsJsonAsync(first.Fahrten, ZurWiese(first));
        using var foreignChange = await stranger.Client.PutAsJsonAsync($"{first.Fahrten}/{id}", change);
        using var foreignDelete = await stranger.Client.DeleteAsync($"{first.Fahrten}/{id}");
        using var foreignTransfer = await stranger.Client.PostAsJsonAsync(first.Uebernahme(), new { geschaeftspartnerId = first.Partner });
        using var foreignUndo = await stranger.Client.DeleteAsync(first.Uebernahme());
        using var foreignRoutes = await stranger.Client.GetAsync($"{first.Path}/strecken");

        foreach (var response in new[] { changeViaSecond, deleteViaSecond, foreignList, foreignCreate, foreignChange, foreignDelete, foreignTransfer, foreignUndo, foreignRoutes })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
        }

        Assert.AreEqual(0, listedInSecond.GetProperty("fahrten").GetArrayLength());
        Assert.AreEqual(1, (await JahrAsync(first)).GetProperty("fahrten").GetArrayLength());
        Assert.AreEqual(JsonValueKind.Null, (await JahrAsync(first)).GetProperty("uebernahme").ValueKind);
    }

    [TestMethod]
    public async Task Fahrten_AreClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        foreach (var path in new[] { $"{books.Fahrten}?jahr=2026", $"{books.Path}/strecken" })
        {
            using var asAdmin = await admin.GetAsync(path);
            using var withoutSecondFactor = await passwordOnly.GetAsync(path);
            using var withoutSession = await anonymous.GetAsync(path);

            Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, path);
            Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode, path);
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode, path);
        }

        using var createWithoutSession = await anonymous.PostAsJsonAsync(books.Fahrten, ZurWiese(books));
        using var createPasswordOnly = await passwordOnly.PostAsJsonAsync(books.Fahrten, ZurWiese(books));
        using var transferPasswordOnly = await passwordOnly.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        using var transferAsAdmin = await admin.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        Assert.AreEqual(HttpStatusCode.Unauthorized, createWithoutSession.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, createPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, transferPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, transferAsAdmin.StatusCode);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsRoutesTripsAndTheTransferWithItsBuchung()
    {
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Fahrten, ZurWiese(books));
        var change = ZurWiese(books, mitfahrer: 1);
        change["version"] = created.GetProperty("version").GetInt32();
        using var update = await books.Client.PutAsJsonAsync($"{books.Fahrten}/{created.GetProperty("id").GetGuid()}", change);
        var weg = await PostOkAsync(books.Client, books.Fahrten, ZumElektriker(books));
        using var delete = await books.Client.DeleteAsync($"{books.Fahrten}/{weg.GetProperty("id").GetGuid()}");
        await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Partner });
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());

        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=200");

        var entries = log!.Entries.Select(entry => (entry.EntityType, entry.EntityLabel, entry.Action)).ToList();
        CollectionAssert.IsSubsetOf(
            new[]
            {
                ("Strecke", "Wohnhaus – Musterwiese", "Created"),
                ("Fahrt", "Fahrt am 12.06.2026, Überspannungsableiter eingebaut", "Created"),
                ("Fahrt", "Fahrt am 12.06.2026, Überspannungsableiter eingebaut", "Changed"),
                ("Fahrt", "Fahrt am 11.08.2026, Ersatzwechselrichter ausgesucht", "Deleted"),
                ("FahrtenJahresuebernahme", "Fahrtenliste 2026", "Created"),
                ("FahrtenJahresuebernahme", "Fahrtenliste 2026", "Deleted"),
                ("Buchung", "Fahrtenliste 2026 vom 31.12.2026", "Created"),
                ("Buchung", "Fahrtenliste 2026 vom 31.12.2026", "Deleted"),
            },
            entries);
    }
}
