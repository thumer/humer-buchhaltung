using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Buchungen through the API: the rules of entering, changing, cancelling and taking back, and who may do it. All values fictitious.</summary>
[TestClass]
public sealed class BuchungenTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with what a Buchung refers to, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Partner, Guid Ausgabe, Guid Einnahme, Guid NichtAnsetzbar, Guid Anlage) : IDisposable
    {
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
        var ausgabe = await CreateAsync(client, $"{path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true });
        var einnahme = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });
        var nichtAnsetzbar = await CreateAsync(client, $"{path}/kategorien", new
        {
            name = "Eigenleistung der Beteiligten",
            kind = "Ausgabe",
            isActive = true,
            nichtAnsetzbar = true,
            hinweis = "Eigene Arbeit wird nicht bezahlt und ist deshalb keine Ausgabe.",
        });
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true, isCustomer = true });
        var standort = await CreateAsync(client, $"{path}/standorte", new { name = "Musterwiese" });
        var anlage = await CreateAsync(client, $"{path}/anlagen", new { standortId = standort.Id, name = "PV Tracker", kind = "Photovoltaik", powerKwp = 18.4, einspeisung = "Volleinspeisung", inOperationSince = "2013-05-14" });
        return new Books(client, user, mandantId, path, partner.Id, ausgabe.Id, einnahme.Id, nichtAnsetzbar.Id, anlage.Id);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    /// <summary>An expense with two rates as on a fictitious invoice: 232,00 + 23,20 and 38,18 + 3,82.</summary>
    private static Dictionary<string, object?> Ausgabe(
        Books books,
        string belegnummer = "RE-2026-0262",
        string belegdatum = "2026-10-14",
        string? zahlungsdatum = "2026-10-20",
        string? leistungsdatum = null,
        object[]? positionen = null) =>
        new()
        {
            ["art"] = "Ausgabe",
            ["geschaeftspartnerId"] = books.Partner,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = belegdatum,
            ["leistungsdatum"] = leistungsdatum,
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = "Bank",
            ["technischeAnlageId"] = books.Anlage,
            ["positionen"] = positionen ??
            [
                new { bezeichnung = "Fehlersuche Stringausfall", kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 232.00m, umsatzsteuer = 46.40m, brutto = 278.40m },
                new { bezeichnung = "Speisen", kategorieId = books.Ausgabe, steuerschluessel = "VSt10", netto = 38.18m, umsatzsteuer = 3.82m, brutto = 42.00m, privatanteilProzent = 40m },
            ],
        };

    private static Dictionary<string, object?> Einnahme(Books books, string belegnummer = "GS-2026-0901", string? zahlungsdatum = "2026-10-12") =>
        new()
        {
            ["art"] = "Einnahme",
            ["geschaeftspartnerId"] = books.Partner,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = "2026-10-05",
            ["leistungsdatum"] = "2026-09-30",
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = "Bank",
            ["positionen"] = new object[] { new { bezeichnung = "Einspeisung September 2026", kategorieId = books.Einnahme, steuerschluessel = "RC", netto = 158.59m, umsatzsteuer = 0m, brutto = 158.59m } },
        };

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

    private static async Task<JsonElement> PutOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PutAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<ProblemDetails> ProblemOfAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static async Task<JsonElement> ListAsync(Books books, int jahr) =>
        await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}?jahr={jahr}");

    private static IEnumerable<string> Belegnummern(JsonElement list) =>
        list.GetProperty("buchungen").EnumerateArray().Select(buchung => buchung.GetProperty("belegnummer").GetString()!);

    /// <summary>
    /// Marks a quarter as reported as the UVA does: a report, and every paid Buchung of the quarter
    /// (ist-taxed, the payment decides) marked Gemeldet with it. The figures do not matter here.
    /// </summary>
    private static async Task ReportAsync(Books books, int quartal, int jahr = 2026)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldung = UvaMeldung.Create(
            Guid.CreateVersion7(),
            books.MandantId,
            jahr,
            MeldezeitraumArt.Quartal,
            quartal,
            new DateOnly(jahr, quartal * 3, 1).AddMonths(1).AddDays(9),
            [new("000", 0m), new("095", 0m)],
            0m,
            "Regelwerk 2026",
            new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
        context.Add(meldung);
        var von = meldung.Von;
        var bis = meldung.Bis;
        var buchungen = await context.Set<Buchung>()
            .Where(buchung => buchung.MandantId == books.MandantId && buchung.Status == BuchungStatus.Geprueft && buchung.Zahlungsdatum != null)
            .ToListAsync();
        foreach (var buchung in buchungen)
        {
            var stichtag = buchung.Art == BuchungArt.Einnahme || buchung.Zahlungsdatum > buchung.Belegdatum ? buchung.Zahlungsdatum!.Value : buchung.Belegdatum;
            if (von <= stichtag && stichtag <= bis)
            {
                buchung.MarkGemeldet(meldung.Id);
            }
        }

        await context.SaveChangesAsync();
    }

    [TestMethod]
    public async Task Create_IsConfirmedByThePerson_AndListedInTheYearOfItsStichtag()
    {
        using var books = await NewBooksAsync();
        var before = DateTimeOffset.UtcNow.AddMinutes(-1);

        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var in2026 = await ListAsync(books, 2026);
        var in2025 = await ListAsync(books, 2025);

        Assert.AreEqual("Geprueft", created.GetProperty("status").GetString());
        Assert.IsGreaterThan(before, created.GetProperty("confirmedAt").GetDateTimeOffset());
        Assert.AreEqual("Elektro Probe", created.GetProperty("partnerName").GetString());
        Assert.AreEqual("Manuell", created.GetProperty("herkunft").GetString());
        Assert.AreEqual("2026-10-20", created.GetProperty("stichtag").GetString(), "Ist-taxed: an expense counts when paid.");
        Assert.IsFalse(created.GetProperty("stichtagVorlaeufig").GetBoolean());
        Assert.IsFalse(created.GetProperty("gesperrt").GetBoolean());
        var positionen = created.GetProperty("positionen").EnumerateArray().ToList();
        Assert.HasCount(2, positionen);
        Assert.AreEqual("Instandhaltung", positionen[0].GetProperty("kategorieName").GetString());
        Assert.AreEqual(3.82m, positionen[1].GetProperty("umsatzsteuer").GetDecimal());
        Assert.AreEqual(40m, positionen[1].GetProperty("privatanteilProzent").GetDecimal());
        CollectionAssert.AreEqual(new[] { "RE-2026-0262" }, Belegnummern(in2026).ToArray());
        Assert.IsEmpty(Belegnummern(in2025));
        Assert.AreEqual("Istbesteuerung", in2026.GetProperty("versteuerungsart").GetString());
    }

    [TestMethod]
    public async Task Year_FollowsThePayment_AndAnUnpaidBuchungShowsItsBelegdatumAsProvisional()
    {
        using var books = await NewBooksAsync();

        await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2025-0991", belegdatum: "2025-12-20", zahlungsdatum: "2026-01-08"));
        var unpaid = await PostOkAsync(books.Client, books.Buchungen, Einnahme(books, zahlungsdatum: null));
        var in2025 = await ListAsync(books, 2025);
        var in2026 = await ListAsync(books, 2026);

        Assert.IsEmpty(Belegnummern(in2025), "Paid in January 2026: the expense belongs to 2026.");
        CollectionAssert.AreEquivalent(new[] { "RE-2025-0991", "GS-2026-0901" }, Belegnummern(in2026).ToArray());
        Assert.AreEqual("2026-10-05", unpaid.GetProperty("stichtag").GetString());
        Assert.IsTrue(unpaid.GetProperty("stichtagVorlaeufig").GetBoolean(), "Unpaid: no period yet; the Belegdatum only stands in.");
    }

    [TestMethod]
    public async Task List_WithoutOrWithAnImpossibleYear_IsRefused()
    {
        using var books = await NewBooksAsync();

        using var without = await books.Client.GetAsync(books.Buchungen);
        using var impossible = await books.Client.GetAsync($"{books.Buchungen}?jahr=1999");

        Assert.Contains("Jahr", (await ErrorsAsync(without))["jahr"][0]);
        Assert.Contains("2000", (await ErrorsAsync(impossible))["jahr"][0]);
    }

    [TestMethod]
    public async Task Input_IsChecked_AndTheAnswerSaysInGermanWhatIsWrong()
    {
        using var books = await NewBooksAsync();
        var input = Ausgabe(books, positionen: [new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 100m, umsatzsteuer = 20m, brutto = 119.99m }]);
        input["belegnummer"] = " ";

        using var response = await books.Client.PostAsJsonAsync(books.Buchungen, input);
        var errors = await ErrorsAsync(response);
        var list = await ListAsync(books, 2026);

        Assert.AreEqual("Bitte ausfüllen.", errors["belegnummer"][0]);
        Assert.Contains("ergeben nicht den Bruttobetrag", errors["positionen.0.brutto"][0]);
        Assert.IsEmpty(Belegnummern(list), "An invalid input must not be stored.");
    }

    [TestMethod]
    public async Task References_MustExistInTheOpenMandant_EvenForAUserOfBoth()
    {
        using var first = await NewBooksAsync("Erster Mandant");
        using var second = await NewBooksAsync("Zweiter Mandant", alsoFor: first.User);
        var input = Ausgabe(first, positionen: [new { kategorieId = second.Ausgabe, steuerschluessel = "VSt20", netto = 10m, umsatzsteuer = 2m, brutto = 12m }]);
        input["geschaeftspartnerId"] = second.Partner;
        input["technischeAnlageId"] = second.Anlage;

        using var response = await first.Client.PostAsJsonAsync(first.Buchungen, input);
        var errors = await ErrorsAsync(response);

        Assert.Contains("existiert in diesem Mandanten nicht", errors["geschaeftspartnerId"][0]);
        Assert.IsTrue(errors.ContainsKey("technischeAnlageId"));
        Assert.IsTrue(errors.ContainsKey("positionen.0.kategorieId"));
    }

    [TestMethod]
    public async Task KategorieAndSteuerschluessel_MustFitTheArtAndTheYear()
    {
        using var books = await NewBooksAsync();
        var input = Ausgabe(books, positionen:
        [
            new { kategorieId = books.Einnahme, steuerschluessel = "VSt20", netto = 10m, umsatzsteuer = 2m, brutto = 12m },
            new { kategorieId = books.Ausgabe, steuerschluessel = "USt20", netto = 10m, umsatzsteuer = 2m, brutto = 12m },
            new { kategorieId = books.Ausgabe, steuerschluessel = "USt0", netto = 10m, umsatzsteuer = 0m, brutto = 10m },
            new { kategorieId = books.Ausgabe, steuerschluessel = "VSt0", netto = 10m, umsatzsteuer = 1m, brutto = 11m },
        ]);

        using var response = await books.Client.PostAsJsonAsync(books.Buchungen, input);
        var errors = await ErrorsAsync(response);

        Assert.AreEqual("„Einspeisung“ passt nicht zur Art der Buchung. Bitte eine Kategorie für Ausgaben wählen.", errors["positionen.0.kategorieId"][0]);
        Assert.Contains("passt nicht zur Art der Buchung", errors["positionen.1.steuerschluessel"][0]);
        Assert.AreEqual("Den Steuerschlüssel „USt0“ gibt es im Regelwerk 2026 nicht. Bitte einen aus der Liste wählen.", errors["positionen.2.steuerschluessel"][0]);
        Assert.Contains("keine Umsatzsteuer", errors["positionen.3.umsatzsteuer"][0]);
    }

    [TestMethod]
    public async Task Steuerschluessel_OfTheYearBefore_IsTakenInThatYear()
    {
        using var books = await NewBooksAsync();
        var einnahme = Einnahme(books, "AR-2025-004", zahlungsdatum: "2025-06-03");
        einnahme["belegdatum"] = "2025-06-01";
        einnahme["positionen"] = new object[] { new { kategorieId = books.Einnahme, steuerschluessel = "USt0", netto = 900m, umsatzsteuer = 0m, brutto = 900m } };

        var created = await PostOkAsync(books.Client, books.Buchungen, einnahme);

        Assert.AreEqual("2025-06-03", created.GetProperty("stichtag").GetString());
    }

    /// <summary>The years with a rule set as the messages list them: „2025, 2026 und 2027“.</summary>
    internal static string JahreMitRegelwerk()
    {
        var jahre = HumerBuchhaltung.Domain.Regelwerk.Regelwerke.Jahre.Select(jahr => jahr.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return jahre.Count == 1 ? jahre[0] : $"{string.Join(", ", jahre.Take(jahre.Count - 1))} und {jahre[^1]}";
    }

    [TestMethod]
    public async Task PrivatanteilOnAnEinnahme_AndAYearWithoutRules_AreRefused()
    {
        using var books = await NewBooksAsync();
        var privat = Einnahme(books);
        privat["positionen"] = new object[] { new { kategorieId = books.Einnahme, steuerschluessel = "RC", netto = 10m, umsatzsteuer = 0m, brutto = 10m, privatanteilProzent = 10m } };
        var alt = Ausgabe(books, "RE-2023-1", belegdatum: "2023-03-01", zahlungsdatum: "2023-03-05");

        using var privatResponse = await books.Client.PostAsJsonAsync(books.Buchungen, privat);
        using var altResponse = await books.Client.PostAsJsonAsync(books.Buchungen, alt);

        Assert.AreEqual("Einen Privatanteil gibt es nur bei Ausgaben.", (await ErrorsAsync(privatResponse))["positionen.0.privatanteilProzent"][0]);
        Assert.AreEqual(
            $"Für das Jahr 2023 gibt es kein Regelwerk; gebucht werden kann für {JahreMitRegelwerk()}. Bitte das Datum prüfen.",
            (await ErrorsAsync(altResponse))["zahlungsdatum"][0]);
    }

    [TestMethod]
    public async Task NichtAnsetzbareKategorie_IsKeptForInformation_WithoutVorsteuer_AndRefusedWithItsHintWithVorsteuer()
    {
        using var books = await NewBooksAsync();
        var ohneVorsteuer = Ausgabe(books, positionen: [new { kategorieId = books.NichtAnsetzbar, steuerschluessel = "VSt0", netto = 400m, umsatzsteuer = 0m, brutto = 400m }]);
        var mitVorsteuer = Ausgabe(books, "RE-2026-0263", positionen: [new { kategorieId = books.NichtAnsetzbar, steuerschluessel = "VSt20", netto = 400m, umsatzsteuer = 80m, brutto = 480m }]);

        var gebucht = await PostOkAsync(books.Client, books.Buchungen, ohneVorsteuer);
        using var abgelehnt = await books.Client.PostAsJsonAsync(books.Buchungen, mitVorsteuer);

        Assert.AreEqual("Geprueft", gebucht.GetProperty("status").GetString());
        Assert.AreEqual(
            "„Eigenleistung der Beteiligten“ wird nicht angesetzt, nur zur Information erfasst: Vorsteuer gibt es daraus keine. Bitte den Steuerschlüssel „Ohne Vorsteuer“ wählen.",
            (await ErrorsAsync(abgelehnt))["positionen.0.steuerschluessel"][0]);
    }

    [TestMethod]
    public async Task SameBelegTwice_IsRefusedWithTheExistingBuchung_UnlessConfirmed()
    {
        using var books = await NewBooksAsync();
        var first = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));

        using var again = await books.Client.PostAsJsonAsync(books.Buchungen, Ausgabe(books));
        var problem = await again.Content.ReadFromJsonAsync<JsonElement>();
        var confirmed = Ausgabe(books);
        confirmed["trotzdemSpeichern"] = true;
        var anyway = await PostOkAsync(books.Client, books.Buchungen, confirmed);

        Assert.AreEqual(HttpStatusCode.Conflict, again.StatusCode);
        Assert.AreEqual(first.GetProperty("id").GetGuid(), problem.GetProperty("bestehendeBuchung").GetProperty("id").GetGuid());
        Assert.Contains("RE-2026-0262 vom 14.10.2026", problem.GetProperty("errors").GetProperty("belegnummer")[0].GetString()!);
        Assert.IsTrue(problem.GetProperty("errors").TryGetProperty("trotzdemSpeichern", out _));
        Assert.AreNotEqual(first.GetProperty("id").GetGuid(), anyway.GetProperty("id").GetGuid());
    }

    [TestMethod]
    public async Task CancelledBeleg_CanBeBookedAnew()
    {
        using var books = await NewBooksAsync();
        var first = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, first.GetProperty("id").GetGuid(), new DateOnly(2026, 11, 2), "Falscher Stundensatz");

        var anew = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));

        Assert.AreEqual("Geprueft", anew.GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Change_TakesTheVersionRead_AndRefusesAStaleOne()
    {
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var id = created.GetProperty("id").GetGuid();
        var version = created.GetProperty("version").GetInt32();
        var changed = Ausgabe(books, belegdatum: "2026-10-15");
        changed["version"] = version;

        using var first = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", changed);
        using var stale = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", changed);
        changed.Remove("version");
        using var withoutVersion = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", changed);
        var stored = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

        Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.AreEqual("Inzwischen geändert", (await stale.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
        Assert.IsTrue((await ErrorsAsync(withoutVersion)).ContainsKey("version"));
        Assert.AreEqual("2026-10-15", stored.GetProperty("belegdatum").GetString());
        Assert.AreEqual(version + 1, stored.GetProperty("version").GetInt32());
    }

    [TestMethod]
    public async Task TwoChangesAtOnce_OnlyOneWins()
    {
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var id = created.GetProperty("id").GetGuid();
        var a = Ausgabe(books, belegdatum: "2026-10-16");
        var b = Ausgabe(books, belegdatum: "2026-10-17");
        a["version"] = b["version"] = created.GetProperty("version").GetInt32();
        var responses = await Task.WhenAll(
            books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", a),
            books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", b));

        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, responses.Select(response => response.StatusCode).ToArray());
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [TestMethod]
    public async Task Storno_OfABuchungOfAClosedYear_NegatesTheOriginalInTheOpenYear_AndBothPointAtEachOther()
    {
        // Arrange: a Buchung of 2025, and 2025 closed – the one case the books still cancel.
        using var books = await NewBooksAsync();
        var original = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2025-0262", belegdatum: "2025-10-14", zahlungsdatum: "2025-10-20"));
        var id = original.GetProperty("id").GetGuid();
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2025);

        var storno = await PostOkAsync(books.Client, $"{books.Buchungen}/{id}/storno", new { datum = "2026-11-02", begruendung = "Falscher Stundensatz verrechnet" });
        var reread = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");
        using var twice = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{id}/storno", new { datum = "2026-11-03" });
        using var ofStorno = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{storno.GetProperty("id").GetGuid()}/storno", new { datum = "2026-11-03" });
        var changeStorno = Ausgabe(books, "RE-2025-0262");
        changeStorno["version"] = storno.GetProperty("version").GetInt32();
        using var changed = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{storno.GetProperty("id").GetGuid()}", changeStorno);

        Assert.AreEqual(id, storno.GetProperty("stornoVonId").GetGuid());
        Assert.AreEqual(-278.40m, storno.GetProperty("positionen")[0].GetProperty("brutto").GetDecimal());
        Assert.AreEqual("2026-11-02", storno.GetProperty("stichtag").GetString(), "The original was paid, so the Storno counts as paid on its day.");
        Assert.AreEqual(id, storno.GetProperty("original").GetProperty("id").GetGuid());
        Assert.AreEqual("2026-11-02", reread.GetProperty("storniertDurch").GetProperty("datum").GetString());
        Assert.AreEqual(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.AreEqual("Schon storniert", (await twice.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
        Assert.AreEqual(HttpStatusCode.Conflict, ofStorno.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [TestMethod]
    public async Task ReportedPeriod_TakesNewChangedAndDeletedBuchungen_AndRefusesTheStornoWhileTheYearIsOpen()
    {
        // Arrange: Q3 reported, one Buchung in it and one in Q4.
        using var books = await NewBooksAsync();
        var inQ3 = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0231", belegdatum: "2026-09-24", zahlungsdatum: "2026-09-30"));
        var inQ4 = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0300", belegdatum: "2026-10-24", zahlungsdatum: "2026-10-30"));
        await ReportAsync(books, 3);
        var q3Id = inQ3.GetProperty("id").GetGuid();
        var reported = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{q3Id}");

        // Act
        using var storno = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{q3Id}/storno", new { datum = "2026-11-05" });
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0232", belegdatum: "2026-09-01", zahlungsdatum: "2026-09-02"));
        var change = Ausgabe(books, "RE-2026-0231", belegdatum: "2026-09-24", zahlungsdatum: "2026-09-29");
        change["version"] = reported.GetProperty("version").GetInt32();
        using var changeInside = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{q3Id}", change);
        var moveInto = Ausgabe(books, "RE-2026-0300", belegdatum: "2026-09-24", zahlungsdatum: "2026-09-29");
        moveInto["version"] = inQ4.GetProperty("version").GetInt32();
        using var changeInto = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{inQ4.GetProperty("id").GetGuid()}", moveInto);
        var list = await ListAsync(books, 2026);
        var changedVersion = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{q3Id}")).GetProperty("version").GetInt32();
        using var delete = await books.Client.DeleteAsync($"{books.Buchungen}/{q3Id}?version={changedVersion}");

        // Assert: „Gemeldet“ is an information, no lock; the Storno is no longer the way while the year is open.
        Assert.AreEqual("Ändern statt stornieren", (await ProblemOfAsync(storno, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual("3. Quartal 2026", created.GetProperty("gemeldetIn").GetString(), "Counts in Q3 by its dates – a difference to the report.");
        Assert.AreEqual(HttpStatusCode.OK, changeInside.StatusCode, await changeInside.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.OK, changeInto.StatusCode, await changeInto.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode, await delete.Content.ReadAsStringAsync());
        var q3Row = list.GetProperty("buchungen").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == q3Id);
        Assert.IsFalse(q3Row.GetProperty("gesperrt").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, q3Row.GetProperty("sperrgrund").ValueKind);
        Assert.AreEqual(("Gemeldet", "3. Quartal 2026"), (q3Row.GetProperty("status").GetString(), q3Row.GetProperty("gemeldetIn").GetString()));
        Assert.AreEqual("3. Quartal 2026", list.GetProperty("gemeldeteZeitraeume")[0].GetProperty("bezeichnung").GetString());
    }

    [TestMethod]
    public async Task ClosedYear_RefusesNewChangedDeletedAndCancelledInTheOpenYear_WithASentenceSayingWhatWorksInstead()
    {
        // Arrange: a reported Buchung of 2025, then 2025 closed.
        using var books = await NewBooksAsync();
        var in2025 = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2025-0231", belegdatum: "2025-09-24", zahlungsdatum: "2025-09-30"));
        await ReportAsync(books, 3, 2025);
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2025);
        var id = in2025.GetProperty("id").GetGuid();
        var stored = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

        // Act
        using var create = await books.Client.PostAsJsonAsync(books.Buchungen, Ausgabe(books, "RE-2025-0232", belegdatum: "2025-09-01", zahlungsdatum: "2025-09-02"));
        var change = Ausgabe(books, "RE-2025-0231", belegdatum: "2025-09-24", zahlungsdatum: "2025-09-29");
        change["version"] = stored.GetProperty("version").GetInt32();
        using var changed = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", change);
        using var delete = await books.Client.DeleteAsync($"{books.Buchungen}/{id}?version={stored.GetProperty("version").GetInt32()}");
        var unchanged = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

        // Assert
        foreach (var refused in new[] { create, changed, delete })
        {
            Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode, refused.RequestMessage?.Method.ToString());
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "Das Jahr 2025 ist abgeschlossen. Dort wird nichts mehr gebucht, geändert oder gelöscht.");
        }

        Assert.IsTrue(stored.GetProperty("gesperrt").GetBoolean());
        StringAssert.Contains(stored.GetProperty("sperrgrund").GetString(), "2025");
        Assert.AreEqual(2025, stored.GetProperty("abgeschlossenIn").GetInt32());
        Assert.AreEqual("2025-09-30", unchanged.GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task Delete_TakesBackAFreshEntry_ButNotOneThatIsCancelled()
    {
        using var books = await NewBooksAsync();
        var fresh = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0401"));
        var cancelled = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0402"));
        var cancelledId = cancelled.GetProperty("id").GetGuid();
        var stornoId = await Bestandsdaten.StornoAsync(s_factory, books.MandantId, cancelledId, new DateOnly(2026, 11, 2));
        var freshId = fresh.GetProperty("id").GetGuid();

        using var stale = await books.Client.DeleteAsync($"{books.Buchungen}/{freshId}?version=99");
        using var delete = await books.Client.DeleteAsync($"{books.Buchungen}/{freshId}?version={fresh.GetProperty("version").GetInt32()}");
        using var gone = await books.Client.GetAsync($"{books.Buchungen}/{freshId}");
        using var deleteCancelled = await books.Client.DeleteAsync($"{books.Buchungen}/{cancelledId}");
        using var deleteStorno = await books.Client.DeleteAsync($"{books.Buchungen}/{stornoId}");

        Assert.AreEqual(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, deleteCancelled.StatusCode);
        var problem = (await deleteCancelled.Content.ReadFromJsonAsync<ProblemDetails>())!;
        Assert.AreEqual("Nicht zu löschen", problem.Title, "Its Storno is deleted first.");
        StringAssert.Contains(problem.Detail, "Storno");
        Assert.AreEqual(HttpStatusCode.OK, deleteStorno.StatusCode, "An existing Storno of an open year can be removed; the original is then changed or deleted instead.");
    }

    [TestMethod]
    public async Task Buchungen_OfAnotherMandant_CanNeitherBeSeenChangedCancelledNorDeleted()
    {
        using var first = await NewBooksAsync("Mandant mit Buchung");
        using var second = await NewBooksAsync("Mandant ohne Buchung", alsoFor: first.User);
        using var stranger = await NewBooksAsync("Fremder Mandant");
        var created = await PostOkAsync(first.Client, first.Buchungen, Ausgabe(first));
        var id = created.GetProperty("id").GetGuid();
        var change = Ausgabe(first);
        change["version"] = created.GetProperty("version").GetInt32();

        // The user of both Mandanten sees in each address only that Mandant.
        using var viaSecond = await first.Client.GetAsync($"{second.Buchungen}/{id}");
        using var changeViaSecond = await first.Client.PutAsJsonAsync($"{second.Buchungen}/{id}", change);
        using var stornoViaSecond = await first.Client.PostAsJsonAsync($"{second.Buchungen}/{id}/storno", new { datum = "2026-11-02" });
        using var deleteViaSecond = await first.Client.DeleteAsync($"{second.Buchungen}/{id}");
        var listedInSecond = await ListAsync(second, 2026);

        // Someone without access to the first Mandant gets nothing at all.
        using var foreignList = await stranger.Client.GetAsync($"{first.Buchungen}?jahr=2026");
        using var foreignGet = await stranger.Client.GetAsync($"{first.Buchungen}/{id}");
        using var foreignCreate = await stranger.Client.PostAsJsonAsync(first.Buchungen, Ausgabe(first, "RE-FREMD-1"));
        using var foreignStorno = await stranger.Client.PostAsJsonAsync($"{first.Buchungen}/{id}/storno", new { datum = "2026-11-02" });
        using var foreignDelete = await stranger.Client.DeleteAsync($"{first.Buchungen}/{id}");
        using var stillThere = await first.Client.GetAsync($"{first.Buchungen}/{id}");

        foreach (var response in new[] { viaSecond, changeViaSecond, stornoViaSecond, deleteViaSecond, foreignList, foreignGet, foreignCreate, foreignStorno, foreignDelete })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
        }

        Assert.IsEmpty(Belegnummern(listedInSecond));
        Assert.AreEqual(HttpStatusCode.OK, stillThere.StatusCode);
        Assert.IsNull((await stillThere.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("original").GetString());
    }

    [TestMethod]
    public async Task Buchungen_AreClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        foreach (var path in new[] { $"{books.Buchungen}?jahr=2026", $"{books.Buchungen}/{created.GetProperty("id").GetGuid()}", "/api/regelwerke" })
        {
            using var asAdmin = await admin.GetAsync(path);
            using var withoutSecondFactor = await passwordOnly.GetAsync(path);
            using var withoutSession = await anonymous.GetAsync(path);

            if (path.StartsWith(books.Path, StringComparison.Ordinal))
            {
                Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, path);
            }

            Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode, path);
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode, path);
        }

        using var createWithoutSession = await anonymous.PostAsJsonAsync(books.Buchungen, Ausgabe(books, "RE-ANONYM"));
        using var createPasswordOnly = await passwordOnly.PostAsJsonAsync(books.Buchungen, Ausgabe(books, "RE-HALB"));
        Assert.AreEqual(HttpStatusCode.Unauthorized, createWithoutSession.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, createPasswordOnly.StatusCode);
    }

    [TestMethod]
    public async Task EaJahrAndEinordnung_AreClosedToOtherMandanten_AdministratorsWithoutAccess_PasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        using var stranger = await NewBooksAsync("Fremder Mandant");
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var eaJahr = $"{books.Buchungen}/{created.GetProperty("id").GetGuid()}/ea-jahr";
        var einordnung = $"{books.Buchungen}/einordnung";
        var jahrBody = new { jahr = (int?)null, version = created.GetProperty("version").GetInt32() };
        var frageBody = new { art = "Ausgabe", belegdatum = "2026-10-14" };

        foreach (var (client, erwartet) in new[] { (stranger.Client, HttpStatusCode.NotFound), (admin, HttpStatusCode.NotFound), (passwordOnly, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
        {
            using var put = await client.PutAsJsonAsync(eaJahr, jahrBody);
            using var post = await client.PostAsJsonAsync(einordnung, frageBody);
            Assert.AreEqual(erwartet, put.StatusCode, "ea-jahr");
            Assert.AreEqual(erwartet, post.StatusCode, "einordnung");
        }
    }
    [TestMethod]
    public async Task ChangeLog_RecordsEnteringChangingAndDeleting_AlsoOfAReportedBuchung()
    {
        // Arrange: one Buchung changed after its quarter was reported and then deleted, one taken back fresh.
        using var books = await NewBooksAsync();
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0501", belegdatum: "2026-09-14", zahlungsdatum: "2026-09-20"));
        var id = created.GetProperty("id").GetGuid();
        await ReportAsync(books, 3);
        var reported = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

        // Act
        var change = Ausgabe(books, "RE-2026-0501", belegdatum: "2026-09-15", zahlungsdatum: "2026-09-20");
        change["version"] = reported.GetProperty("version").GetInt32();
        var changed = await PutOkAsync(books.Client, $"{books.Buchungen}/{id}", change);
        using var deleteReported = await books.Client.DeleteAsync($"{books.Buchungen}/{id}?version={changed.GetProperty("version").GetInt32()}");
        var fresh = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, "RE-2026-0502"));
        using var delete = await books.Client.DeleteAsync($"{books.Buchungen}/{fresh.GetProperty("id").GetGuid()}");

        // Assert: the change log is the trace of what changed after the report.
        Assert.AreEqual(HttpStatusCode.OK, deleteReported.StatusCode, await deleteReported.Content.ReadAsStringAsync());
        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=200");
        var buchungen = log!.Entries.Where(entry => entry.EntityType == nameof(Buchung)).ToList();
        Assert.AreEqual(2, buchungen.Count(entry => entry.Action == "Created"));
        Assert.IsTrue(buchungen.Any(entry => entry.Action == "Changed" && entry.EntityLabel == "RE-2026-0501 vom 15.09.2026"));
        Assert.IsTrue(buchungen.Any(entry => entry.Action == "Deleted" && entry.EntityLabel == "RE-2026-0501 vom 15.09.2026"));
        Assert.IsTrue(buchungen.Any(entry => entry.Action == "Deleted" && entry.EntityLabel.StartsWith("RE-2026-0502", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task DemoMode_GivesTheDemoMandantABusinessYear_ThroughTheSameService()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var own = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");

        var list = await demo.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom.Id}/buchungen?jahr=2026");
        var rows = list.GetProperty("buchungen").EnumerateArray().ToList();

        Assert.HasCount(56, rows, "With the credit for December 2025 paid in January, a geringwertiges Wirtschaftsgut, an innergemeinschaftlicher Erwerb, own work kept for information, the Einnahme of the open invoice 202601 and the repair booked twice (docs/DOPPELTE.md).");
        Assert.IsTrue(rows.All(row => row.GetProperty("status").GetString() is "Geprueft" or "Gemeldet"));
        Assert.IsTrue(rows.Where(row => row.GetProperty("status").GetString() == "Gemeldet").All(row => string.CompareOrdinal(row.GetProperty("stichtag").GetString(), "2026-10-01") < 0), "Q1 to Q3 are reported.");
        var storno = rows.Single(row => row.GetProperty("stornoVonId").ValueKind == JsonValueKind.String);
        Assert.AreEqual("RE-2026-0231", storno.GetProperty("original").GetProperty("belegnummer").GetString());
        Assert.AreEqual(3, rows.Count(row => row.GetProperty("stichtagVorlaeufig").GetBoolean()), "One phone bill, the invoice 202601 and the repair booked again from its invoice are still unpaid.");
        Assert.IsTrue(rows.Any(row => row.GetProperty("positionen").GetArrayLength() == 2 && row.GetProperty("belegnummer").GetString() == "Bon 2026-1008-17"));
        Assert.IsFalse(rows.Any(row => row.GetProperty("nachgeholtIn").ValueKind == JsonValueKind.String), "No Vorsteuer is caught up any more (docs/AENDERN-STATT-STORNO.md).");
        var geaendert = rows.Single(row => row.GetProperty("belegnummer").GetString() == "MR-26-014");
        Assert.AreEqual(("Gemeldet", false, true), (geaendert.GetProperty("status").GetString(), geaendert.GetProperty("gesperrt").GetBoolean(), geaendert.GetProperty("uva").GetProperty("weichtAb").GetBoolean()), "Changed after the report of Q2: still reported, changeable, and it says it differs.");
    }

    private static async Task<Guid> UploadBelegAsync(Books books, string marker)
    {
        using var response = await BelegeTests.UploadAsync(books.Client, books.Path, TestFiles.Pdf(marker), $"{marker}.pdf");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;
    }

    private static async Task<BelegeTests.BelegBody> BelegAsync(Books books, Guid id) =>
        (await books.Client.GetFromJsonAsync<BelegeTests.BelegBody>($"{books.Path}/belege/{id}"))!;

    private static Dictionary<string, object?> MitBelegen(Dictionary<string, object?> eingabe, params Guid[] belegIds)
    {
        eingabe["belegIds"] = belegIds;
        return eingabe;
    }

    [TestMethod]
    public async Task Create_WithBelegIds_LaysTheWaitingBelegeToTheNewBuchung_InOneStep()
    {
        using var books = await NewBooksAsync();
        var rechnung = await UploadBelegAsync(books, "Rechnung RE-2026-0262");
        var lieferschein = await UploadBelegAsync(books, "Lieferschein LS-88");

        var created = await PostOkAsync(books.Client, books.Buchungen, MitBelegen(Ausgabe(books), rechnung, lieferschein, rechnung));
        var id = created.GetProperty("id").GetGuid();
        var offen = await books.Client.GetFromJsonAsync<BelegeTests.BelegBody[]>($"{books.Path}/belege?filter=Offen");

        CollectionAssert.AreEquivalent(new[] { rechnung, lieferschein }, created.GetProperty("belegIds").EnumerateArray().Select(entry => entry.GetGuid()).ToArray());
        Assert.AreEqual(id, (await BelegAsync(books, rechnung)).BuchungId);
        Assert.AreEqual("Zugeordnet", (await BelegAsync(books, lieferschein)).Zustand);
        Assert.IsEmpty(offen!, "Both left the Belegprüfung.");
    }

    [TestMethod]
    public async Task Delete_OfAReportedBuchung_LetsItsBelegWaitAgain_AndKeepsItFromBeingDeletedForGood()
    {
        // Arrange: an invoice of August with its Beleg, Q3 reported.
        using var books = await NewBooksAsync();
        var beleg = await UploadBelegAsync(books, "Rechnung RE-2026-0810");
        var created = await PostOkAsync(books.Client, books.Buchungen, MitBelegen(Ausgabe(books, "RE-2026-0810", "2026-08-10", "2026-08-14"), beleg));
        var id = created.GetProperty("id").GetGuid();
        await ReportAsync(books, 3);
        var reported = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}/{id}");

        // Act
        using var delete = await books.Client.DeleteAsync($"{books.Buchungen}/{id}?version={reported.GetProperty("version").GetInt32()}");
        var danach = await BelegAsync(books, beleg);
        var offen = await books.Client.GetFromJsonAsync<BelegeTests.BelegBody[]>($"{books.Path}/belege?filter=Offen");
        using var endgueltig = await books.Client.DeleteAsync($"{books.Path}/belege/{beleg}");

        // Assert
        Assert.AreEqual("Gemeldet", reported.GetProperty("status").GetString());
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode, await delete.Content.ReadAsStringAsync());
        Assert.AreEqual(("Offen", (Guid?)null), (danach.Zustand, danach.BuchungId), "The Beleg waits for a Buchung again.");
        Assert.IsTrue(offen!.Any(entry => entry.Id == beleg));
        Assert.AreEqual(HttpStatusCode.Conflict, endgueltig.StatusCode, "It once proved a reported Buchung: never deleted for good.");
    }

    [TestMethod]
    public async Task Create_WithABelegOfAnotherMandant_IsRefused_AndSavesNothing()
    {
        using var books = await NewBooksAsync();
        using var other = await NewBooksAsync("Fremde Muster KG");
        var fremd = await UploadBelegAsync(other, "Fremde Rechnung FR-1");
        var eigen = await UploadBelegAsync(books, "Eigene Rechnung ER-1");

        using var response = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books), eigen, fremd));
        var errors = await ErrorsAsync(response);

        Assert.IsTrue(errors.ContainsKey("belegIds"));
        Assert.IsEmpty(Belegnummern(await ListAsync(books, 2026)));
        Assert.AreEqual("Offen", (await BelegAsync(books, eigen)).Zustand, "Nothing half done: the own Beleg still waits.");
        Assert.AreEqual("Offen", (await BelegAsync(other, fremd)).Zustand);
        Assert.IsNull((await BelegAsync(other, fremd)).BuchungId);
    }

    [TestMethod]
    public async Task Create_WithADiscardedBeleg_IsRefused_UntilItIsRestored()
    {
        using var books = await NewBooksAsync();
        var beleg = await UploadBelegAsync(books, "Kassenbon 4711");
        using (var discard = await books.Client.PostAsync($"{books.Path}/belege/{beleg}/discard", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, discard.StatusCode);
        }

        using var refused = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books), beleg));
        var errors = await ErrorsAsync(refused);
        using (var restore = await books.Client.PostAsync($"{books.Path}/belege/{beleg}/restore", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, restore.StatusCode);
        }

        var created = await PostOkAsync(books.Client, books.Buchungen, MitBelegen(Ausgabe(books), beleg));

        Assert.Contains("verworfen", errors["belegIds"].Single());
        Assert.AreEqual(created.GetProperty("id").GetGuid(), (await BelegAsync(books, beleg)).BuchungId);
    }

    [TestMethod]
    public async Task Beleg_OfALohnzettel_IsNeitherBookedNorLaidToABuchung_UntilItIsTakenOutOfTheLohnzettel()
    {
        using var books = await NewBooksAsync();
        var beleg = await UploadBelegAsync(books, "Lohnzettel 2025");
        var buchung = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books, belegnummer: "RE-2026-0100"));
        var lohnzettel = await PostOkAsync(books.Client, $"{books.Path}/lohnzettel", LohnzettelTests.Arbeitgeber(belegId: beleg));

        using var refused = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books), beleg));
        var errors = await ErrorsAsync(refused);
        using var link = await books.Client.PutAsJsonAsync($"{books.Path}/belege/{beleg}/buchung", new { buchungId = buchung.GetProperty("id").GetGuid() });
        var linkProblem = await link.Content.ReadFromJsonAsync<ProblemDetails>();
        using (var delete = await books.Client.DeleteAsync($"{books.Path}/lohnzettel/{lohnzettel.GetProperty("id").GetGuid()}"))
        {
            Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        }

        // The same amount, partner and dates as the first one: confirmed as another business case.
        var anderer = MitBelegen(Ausgabe(books), beleg);
        anderer["trotzdemSpeichern"] = true;
        var created = await PostOkAsync(books.Client, books.Buchungen, anderer);

        Assert.Contains("Lohnzettel", errors["belegIds"].Single());
        Assert.AreEqual(HttpStatusCode.Conflict, link.StatusCode);
        Assert.Contains("Lohnzettel", linkProblem!.Detail!);
        Assert.AreEqual(created.GetProperty("id").GetGuid(), (await BelegAsync(books, beleg)).BuchungId, "Freed, it is booked like any waiting Beleg.");
    }

    [TestMethod]
    public async Task Create_WithABelegOfAnotherBuchung_OrAnUnknownOne_IsRefused_AndTheBelegStaysWhereItIs()
    {
        using var books = await NewBooksAsync();
        var beleg = await UploadBelegAsync(books, "Rechnung RE-2026-0300");
        var first = await PostOkAsync(books.Client, books.Buchungen, MitBelegen(Ausgabe(books, "RE-2026-0300"), beleg));

        using var again = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books, "RE-2026-0301"), beleg));
        using var unknown = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books, "RE-2026-0302"), Guid.CreateVersion7()));
        using var tooMany = await books.Client.PostAsJsonAsync(books.Buchungen, MitBelegen(Ausgabe(books, "RE-2026-0303"), [.. Enumerable.Range(0, 21).Select(_ => Guid.CreateVersion7())]));

        Assert.Contains("anderen Buchung", (await ErrorsAsync(again))["belegIds"].Single());
        Assert.Contains("nicht (mehr)", (await ErrorsAsync(unknown))["belegIds"].Single());
        Assert.IsTrue((await ErrorsAsync(tooMany)).ContainsKey("belegIds"));
        Assert.AreEqual(first.GetProperty("id").GetGuid(), (await BelegAsync(books, beleg)).BuchungId);
        CollectionAssert.AreEqual(new[] { "RE-2026-0300" }, Belegnummern(await ListAsync(books, 2026)).ToArray());
    }

    [TestMethod]
    public async Task Update_WithBelegIds_IsRefused_BecauseBelegeOfABuchungAreLaidOneByOne()
    {
        using var books = await NewBooksAsync();
        var beleg = await UploadBelegAsync(books, "Nachgereichte Rechnung NR-5");
        var created = await PostOkAsync(books.Client, books.Buchungen, Ausgabe(books));
        var change = MitBelegen(Ausgabe(books), beleg);
        change["version"] = created.GetProperty("version").GetInt32();

        using var response = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{created.GetProperty("id").GetGuid()}", change);

        Assert.IsTrue((await ErrorsAsync(response)).ContainsKey("belegIds"));
        Assert.AreEqual("Offen", (await BelegAsync(books, beleg)).Zustand);
    }

    [TestMethod]
    public async Task Betraege_AreCalculatedByTheRuleSetOfTheYear_OnlyWithACompleteSession()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var _ = client;
        using var anonymous = s_factory.CreateWebClient();
        var anfrage = new
        {
            positionen = new object[]
            {
                new { steuerschluessel = "VSt20", betragsart = "Brutto", betrag = 278.40m },
                new { steuerschluessel = "VSt10", betragsart = "Netto", betrag = 38.18m, privatanteilProzent = 40m },
                new { steuerschluessel = "VSt20", betragsart = "Brutto" },
            },
        };

        var antwort = await PostOkAsync(client, "/api/regelwerke/2026/betraege", anfrage);
        using var withoutRules = await client.PostAsJsonAsync("/api/regelwerke/2023/betraege", anfrage);
        using var tooMany = await client.PostAsJsonAsync("/api/regelwerke/2026/betraege", new { positionen = Enumerable.Repeat(new { steuerschluessel = "VSt20" }, 101) });
        using var withoutSession = await anonymous.PostAsJsonAsync("/api/regelwerke/2026/betraege", anfrage);

        var positionen = antwort.GetProperty("positionen");
        Assert.AreEqual(46.40m, positionen[0].GetProperty("umsatzsteuer").GetDecimal());
        Assert.AreEqual(42.00m, positionen[1].GetProperty("brutto").GetDecimal());
        Assert.AreEqual(2.29m, positionen[1].GetProperty("abziehbareVorsteuer").GetDecimal());
        Assert.AreEqual(JsonValueKind.Null, positionen[2].ValueKind);
        Assert.AreEqual(320.40m, antwort.GetProperty("summe").GetProperty("brutto").GetDecimal());
        Assert.AreEqual(HttpStatusCode.NotFound, withoutRules.StatusCode);
        Assert.IsTrue((await ErrorsAsync(tooMany)).ContainsKey("positionen"));
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
    }

    [TestMethod]
    public async Task Regelwerke_GiveTheSteuerschluesselOfEachYear_InTheShapeOfTheBuchungForm_AndNoYearOnItsOwn()
    {
        var (client, _) = await s_factory.SignInNewUserAsync();
        using var _ = client;

        var regelwerke = await client.GetFromJsonAsync<JsonElement[]>("/api/regelwerke");
        using var singleYear = await client.GetAsync("/api/regelwerke/2026");

        var regelwerk = regelwerke!.Single(entry => entry.GetProperty("jahr").GetInt32() == 2026);
        var codes = regelwerk.GetProperty("steuerschluessel").EnumerateArray().Select(key => key.GetProperty("code").GetString()).ToArray();
        CollectionAssert.AreEqual(new[] { "USt20", "USt10", "RC", "KU", "EVohneUSt", "EVUSt20", "VSt20", "VSt10", "VSt0", "IGE20" }, codes);
        var vst20 = regelwerk.GetProperty("steuerschluessel")[6];
        Assert.AreEqual("Ausgabe", vst20.GetProperty("art").GetString());
        Assert.AreEqual(20m, vst20.GetProperty("satzProzent").GetDecimal());
        Assert.IsTrue(vst20.GetProperty("vorsteuerabzug").GetBoolean());
        Assert.IsFalse(string.IsNullOrWhiteSpace(vst20.GetProperty("erklaerung").GetString()));
        var kostenart = regelwerk.GetProperty("nichtAnsetzbareKostenarten")[0];
        Assert.IsFalse(string.IsNullOrWhiteSpace(kostenart.GetProperty("hinweis").GetString()));
        Assert.AreEqual(HttpStatusCode.NotFound, singleYear.StatusCode, "One endpoint gives all years; there is no second one per year.");
    }
}
