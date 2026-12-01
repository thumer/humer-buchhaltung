using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The UVA through the API: the figures of a period from its Buchungen, reporting, the Berichtigung
/// with its difference, and who may do it. Today is fixed to Monday, 30 November 2026, so that the
/// third quarter is over and the fourth is running. All values fictitious.
/// </summary>
[TestClass]
public sealed class UvaTests
{
    private static readonly DateTimeOffset Today = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with a Steuerprofil and what a Buchung refers to, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Partner, Guid Ausgabe, Guid Einnahme) : IDisposable
    {
        public string Buchungen => $"{Path}/buchungen";

        public string Uva => $"{Path}/uva";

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
                services.AddSingleton<TimeProvider>(new FixedTime(Today));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Books> NewBooksAsync(string uvaZeitraum = "Quartal", string versteuerungsart = "Istbesteuerung", string name = "Sonnenstrom Muster")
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
            uvaZeitraum,
            versteuerungsart,
        });
        var ausgabe = await CreateAsync(client, $"{path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true });
        var einnahme = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true, isCustomer = true });
        return new Books(client, user, mandantId, path, partner.Id, ausgabe.Id, einnahme.Id);
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static object Position(Guid kategorie, string text, string schluessel, decimal netto, decimal steuer, decimal? privatanteil = null) =>
        new { bezeichnung = text, kategorieId = kategorie, steuerschluessel = schluessel, netto, umsatzsteuer = steuer, brutto = netto + steuer, privatanteilProzent = privatanteil };

    private static Dictionary<string, object?> Eingabe(
        Books books,
        string art,
        string belegnummer,
        string belegdatum,
        string? zahlungsdatum,
        string? leistungsdatum = null,
        params object[] positionen) =>
        new()
        {
            ["art"] = art,
            ["geschaeftspartnerId"] = books.Partner,
            ["belegnummer"] = belegnummer,
            ["belegdatum"] = belegdatum,
            ["leistungsdatum"] = leistungsdatum,
            ["zahlungsdatum"] = zahlungsdatum,
            ["zahlungsweg"] = "Bank",
            ["positionen"] = positionen,
        };

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static JsonElement Kennzahl(JsonElement kennzahlen, string nummer) =>
        kennzahlen.EnumerateArray().Single(kennzahl => kennzahl.GetProperty("nummer").GetString() == nummer);

    private static decimal Betrag(JsonElement uva, string nummer, string liste = "kennzahlen") =>
        Kennzahl(uva.GetProperty(liste), nummer).GetProperty("betrag").GetDecimal();

    private static decimal? Steuer(JsonElement uva, string nummer, string liste = "kennzahlen") =>
        Kennzahl(uva.GetProperty(liste), nummer).GetProperty("steuer") is { ValueKind: JsonValueKind.Number } steuer ? steuer.GetDecimal() : null;

    /// <summary>
    /// A worked third quarter of a PV-Firma, ist-taxed: two feed-in credit notes under reverse charge,
    /// a sale at 20 %, a rent at 10 %, a repair, a phone bill with 40 % private use, a meal at 10 %,
    /// insurance without tax, and an invoice that is cancelled in October. Plus what lies around it:
    /// an unpaid invoice of September and a credit note for September paid in October.
    /// </summary>
    private static async Task<(Guid Storniert, Guid Unbezahlt, Guid Oktober)> WorkedQuarterAsync(Books books)
    {
        var e = books.Einnahme;
        var a = books.Ausgabe;
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0701", "2026-08-05", "2026-08-12", "2026-07-31", Position(e, "Einspeisung Juli 2026", "RC", 245.76m, 0m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0801", "2026-09-05", "2026-09-12", "2026-08-31", Position(e, "Einspeisung August 2026", "RC", 198.40m, 0m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "AR-2026-001", "2026-09-02", "2026-09-09", null, Position(e, "Verkauf Altgerät Wechselrichter", "USt20", 150.00m, 30.00m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "AR-2026-002", "2026-07-01", "2026-07-20", null, Position(e, "Vermietung Stellfläche", "USt10", 80.00m, 8.00m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "WR-2026-117", "2026-07-14", "2026-07-28", null, Position(a, "Wartung Wechselrichter", "VSt20", 380.00m, 76.00m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "MF-7714", "2026-07-31", "2026-08-14", null, Position(a, "Mobilfunk Juli 2026", "VSt20", 59.85m, 11.97m, 40m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "Bon 2026-0808-3", "2026-08-08", "2026-08-08", null, Position(a, "Arbeitsessen", "VSt10", 38.18m, 3.82m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "HP-2026-3", "2026-07-01", "2026-07-01", null, Position(a, "Betriebshaftpflicht 3. Quartal", "VSt0", 89.40m, 0m)));
        var falsch = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0231", "2026-09-10", "2026-09-15", null, Position(a, "Fehlersuche Stringausfall", "VSt20", 260.00m, 52.00m)));
        var storniert = falsch.GetProperty("id").GetGuid();
        await PostOkAsync(books.Client, $"{books.Buchungen}/{storniert}/storno", new { datum = "2026-10-14", begruendung = "Falscher Stundensatz" });
        var unbezahlt = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0240", "2026-09-25", null, null, Position(a, "Steckverbinder MC4", "VSt20", 100.00m, 20.00m)));
        var oktober = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0901", "2026-09-30", "2026-10-12", "2026-09-30", Position(e, "Einspeisung September 2026", "RC", 112.37m, 0m)));
        return (storniert, unbezahlt.GetProperty("id").GetGuid(), oktober.GetProperty("id").GetGuid());
    }

    [TestMethod]
    public async Task WorkedQuarter_GivesEveryKennzahlToTheCent_WithTheItemsBehindIt()
    {
        using var books = await NewBooksAsync();
        var (storniert, unbezahlt, _) = await WorkedQuarterAsync(books);

        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");

        CollectionAssert.AreEqual(
            new[] { "000", "001", "021", "022", "029", "070", "072", "060", "065", "067", "090", "095" },
            q3.GetProperty("kennzahlen").EnumerateArray().Select(kennzahl => kennzahl.GetProperty("nummer").GetString()).ToArray(),
            "All Kennzahlen of the form, in its order.");
        Assert.AreEqual(674.16m, Betrag(q3, "000"));
        Assert.AreEqual(444.16m, Betrag(q3, "021"), "Reverse charge: the feed-in is taken out again.");
        Assert.AreEqual(150.00m, Betrag(q3, "022"));
        Assert.AreEqual(30.00m, Steuer(q3, "022"));
        Assert.AreEqual(80.00m, Betrag(q3, "029"));
        Assert.AreEqual(8.00m, Steuer(q3, "029"));
        Assert.AreEqual(139.00m, Betrag(q3, "060"), "76,00 + 7,18 (60 % of 11,97) + 3,82 + 52,00; insurance has none.");
        Assert.AreEqual(-101.00m, Betrag(q3, "095"));
        Assert.IsNull(Steuer(q3, "000"));
        Assert.AreEqual("Guthaben", q3.GetProperty("ergebnis").GetProperty("art").GetString());
        Assert.AreEqual(101.00m, q3.GetProperty("ergebnis").GetProperty("betrag").GetDecimal());
        Assert.AreEqual("Regelwerk 2026", q3.GetProperty("regelwerk").GetString());

        var vorsteuer = Kennzahl(q3.GetProperty("kennzahlen"), "060").GetProperty("posten").EnumerateArray().ToList();
        Assert.HasCount(4, vorsteuer);
        var handy = vorsteuer.Single(posten => posten.GetProperty("belegnummer").GetString() == "MF-7714");
        Assert.AreEqual(7.18m, handy.GetProperty("betrag").GetDecimal());
        Assert.AreEqual("Elektro Probe", handy.GetProperty("partnerName").GetString());
        Assert.AreEqual("2026-08-14", handy.GetProperty("datum").GetString(), "The Stichtag: paid in August.");
        Assert.AreEqual("Mobilfunk Juli 2026", handy.GetProperty("bezeichnung").GetString());
        Assert.IsTrue(vorsteuer.Any(posten => posten.GetProperty("buchungId").GetGuid() == storniert && posten.GetProperty("betrag").GetDecimal() == 52.00m), "The cancelled invoice stays in its quarter.");
        Assert.HasCount(1, Kennzahl(q3.GetProperty("kennzahlen"), "022").GetProperty("steuerPosten").EnumerateArray().ToList());

        var nochOffen = q3.GetProperty("nochOffen");
        var unpaid = nochOffen.GetProperty("unbezahlt").EnumerateArray().Single();
        Assert.AreEqual(unbezahlt, unpaid.GetProperty("buchungId").GetGuid(), "Unpaid under Istbesteuerung: left out of the quarter, and said so.");
        Assert.AreEqual(-120.00m, unpaid.GetProperty("betrag").GetDecimal());
        Assert.AreEqual(0, nochOffen.GetProperty("vorschlaege").GetInt32());
    }

    [TestMethod]
    public async Task Storno_ActsInItsOwnQuarter_WhileTheOriginalStaysInItsOwn()
    {
        using var books = await NewBooksAsync();
        var (storniert, _, oktober) = await WorkedQuarterAsync(books);

        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");

        Assert.AreEqual(112.37m, Betrag(q4, "000"), "The September credit note paid in October counts in Q4 under Istbesteuerung.");
        Assert.AreEqual(112.37m, Betrag(q4, "021"));
        Assert.AreEqual((0m, 52.00m), (Betrag(q4, "060"), Betrag(q4, "067")), "The Storno takes the Vorsteuer back in October; alone in the quarter it is a correction in 067.");
        Assert.AreEqual(52.00m, Betrag(q4, "095"));
        Assert.AreEqual("Zahllast", q4.GetProperty("ergebnis").GetProperty("art").GetString());
        var stornoPosten = Kennzahl(q4.GetProperty("kennzahlen"), "060").GetProperty("posten").EnumerateArray().Single();
        Assert.AreNotEqual(storniert, stornoPosten.GetProperty("buchungId").GetGuid(), "The item is the Storno, a Buchung of its own.");
        Assert.AreEqual("RE-2026-0231", stornoPosten.GetProperty("belegnummer").GetString());
        Assert.AreEqual("2026-10-14", stornoPosten.GetProperty("datum").GetString());
        Assert.AreEqual(oktober, Kennzahl(q4.GetProperty("kennzahlen"), "021").GetProperty("posten")[0].GetProperty("buchungId").GetGuid());
    }

    [TestMethod]
    public async Task SameData_UnderSollbesteuerung_FallIntoOtherPeriods()
    {
        using var ist = await NewBooksAsync();
        using var soll = await NewBooksAsync(versteuerungsart: "Sollbesteuerung", name: "Sollbetrieb Muster");
        foreach (var books in new[] { ist, soll })
        {
            await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0240", "2026-09-25", null, null, Position(books.Ausgabe, "Steckverbinder MC4", "VSt20", 100.00m, 20.00m)));
            await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0901", "2026-09-30", "2026-10-12", "2026-09-30", Position(books.Einnahme, "Einspeisung September 2026", "RC", 112.37m, 0m)));
        }

        var istQ3 = await GetOkAsync(ist.Client, $"{ist.Uva}/2026-Q3");
        var istQ4 = await GetOkAsync(ist.Client, $"{ist.Uva}/2026-Q4");
        var sollQ3 = await GetOkAsync(soll.Client, $"{soll.Uva}/2026-Q3");
        var sollQ4 = await GetOkAsync(soll.Client, $"{soll.Uva}/2026-Q4");

        Assert.AreEqual(0m, Betrag(istQ3, "000"));
        Assert.AreEqual(0m, Betrag(istQ3, "060"), "Unpaid: no Vorsteuer yet.");
        Assert.HasCount(1, istQ3.GetProperty("nochOffen").GetProperty("unbezahlt").EnumerateArray().ToList());
        Assert.AreEqual(112.37m, Betrag(istQ4, "000"), "Ist: the payment decides.");
        Assert.AreEqual("Istbesteuerung", istQ3.GetProperty("versteuerungsart").GetString());

        Assert.AreEqual(112.37m, Betrag(sollQ3, "000"), "Soll: the service of September decides.");
        Assert.AreEqual(20.00m, Betrag(sollQ3, "060"), "Soll: service rendered and invoice at hand, paid or not.");
        Assert.IsEmpty(sollQ3.GetProperty("nochOffen").GetProperty("unbezahlt").EnumerateArray().ToList());
        Assert.AreEqual(0m, Betrag(sollQ4, "000"));
        Assert.AreEqual("Sollbesteuerung", sollQ3.GetProperty("versteuerungsart").GetString());
    }

    [TestMethod]
    public async Task Periods_FollowTheSteuerprofil_WithTheirDueDatesAndPlaceInTime()
    {
        using var quartal = await NewBooksAsync();
        using var monat = await NewBooksAsync(uvaZeitraum: "Monat", name: "Monatsmelder Muster");

        var quartale = await GetOkAsync(quartal.Client, $"{quartal.Uva}?jahr=2026");
        var monate = await GetOkAsync(monat.Client, $"{monat.Uva}?jahr=2026");
        using var quarterOfMonthly = await monat.Client.GetAsync($"{monat.Uva}/2026-Q3");
        using var nonsense = await quartal.Client.GetAsync($"{quartal.Uva}/2026-Q5");
        using var noYear = await quartal.Client.GetAsync(quartal.Uva);

        var q = quartale.GetProperty("zeitraeume").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "2026-Q1", "2026-Q2", "2026-Q3", "2026-Q4" }, q.Select(z => z.GetProperty("kennung").GetString()).ToArray());
        CollectionAssert.AreEqual(new[] { "2026-05-15", "2026-08-17", "2026-11-16", "2027-02-15" }, q.Select(z => z.GetProperty("faelligAm").GetString()).ToArray(), "Moved past weekends and holidays (§ 108 Abs. 3 BAO).");
        CollectionAssert.AreEqual(new[] { "2026-04-01", "2026-07-01", "2026-10-01", "2027-01-01" }, q.Select(z => z.GetProperty("meldbarAb").GetString()).ToArray());
        CollectionAssert.AreEqual(new[] { "Abgeschlossen", "Abgeschlossen", "Abgeschlossen", "Laufend" }, q.Select(z => z.GetProperty("lage").GetString()).ToArray());
        Assert.IsTrue(q.All(z => z.GetProperty("status").GetString() == "Offen"));
        Assert.AreEqual("4. Quartal 2026", q[3].GetProperty("bezeichnung").GetString());
        Assert.AreEqual("2026-11-30", quartale.GetProperty("heute").GetString());

        var m = monate.GetProperty("zeitraeume").EnumerateArray().ToList();
        Assert.HasCount(12, m);
        Assert.AreEqual("2026-07", m[6].GetProperty("kennung").GetString());
        Assert.AreEqual("Juli 2026", m[6].GetProperty("bezeichnung").GetString());
        Assert.AreEqual("2026-09-15", m[6].GetProperty("faelligAm").GetString());
        Assert.AreEqual("Laufend", m[10].GetProperty("lage").GetString());
        Assert.AreEqual("Kommend", m[11].GetProperty("lage").GetString());
        Assert.AreEqual("2027-02-15", m[11].GetProperty("faelligAm").GetString());
        Assert.AreEqual(HttpStatusCode.NotFound, quarterOfMonthly.StatusCode, "A monthly Mandant has no quarters.");
        Assert.AreEqual(HttpStatusCode.NotFound, nonsense.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, noYear.StatusCode);
    }

    [TestMethod]
    public async Task MonthAndQuarter_CountTheSameBuchungen_InTheirOwnPeriods()
    {
        using var monat = await NewBooksAsync(uvaZeitraum: "Monat", name: "Monatsmelder Muster");
        await PostOkAsync(monat.Client, monat.Buchungen, Eingabe(monat, "Ausgabe", "WR-2026-117", "2026-07-14", "2026-07-28", null, Position(monat.Ausgabe, "Wartung", "VSt20", 380.00m, 76.00m)));
        await PostOkAsync(monat.Client, monat.Buchungen, Eingabe(monat, "Ausgabe", "Bon 2026-0808-3", "2026-08-08", "2026-08-08", null, Position(monat.Ausgabe, "Arbeitsessen", "VSt10", 38.18m, 3.82m)));

        var juli = await GetOkAsync(monat.Client, $"{monat.Uva}/2026-07");
        var august = await GetOkAsync(monat.Client, $"{monat.Uva}/2026-08");

        Assert.AreEqual(76.00m, Betrag(juli, "060"));
        Assert.AreEqual(3.82m, Betrag(august, "060"));
        Assert.AreEqual("Monat", juli.GetProperty("zeitraum").GetProperty("art").GetString());
    }

    [TestMethod]
    public async Task Melden_StoresTheSnapshot_AndLocksTheBuchungenOfThePeriod_Once()
    {
        using var books = await NewBooksAsync();
        var (storniert, unbezahlt, oktober) = await WorkedQuarterAsync(books);

        using var noDay = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/meldung", new { });
        using var future = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-12-01" });
        var reported = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        using var twice = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-12" });
        var original = await GetOkAsync(books.Client, $"{books.Buchungen}/{storniert}");
        var change = Eingabe(books, "Ausgabe", "RE-2026-0231", "2026-09-10", "2026-09-15", null, Position(books.Ausgabe, "Fehlersuche", "VSt20", 250.00m, 50.00m));
        change["version"] = original.GetProperty("version").GetInt32();
        using var changeReported = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{storniert}", change);
        using var lateIntoQ3 = await books.Client.PostAsJsonAsync(books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0950", "2026-09-20", "2026-09-21", "2026-09-15", Position(books.Einnahme, "Einspeisung Nachzahlung", "RC", 10m, 0m)));

        Assert.IsTrue((await ErrorsAsync(noDay)).ContainsKey("gemeldetAm"));
        Assert.Contains("Zukunft", (await ErrorsAsync(future))["gemeldetAm"][0]);
        var zeitraum = reported.GetProperty("zeitraum");
        Assert.AreEqual("Gemeldet", zeitraum.GetProperty("status").GetString());
        Assert.AreEqual("2026-11-10", zeitraum.GetProperty("gemeldet").GetProperty("gemeldetAm").GetString());
        Assert.AreEqual("Testperson", zeitraum.GetProperty("gemeldet").GetProperty("erfasstVon").GetString());
        Assert.AreEqual(101.00m, zeitraum.GetProperty("gemeldet").GetProperty("ergebnis").GetProperty("betrag").GetDecimal());
        Assert.IsFalse(zeitraum.GetProperty("abweichung").GetBoolean());
        Assert.AreEqual(139.00m, Betrag(reported, "060", "gemeldet"));
        Assert.HasCount(4, Kennzahl(reported.GetProperty("gemeldet"), "060").GetProperty("posten").EnumerateArray().ToList());
        Assert.AreEqual("Schon gemeldet", (await ProblemAsync(twice, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual(HttpStatusCode.Conflict, changeReported.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, lateIntoQ3.StatusCode, "The usual way into a reported quarter stays closed for an Einnahme.");

        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldung = await context.Set<UvaMeldung>().AsNoTracking().SingleAsync(entry => entry.MandantId == books.MandantId);
        Assert.AreEqual(2026, meldung.Jahr);
        Assert.AreEqual(MeldezeitraumArt.Quartal, meldung.ZeitraumArt);
        Assert.AreEqual(3, meldung.Periode);
        Assert.AreEqual(new DateOnly(2026, 11, 10), meldung.GemeldetAm);
        Assert.AreEqual(books.User.Id, meldung.RecordedBy);
        Assert.AreEqual(Today, meldung.RecordedAt);
        Assert.AreEqual(-101.00m, meldung.Ergebnis);
        Assert.AreEqual("Regelwerk 2026", meldung.Regelwerk);
        CollectionAssert.AreEqual(
            new[] { "000: 674.16", "001: 0.00", "021: 444.16", "022: 150.00 (Steuer 30.00)", "029: 80.00 (Steuer 8.00)", "070: 0.00", "072: 0.00 (Steuer 0.00)", "060: 139.00", "065: 0.00", "067: 0.00", "090: 0.00", "095: -101.00" },
            meldung.Kennzahlen.Select(wert => wert.ToString()).ToArray());

        var buchungen = await context.Set<Buchung>().AsNoTracking().Where(buchung => buchung.MandantId == books.MandantId).ToListAsync();
        var inQ3 = buchungen.Where(buchung => buchung.Status == BuchungStatus.Gemeldet).ToList();
        Assert.HasCount(8, inQ3, "Every Buchung whose Stichtag is in Q3 and that feeds a Kennzahl, the cancelled one included.");
        Assert.IsTrue(
            buchungen.Where(buchung => buchung.Positionen.All(position => position.Steuerschluessel == "VSt0")).All(buchung => buchung.Status == BuchungStatus.Geprueft),
            "The insurance without Vorsteuer is part of no figure, so the report does not mark it.");
        Assert.IsTrue(inQ3.All(buchung => buchung.MeldungId == meldung.Id));
        Assert.AreEqual(BuchungStatus.Geprueft, buchungen.Single(buchung => buchung.Id == unbezahlt).Status, "Unpaid: part of no period yet.");
        Assert.AreEqual(BuchungStatus.Geprueft, buchungen.Single(buchung => buchung.Id == oktober).Status);
        Assert.AreEqual(BuchungStatus.Geprueft, buchungen.Single(buchung => buchung.StornoVonId == storniert).Status, "The Storno belongs to Q4.");
    }

    [TestMethod]
    public async Task Melden_IsPossibleOnlyFromTheDayAfterThePeriodEnded()
    {
        using var quartal = await NewBooksAsync();
        using var monat = await NewBooksAsync(uvaZeitraum: "Monat", name: "Monatsmelder Muster");

        // Today is 30 November 2026: the fourth quarter and November are still running, December has not begun.
        using var running = await quartal.Client.PostAsJsonAsync($"{quartal.Uva}/2026-Q4/meldung", new { gemeldetAm = "2026-11-30" });
        using var runningAnyway = await quartal.Client.PostAsJsonAsync($"{quartal.Uva}/2026-Q4/meldung", new { gemeldetAm = "2026-11-30", trotzLaufendemZeitraum = true });
        using var november = await monat.Client.PostAsJsonAsync($"{monat.Uva}/2026-11/meldung", new { gemeldetAm = "2026-11-30" });
        using var december = await monat.Client.PostAsJsonAsync($"{monat.Uva}/2026-12/meldung", new { gemeldetAm = "2026-11-30" });
        using var filedBeforeTheEnd = await monat.Client.PostAsJsonAsync($"{monat.Uva}/2026-10/meldung", new { gemeldetAm = "2026-10-30" });
        var october = await PostOkAsync(monat.Client, $"{monat.Uva}/2026-10/meldung", new { gemeldetAm = "2026-11-01" });
        var q4 = await GetOkAsync(quartal.Client, $"{quartal.Uva}/2026-Q4");

        var titel = "Zeitraum läuft noch";
        Assert.AreEqual(titel, (await ProblemAsync(running, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual(titel, (await ProblemAsync(runningAnyway, HttpStatusCode.Conflict)).Title, "There is no confirmation that reports a running period any more.");
        Assert.AreEqual(titel, (await ProblemAsync(november, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual("Zeitraum hat noch nicht begonnen", (await ProblemAsync(december, HttpStatusCode.Conflict)).Title);
        Assert.Contains("01.11.2026", (await ErrorsAsync(filedBeforeTheEnd))["gemeldetAm"][0]);
        Assert.AreEqual("Gemeldet", october.GetProperty("zeitraum").GetProperty("status").GetString());
        Assert.AreEqual(0m, Betrag(october, "095", "gemeldet"), "An empty month reports zero.");
        Assert.AreEqual("2027-01-01", q4.GetProperty("zeitraum").GetProperty("meldbarAb").GetString());
        Assert.AreEqual("Offen", q4.GetProperty("zeitraum").GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task AusgabeOfAReportedQuarter_IsBooked_AndItsVorsteuerCountsInTheOpenQuarter_WhileTheReportStays()
    {
        // Arrange: Q3 worked and reported; then an invoice of September turns up.
        using var books = await NewBooksAsync();
        await WorkedQuarterAsync(books);
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });

        // Act
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0246", "2026-09-17", "2026-09-22", null, Position(books.Ausgabe, "Ersatzsicherung", "VSt20", 50.00m, 10.00m)));
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");
        var list = await GetOkAsync(books.Client, $"{books.Buchungen}?jahr=2026");

        // Assert: booked the normal way, its dates as they are, counted in Q4 and marked there.
        Assert.AreEqual("4. Quartal 2026", spaet.GetProperty("nachgeholtIn").GetString());
        Assert.AreEqual("3. Quartal 2026", spaet.GetProperty("nachgeholtAus").GetString());
        Assert.AreEqual("2026-09-22", spaet.GetProperty("stichtag").GetString());
        Assert.IsFalse(spaet.GetProperty("gesperrt").GetBoolean(), "Its period is the open Q4.");
        Assert.AreEqual((0m, 42.00m), (Betrag(q4, "060"), Betrag(q4, "067")), "The Storno of October and the caught-up Vorsteuer, netted; negative in total, so in 067.");
        var posten = Kennzahl(q4.GetProperty("kennzahlen"), "060").GetProperty("posten").EnumerateArray().Single(entry => entry.GetProperty("belegnummer").GetString() == "RE-2026-0246");
        Assert.AreEqual("2026-09-22", posten.GetProperty("datum").GetString(), "With its real day of payment.");
        Assert.AreEqual("3. Quartal 2026", posten.GetProperty("nachgeholtAus").GetString());
        Assert.IsFalse(q3.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "The reported quarter does not change.");
        Assert.AreEqual(139.00m, Betrag(q3, "060"));
        Assert.IsEmpty(q3.GetProperty("nachtraege").EnumerateArray().ToList());
        Assert.IsTrue(list.GetProperty("buchungen").EnumerateArray().Any(row => row.GetProperty("belegnummer").GetString() == "RE-2026-0246"));

        // The period it was caught up in is stored with the Buchung, not derived from the day it is asked.
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var stored = await context.Set<Buchung>().AsNoTracking().SingleAsync(buchung => buchung.Id == spaet.GetProperty("id").GetGuid());
        Assert.AreEqual(new DateOnly(2026, 10, 1), stored.VorsteuerNachgeholtAb);
    }

    [TestMethod]
    public async Task AusgabeOfAYearWithoutAnOpenPeriod_GoesOnlyAsANachtrag()
    {
        // Arrange: the fourth quarter of 2025 is reported; no period of 2025 is left open.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2025-Q4/meldung", new { gemeldetAm = "2026-02-10" });

        // Act
        using var normal = await books.Client.PostAsJsonAsync(books.Buchungen, Eingabe(books, "Ausgabe", "RE-2025-0412", "2025-12-10", "2025-12-12", null, Position(books.Ausgabe, "Kabel", "VSt20", 40.00m, 8.00m)));
        var nachtrag = await PostOkAsync(books.Client, $"{books.Uva}/2025-Q4/nachtraege", Eingabe(books, "Ausgabe", "RE-2025-0412", "2025-12-10", "2025-12-12", null, Position(books.Ausgabe, "Kabel", "VSt20", 40.00m, 8.00m)));

        // Assert
        var sperre = await ErrorsAsync(normal, HttpStatusCode.Conflict);
        Assert.Contains("4. Quartal 2025", sperre["zahlungsdatum"][0]);
        Assert.AreEqual(JsonValueKind.Null, nachtrag.GetProperty("nachgeholtIn").ValueKind);
        Assert.AreEqual("4. Quartal 2025", nachtrag.GetProperty("gemeldetIn").GetString());
    }

    private static async Task<JsonElement> BuchungAsync(Books books, JsonElement buchung) =>
        await GetOkAsync(books.Client, $"{books.Buchungen}/{buchung.GetProperty("id").GetGuid()}");

    [TestMethod]
    public async Task CatchUp_Soll_InvoiceOfAReportedQuarter_PaidLater_IsCaughtUp_NotAFault()
    {
        // Arrange: Sollbesteuerung; the invoice of 10 March counts in Q1 (reported), the payment of 20 July does not matter.
        using var books = await NewBooksAsync(versteuerungsart: "Sollbesteuerung");
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q1/meldung", new { gemeldetAm = "2026-04-10" });

        // Act
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0071", "2026-03-10", "2026-07-20", null, Position(books.Ausgabe, "Wartung", "VSt20", 200.00m, 40.00m)));

        // Assert: caught up in the first unreported quarter after its own, Q2 – before the payment, which is fine.
        Assert.AreEqual(("2. Quartal 2026", "1. Quartal 2026", "2026-Q2", "2026-04-01"), (spaet.GetProperty("nachgeholtIn").GetString(), spaet.GetProperty("nachgeholtAus").GetString(), spaet.GetProperty("zeitraum").GetString(), spaet.GetProperty("periodenTag").GetString()));
        Assert.AreEqual(40.00m, Betrag(await GetOkAsync(books.Client, $"{books.Uva}/2026-Q2"), "060"));
    }

    [TestMethod]
    public async Task CatchUp_Ist_PrepaidInTheYearBefore_InvoiceOfAReportedQuarter_IsCaughtUp_NotAFault()
    {
        // Arrange: paid in advance on 20.12.2025, invoiced on 10.02.2026: the invoice day decides (Q1/2026, reported).
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q1/meldung", new { gemeldetAm = "2026-04-10" });

        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0018", "2026-02-10", "2025-12-20", null, Position(books.Ausgabe, "Ersatzteile", "VSt20", 150.00m, 30.00m)));

        Assert.AreEqual(("2. Quartal 2026", "2026-02-10"), (spaet.GetProperty("nachgeholtIn").GetString(), spaet.GetProperty("stichtag").GetString()));
    }

    [TestMethod]
    public async Task CatchUp_Editing_KeepsThePeriod_ClearsItForAnOpenDate_AndRefusesAnEinnahme()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q2/meldung", new { gemeldetAm = "2026-07-10" });
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0150", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt20", 100.00m, 20.00m)));
        var id = spaet.GetProperty("id").GetGuid();

        // Another amount: still Q2's date, still caught up in Q3.
        var mehr = Eingabe(books, "Ausgabe", "RE-2026-0150", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt20", 110.00m, 22.00m));
        mehr["version"] = spaet.GetProperty("version").GetInt32();
        using var aendern = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", mehr);
        var geaendert = await aendern.Content.ReadFromJsonAsync<JsonElement>();

        // Paid in an open quarter after all: no catching up any more.
        var offen = Eingabe(books, "Ausgabe", "RE-2026-0150", "2026-05-10", "2026-08-03", null, Position(books.Ausgabe, "Wartung", "VSt20", 110.00m, 22.00m));
        offen["version"] = geaendert.GetProperty("version").GetInt32();
        using var verschieben = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", offen);
        var verschoben = await verschieben.Content.ReadFromJsonAsync<JsonElement>();

        // Turned into an Einnahme of Q2: refused, and nothing changes.
        var einnahme = Eingabe(books, "Einnahme", "RE-2026-0150", "2026-05-10", "2026-05-12", null, Position(books.Einnahme, "Gutschrift", "USt20", 110.00m, 22.00m));
        einnahme["version"] = verschoben.GetProperty("version").GetInt32();
        using var umkehren = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", einnahme);
        var danach = await GetOkAsync(books.Client, $"{books.Buchungen}/{id}");

        Assert.AreEqual(HttpStatusCode.OK, aendern.StatusCode);
        Assert.AreEqual("3. Quartal 2026", geaendert.GetProperty("nachgeholtIn").GetString());
        Assert.AreEqual(HttpStatusCode.OK, verschieben.StatusCode);
        Assert.AreEqual(JsonValueKind.Null, verschoben.GetProperty("nachgeholtIn").ValueKind);
        Assert.AreEqual("2026-Q3", verschoben.GetProperty("zeitraum").GetString());
        Assert.AreEqual(HttpStatusCode.Conflict, umkehren.StatusCode);
        Assert.AreEqual(("Ausgabe", "2026-08-03"), (danach.GetProperty("art").GetString(), danach.GetProperty("zahlungsdatum").GetString()));
    }

    [TestMethod]
    public async Task CatchUp_ReportingTheTarget_MarksItThere_AndTheOriginalPeriodNeedsNoBerichtigung()
    {
        // Arrange: Q2 reported; an invoice of May turns up and is caught up in Q3.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q2/meldung", new { gemeldetAm = "2026-07-10" });
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0151", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt20", 100.00m, 20.00m)));

        // Act
        var q3 = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        using var berichtigung = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q2/berichtigung", new { gemeldetAm = "2026-11-20" });
        var gemeldet = await BuchungAsync(books, spaet);

        // Assert
        Assert.AreEqual(20.00m, Betrag(q3, "060", "gemeldet"));
        Assert.AreEqual(("Gemeldet", "3. Quartal 2026"), (gemeldet.GetProperty("status").GetString(), gemeldet.GetProperty("gemeldetIn").GetString()));
        Assert.AreEqual("Nichts zu berichtigen", (await ProblemAsync(berichtigung, HttpStatusCode.Conflict)).Title);
    }

    [TestMethod]
    public async Task CatchUp_Monthly_GoesToTheNextOpenMonth_AndStaysThereWhenTheProfileTurnsQuarterly()
    {
        using var books = await NewBooksAsync(uvaZeitraum: "Monat", name: "Monatsmelder Muster");
        await PostOkAsync(books.Client, $"{books.Uva}/2026-07/meldung", new { gemeldetAm = "2026-08-12" });
        await PostOkAsync(books.Client, $"{books.Uva}/2026-08/meldung", new { gemeldetAm = "2026-09-11" });
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0170", "2026-07-14", "2026-07-15", null, Position(books.Ausgabe, "Wartung", "VSt20", 50.00m, 10.00m)));

        // The profile turns quarterly from July; the third quarter keeps the months it was reported with.
        await CreateAsync(books.Client, $"{books.Path}/steuerprofile", new
        {
            validFrom = "2026-07-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            verzichtAufKleinunternehmerbefreiung = true,
            uvaZeitraum = "Quartal",
            versteuerungsart = "Istbesteuerung",
        });
        var september = await GetOkAsync(books.Client, $"{books.Uva}/2026-09");
        var danach = await BuchungAsync(books, spaet);

        Assert.AreEqual("September 2026", spaet.GetProperty("nachgeholtIn").GetString(), "July and August are reported: the next open month.");
        Assert.AreEqual(10.00m, Betrag(september, "060"));
        Assert.AreEqual("2026-09", danach.GetProperty("zeitraum").GetString());
    }

    [TestMethod]
    public async Task NegativeAusgabe_IntoAReportedQuarter_IsNotCaughtUp_OnlyANachtrag()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q2/meldung", new { gemeldetAm = "2026-07-10" });

        using var gutschrift = await books.Client.PostAsJsonAsync(books.Buchungen, Eingabe(books, "Ausgabe", "GS-2026-0099", "2026-05-20", "2026-05-25", null, Position(books.Ausgabe, "Gutschrift Jahresabrechnung", "VSt20", -80.00m, -16.00m)));

        Assert.Contains("2. Quartal 2026", (await ErrorsAsync(gutschrift, HttpStatusCode.Conflict))["zahlungsdatum"][0]);
    }

    [TestMethod]
    public async Task Melden_WithVorschlaegeOfThePeriodWaiting_IsRefusedUntilConfirmed()
    {
        using var books = await NewBooksAsync();
        await ProposeAsync(books, new BuchungData(
            BuchungArt.Einnahme, books.Partner, "GS-2026-0901", new DateOnly(2026, 9, 5), new DateOnly(2026, 8, 31), new DateOnly(2026, 9, 12), Zahlungsweg.Bank, null, null,
            [new BuchungPositionData("Einspeisung August 2026", books.Einnahme, "RC", 98.40m, 0m, 98.40m, null)]));

        using var abgewiesen = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        var problem = await ProblemAsync(abgewiesen, HttpStatusCode.Conflict);
        var bestaetigt = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10", trotzOffenerVorschlaege = true });

        Assert.AreEqual("Vorschläge warten noch", problem.Title);
        Assert.AreEqual(1, ((JsonElement)problem.Extensions["offeneVorschlaege"]!).GetInt32());
        Assert.AreEqual("Gemeldet", bestaetigt.GetProperty("zeitraum").GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Erwerb_CountsInTheQuarterOfItsInvoice_WhateverThePayment_AndIsReportedIn070And072And065()
    {
        // Arrange: invoice of 19 October, delivered 16 October, not paid yet – under Istbesteuerung.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0042", "2026-10-19", null, "2026-10-16", Position(books.Ausgabe, "Solarkabel", "IGE20", 640.00m, 0m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "WR-2026-130", "2026-10-20", "2026-10-22", null, Position(books.Ausgabe, "Wartung", "VSt20", 380.00m, 76.00m)));

        // Act
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");

        // Assert
        Assert.AreEqual(640.00m, Betrag(q4, "070"));
        Assert.AreEqual(640.00m, Betrag(q4, "072"));
        Assert.AreEqual(128.00m, Steuer(q4, "072"));
        Assert.AreEqual(128.00m, Betrag(q4, "065"));
        Assert.AreEqual(76.00m, Betrag(q4, "060"));
        Assert.AreEqual(-76.00m, Betrag(q4, "095"), "The Erwerb costs nothing in the Zahllast.");
        Assert.AreEqual("EU-2026-0042", Kennzahl(q4.GetProperty("kennzahlen"), "065").GetProperty("posten")[0].GetProperty("belegnummer").GetString());
        Assert.IsEmpty(q4.GetProperty("nochOffen").GetProperty("unbezahlt").EnumerateArray().ToList(), "Unpaid, but its tax arose with the invoice.");
    }

    [TestMethod]
    public async Task Erwerb_OfAReportedQuarter_IsNeverCaughtUp_OnlyANachtrag()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });

        using var spaet = await books.Client.PostAsJsonAsync(books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0031", "2026-09-10", "2026-09-20", "2026-09-08", Position(books.Ausgabe, "Solarkabel", "IGE20", 300.00m, 0m)));
        var einordnung = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-09-10", leistungsdatum = "2026-09-08", zahlungsdatum = "2026-09-20", positionen = new[] { new { kategorieId = books.Ausgabe, netto = 300.00m, steuerschluessel = "IGE20", umsatzsteuer = 0m } } });

        Assert.AreEqual(HttpStatusCode.Conflict, spaet.StatusCode);
        Assert.IsTrue(einordnung.GetProperty("nurNachtrag").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, einordnung.GetProperty("nachgeholtIn").ValueKind);
    }

    [TestMethod]
    public async Task Einordnung_ASupplierFromAnotherEuState_SuggestsTheErwerb_UntilItIsChosen()
    {
        using var books = await NewBooksAsync();
        var eu = await CreateAsync(books.Client, $"{books.Path}/geschaeftspartner", new { name = "Solarteile Muster GmbH", country = "DE", isSupplier = true, isCustomer = false });

        var vorher = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-10-19", geschaeftspartnerId = eu.Id, positionen = new[] { new { kategorieId = books.Ausgabe, netto = 640.00m, steuerschluessel = "VSt0", umsatzsteuer = 0m } } });
        var gewaehlt = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-10-19", geschaeftspartnerId = eu.Id, positionen = new[] { new { kategorieId = books.Ausgabe, netto = 640.00m, steuerschluessel = "IGE20", umsatzsteuer = 0m } } });
        var inland = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-10-19", geschaeftspartnerId = books.Partner, positionen = new[] { new { kategorieId = books.Ausgabe, netto = 640.00m, steuerschluessel = "VSt0", umsatzsteuer = 0m } } });

        Assert.AreEqual("DE", vorher.GetProperty("erwerbAus").GetString());
        Assert.AreEqual(JsonValueKind.Null, gewaehlt.GetProperty("erwerbAus").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, inland.GetProperty("erwerbAus").ValueKind);
    }

    [TestMethod]
    public async Task Betraege_OfAnErwerb_NetIsGross_AndTheErwerbsteuerIsShown()
    {
        using var books = await NewBooksAsync();

        var antwort = await PostOkAsync(books.Client, "/api/regelwerke/2026/betraege", new { positionen = new[] { new { steuerschluessel = "IGE20", betragsart = "Brutto", betrag = 333.33m, privatanteilProzent = 40m } } });

        var position = antwort.GetProperty("positionen")[0];
        Assert.AreEqual((333.33m, 0m, 333.33m), (position.GetProperty("netto").GetDecimal(), position.GetProperty("umsatzsteuer").GetDecimal(), position.GetProperty("brutto").GetDecimal()));
        Assert.AreEqual(66.67m, position.GetProperty("erwerbsteuer").GetDecimal());
        Assert.AreEqual(40.00m, position.GetProperty("abziehbareVorsteuer").GetDecimal());
    }

    [TestMethod]
    public async Task Storno_OfAnErwerb_IsCheckedInTheQuarterItIsStoredIn_AndNegates070072And065()
    {
        // Arrange: two purchases from Germany of September, one unpaid, one paid; then Q3 is reported.
        using var books = await NewBooksAsync();
        var unbezahlt = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0051", "2026-09-10", null, "2026-09-08", Position(books.Ausgabe, "Solarkabel", "IGE20", 300.00m, 0m)));
        var bezahlt = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0052", "2026-09-11", "2026-09-20", "2026-09-09", Position(books.Ausgabe, "Steckverbinder", "IGE20", 200.00m, 0m)));
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });

        // Act: (A) unpaid original, Storno dated in the reported quarter – an unpaid Ausgabe belongs to no period, an Erwerb does;
        // (B) dated in the reported quarter, paid in the open one – an Erwerb counts by its date, not the payment;
        // then a Storno in the open quarter.
        using var a = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{unbezahlt.GetProperty("id").GetGuid()}/storno", new { datum = "2026-09-30" });
        using var b = await books.Client.PostAsJsonAsync($"{books.Buchungen}/{bezahlt.GetProperty("id").GetGuid()}/storno", new { datum = "2026-09-28", zahlungsdatum = "2026-10-05" });
        var storno = await PostOkAsync(books.Client, $"{books.Buchungen}/{bezahlt.GetProperty("id").GetGuid()}/storno", new { datum = "2026-11-20" });
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");

        // Assert
        Assert.Contains("3. Quartal 2026", (await ErrorsAsync(a, HttpStatusCode.Conflict))["datum"][0]);
        Assert.Contains("3. Quartal 2026", (await ErrorsAsync(b, HttpStatusCode.Conflict))["datum"][0]);
        Assert.IsFalse(q3.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "Nothing slipped into the reported quarter.");
        Assert.AreEqual(("2026-11-20", "2026-Q4"), (storno.GetProperty("stichtag").GetString(), storno.GetProperty("zeitraum").GetString()));
        // The Storno alone makes the figures of the Erwerb negative: reported as zero, the Erwerbsteuer as a correction in 090
        // and its Vorsteuer in 067 (BMF, Entgeltsänderungen in der UVA: „bei den innergemeinschaftlichen Erwerben … analog“).
        Assert.AreEqual((0m, -200.00m), (Betrag(q4, "070"), Kennzahl(q4.GetProperty("kennzahlen"), "070").GetProperty("rechnerischBetrag").GetDecimal()));
        Assert.AreEqual((0m, (decimal?)0m), (Betrag(q4, "072"), Steuer(q4, "072")));
        Assert.AreEqual(-40.00m, Kennzahl(q4.GetProperty("kennzahlen"), "072").GetProperty("rechnerischSteuer").GetDecimal());
        Assert.AreEqual(-40.00m, Betrag(q4, "090"));
        Assert.AreEqual((0m, 40.00m), (Betrag(q4, "065"), Betrag(q4, "067")));
        Assert.AreEqual(0m, Betrag(q4, "095"), "The Erwerbsteuer and its Vorsteuer cancel each other out also in the Storno.");
        var hinweise = q4.GetProperty("hinweise").EnumerateArray().Select(hinweis => hinweis.GetString()!).ToList();
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.StartsWith("Kennzahl 072 ist in diesem Zeitraum rechnerisch negativ", StringComparison.Ordinal) && hinweis.Contains("Kennzahl 090", StringComparison.Ordinal)));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Contains("(Kennzahl 065) ist in diesem Zeitraum rechnerisch negativ", StringComparison.Ordinal) && hinweis.Contains("Kennzahl 067 mit Plus", StringComparison.Ordinal)));
        Assert.AreEqual(UvaHinweiseGrundlage, hinweise[^1], "The reading and its source, once.");
    }

    [TestMethod]
    public async Task Erwerb_DeliveredInAugust_InvoicedInOctober_CountsOnThe15thOfSeptember()
    {
        using var books = await NewBooksAsync();

        var erwerb = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0060", "2026-10-02", "2026-10-20", "2026-08-10", Position(books.Ausgabe, "Montageschienen", "IGE20", 500.00m, 0m)));
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");

        // Art. 19 Abs. 2 BMR: with the invoice, but no later than the 15th of the month after the delivery.
        Assert.AreEqual(("2026-09-15", "2026-Q3"), (erwerb.GetProperty("stichtag").GetString(), erwerb.GetProperty("zeitraum").GetString()));
        Assert.AreEqual((500.00m, 100.00m), (Betrag(q3, "070"), Betrag(q3, "065")));
        Assert.AreEqual(0m, Betrag(q4, "070"), "Neither the invoice nor the payment of October decides.");
    }

    [TestMethod]
    public async Task Erwerb_InvoicedInDecember_PaidInJanuary_CountsInTheUvaAndListOfItsInvoice_AndInTheEaOfThePayment()
    {
        // Arrange: delivered 5 December 2025, invoiced 10 December, paid 12 January 2026 – the only Buchung of the books.
        using var books = await NewBooksAsync();
        var material = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Solarmaterial", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2025, zeile = "Material" }, new { jahr = 2026, zeile = "Material" } } });
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2025-0090", "2025-12-10", "2026-01-12", "2025-12-05", Position(material.Id, "Wechselrichter-Ersatzteile", "IGE20", 420.00m, 0m)));

        // Act
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2025-Q4");
        var q1 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q1");
        var liste2025 = await GetOkAsync(books.Client, $"{books.Buchungen}?jahr=2025");
        var liste2026 = await GetOkAsync(books.Client, $"{books.Buchungen}?jahr=2026");
        var ea2025 = await GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2025");
        var ea2026 = await GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var umfang2025 = await GetOkAsync(books.Client, $"{books.Path}/export/jahresmappe/umfang?jahr=2025");
        var umfang2026 = await GetOkAsync(books.Client, $"{books.Path}/export/jahresmappe/umfang?jahr=2026");

        // Assert: the UVA, the list and the Jahresmappe go by the tax point, the E/A by the payment.
        static decimal Material(JsonElement ea) => ea.GetProperty("zeilen").EnumerateArray().Single(zeile => zeile.GetProperty("code").GetString() == "Material").GetProperty("summe").GetDecimal();
        Assert.AreEqual((420.00m, 84.00m), (Betrag(q4, "070"), Betrag(q4, "065")));
        Assert.AreEqual(0m, Betrag(q1, "070"));
        Assert.HasCount(1, liste2025.GetProperty("buchungen").EnumerateArray().ToList());
        Assert.IsEmpty(liste2026.GetProperty("buchungen").EnumerateArray().ToList());
        Assert.AreEqual(0m, Material(ea2025));
        Assert.HasCount(1, ea2025.GetProperty("nichtBezahlt").EnumerateArray().ToList(), "Unpaid at the end of 2025.");
        Assert.AreEqual(420.00m, Material(ea2026));
        Assert.AreEqual((1, 0), (umfang2025.GetProperty("buchungen").GetInt32(), umfang2026.GetProperty("buchungen").GetInt32()), "The preview counts as the Mappe does, by the tax point.");
    }

    [TestMethod]
    public async Task Erwerb_WithAPositionOfDomesticVorsteuer_IsRefused_WithoutKennzahlItMayStay()
    {
        using var books = await NewBooksAsync();
        var erwerb = Position(books.Ausgabe, "Solarkabel", "IGE20", 300.00m, 0m);

        using var gemischt = await books.Client.PostAsJsonAsync(books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0070", "2026-10-19", "2026-11-03", "2026-10-16", erwerb, Position(books.Ausgabe, "Fracht Inland", "VSt20", 50.00m, 10.00m)));
        var einordnung = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-10-19", positionen = new object[] { new { kategorieId = books.Ausgabe, netto = 300.00m, steuerschluessel = "IGE20", umsatzsteuer = 0m }, new { kategorieId = books.Ausgabe, netto = 50.00m, steuerschluessel = "VSt20", umsatzsteuer = 10.00m } } });
        var mitVersicherung = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0071", "2026-10-19", "2026-11-03", "2026-10-16", erwerb, Position(books.Ausgabe, "Transportversicherung", "VSt0", 12.00m, 0m)));

        Assert.Contains("als eigene Buchung erfassen", (await ErrorsAsync(gemischt))["positionen.1.steuerschluessel"][0]);
        Assert.IsTrue(einordnung.GetProperty("erwerbGemischt").GetBoolean(), "The form says it before saving.");
        Assert.AreEqual("2026-10-19", mitVersicherung.GetProperty("stichtag").GetString(), "With a key without Kennzahl beside it, the invoice decides.");
    }

    [TestMethod]
    public async Task CatchUp_KeyChangedToOneWithoutKennzahl_IsNoLongerCaughtUp_AndBackItIsAgain()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q2/meldung", new { gemeldetAm = "2026-07-10" });
        var spaet = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0152", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt20", 100.00m, 20.00m)));
        var id = spaet.GetProperty("id").GetGuid();

        var ohne = Eingabe(books, "Ausgabe", "RE-2026-0152", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt0", 100.00m, 0m));
        ohne["version"] = spaet.GetProperty("version").GetInt32();
        var ohneVorsteuer = await PutOkAsync(books, id, ohne);
        var mit = Eingabe(books, "Ausgabe", "RE-2026-0152", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Wartung", "VSt20", 100.00m, 20.00m));
        mit["version"] = ohneVorsteuer.GetProperty("version").GetInt32();
        var wieder = await PutOkAsync(books, id, mit);
        var q2 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q2");

        Assert.AreEqual("3. Quartal 2026", spaet.GetProperty("nachgeholtIn").GetString());
        Assert.AreEqual(JsonValueKind.Null, ohneVorsteuer.GetProperty("nachgeholtIn").ValueKind, "It feeds no Kennzahl: nothing to catch up.");
        Assert.IsFalse(ohneVorsteuer.GetProperty("gesperrt").GetBoolean());
        Assert.AreEqual("3. Quartal 2026", wieder.GetProperty("nachgeholtIn").GetString());
        Assert.AreEqual(20.00m, Betrag(await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3"), "060"));
        Assert.IsFalse(q2.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "The reported quarter never saw it.");
    }

    [TestMethod]
    public async Task BuchungWithoutKennzahl_InAReportedQuarter_ChangedToVorsteuer_IsCaughtUp_OrRefusedWithoutAnOpenPeriod()
    {
        // Arrange: Q2 2026 and Q4 2025 reported; an insurance without tax in each, booked freely.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q2/meldung", new { gemeldetAm = "2026-07-10" });
        await PostOkAsync(books.Client, $"{books.Uva}/2025-Q4/meldung", new { gemeldetAm = "2026-02-10" });
        var mai = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "VS-2026-05", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Versicherung", "VSt0", 80.00m, 0m)));
        var dezember = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "VS-2025-12", "2025-12-10", "2025-12-12", null, Position(books.Ausgabe, "Versicherung", "VSt0", 80.00m, 0m)));

        // Act: it turns out the invoices carry Umsatzsteuer.
        var maiMit = Eingabe(books, "Ausgabe", "VS-2026-05", "2026-05-10", "2026-05-12", null, Position(books.Ausgabe, "Versicherung", "VSt20", 80.00m, 16.00m));
        maiMit["version"] = mai.GetProperty("version").GetInt32();
        var gefangen = await PutOkAsync(books, mai.GetProperty("id").GetGuid(), maiMit);
        var dezemberMit = Eingabe(books, "Ausgabe", "VS-2025-12", "2025-12-10", "2025-12-12", null, Position(books.Ausgabe, "Versicherung", "VSt20", 80.00m, 16.00m));
        dezemberMit["version"] = dezember.GetProperty("version").GetInt32();
        using var abgelehnt = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{dezember.GetProperty("id").GetGuid()}", dezemberMit);

        // Assert
        Assert.AreEqual(JsonValueKind.Null, mai.GetProperty("gemeldetIn").ValueKind, "Without Kennzahl no report contains it.");
        Assert.AreEqual("3. Quartal 2026", gefangen.GetProperty("nachgeholtIn").GetString());
        Assert.Contains("4. Quartal 2025", (await ErrorsAsync(abgelehnt, HttpStatusCode.Conflict))["zahlungsdatum"][0], "2025 has no open period left: only as a Nachtrag.");
    }

    [TestMethod]
    public async Task NichtAnsetzbareKategorie_IsBookedWithoutKennzahl_InAReportedQuarter_CountsNowhere_AndAVorschlagWithVorsteuerIsRefused()
    {
        // Arrange: Q3 reported; the own work of the partners is kept for information.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        var eigenleistung = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Eigenleistung", kind = "Ausgabe", isActive = true, nichtAnsetzbar = true, nichtAnsetzbareKostenart = "EigeneArbeitsleistung" });
        await ProposeAsync(books, new BuchungData(
            BuchungArt.Ausgabe, books.Partner, "EL-2026-10", new DateOnly(2026, 10, 3), null, new DateOnly(2026, 10, 3), Zahlungsweg.Bank, null, null,
            [new BuchungPositionData("Reinigung in Eigenleistung", eigenleistung.Id, "VSt20", 120.00m, 24.00m, 144.00m, null)]));
        var vorschlag = (await GetOkAsync(books.Client, $"{books.Path}/vorschlaege")).EnumerateArray().Single().GetProperty("buchung");

        // Act
        var gebucht = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EL-2026-09", "2026-09-14", "2026-09-14", null, Position(eigenleistung.Id, "Trackerwartung in Eigenleistung", "VSt0", 240.00m, 0m)));
        using var bestaetigen = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id = vorschlag.GetProperty("id").GetGuid(), version = vorschlag.GetProperty("version").GetInt32() } } });
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");
        var ea = await GetOkAsync(books.Client, $"{books.Path}/einnahmen-ausgaben?jahr=2026");

        // Assert
        Assert.AreEqual((false, JsonValueKind.Null), (gebucht.GetProperty("gesperrt").GetBoolean(), gebucht.GetProperty("gemeldetIn").ValueKind), "No report contains it, so none locks it.");
        Assert.AreNotEqual(HttpStatusCode.OK, bestaetigen.StatusCode);
        Assert.Contains("nur zur Information", await bestaetigen.Content.ReadAsStringAsync());
        Assert.IsFalse(q3.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean());
        Assert.AreEqual(0m, Betrag(q4, "060"));
        Assert.AreEqual("EL-2026-09", ea.GetProperty("nichtAngesetzt").EnumerateArray().Single().GetProperty("posten").GetProperty("belegnummer").GetString());
        Assert.AreEqual(0m, ea.GetProperty("summeAusgaben").GetDecimal(), "It never counts in the result.");
    }

    [TestMethod]
    public async Task NochOffen_AnUnpaidVorschlag_WaitsInNoPeriod()
    {
        // Istbesteuerung: confirming an unpaid invoice would put it in no period yet.
        using var books = await NewBooksAsync();
        await ProposeAsync(books, new BuchungData(
            BuchungArt.Ausgabe, books.Partner, "RE-2026-0300", new DateOnly(2026, 9, 14), null, null, Zahlungsweg.Bank, null, null,
            [new BuchungPositionData("Ersatzsicherung", books.Ausgabe, "VSt20", 50.00m, 10.00m, 60.00m, null)]));

        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        var gemeldet = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });

        Assert.AreEqual(0, q3.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
        Assert.AreEqual("Gemeldet", gemeldet.GetProperty("zeitraum").GetProperty("status").GetString(), "Nothing waits for this period, so nothing asks.");
    }

    [TestMethod]
    public async Task Stichtag_OfABuchungReadWithoutItsPositionen_IsRefused_InsteadOfAnsweringWithTheOrdinaryRule()
    {
        using var books = await NewBooksAsync();
        var erwerb = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "EU-2026-0080", "2026-12-10", "2027-01-12", "2026-12-05", Position(books.Ausgabe, "Solarkabel", "IGE20", 100.00m, 0m)));
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var ohne = await context.Set<Buchung>().IgnoreQueryFilters().IgnoreAutoIncludes().AsNoTracking().SingleAsync(buchung => buchung.Id == erwerb.GetProperty("id").GetGuid());
        var mit = await context.Set<Buchung>().IgnoreQueryFilters().AsNoTracking().SingleAsync(buchung => buchung.Id == erwerb.GetProperty("id").GetGuid());
        var perioden = new Application.Buchhaltung.BuchungPerioden([], []);

        Assert.ThrowsExactly<InvalidOperationException>(() => perioden.Stichtag(ohne));
        Assert.AreEqual(new DateOnly(2026, 12, 10), perioden.Stichtag(mit).Tag, "With its keys: the invoice, not the payment in January.");
    }

    [TestMethod]
    public async Task NegativeBemessungsgrundlage_IsShownAsZeroWithItsFigure_AnOldReportShowsNoDifference_AndTheExcelCheckAgrees()
    {
        // Arrange: a feed-in credit of June is cancelled in July; nothing else in Q3. The report of Q3 was stored before the
        // rule existed, with 000 and 021 negative as the application then showed them.
        using var books = await NewBooksAsync();
        var gutschrift = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2026-0601", "2026-06-05", "2026-06-12", "2026-05-31", Position(books.Einnahme, "Einspeisung Mai 2026", "RC", 112.37m, 0m)));
        var storno = await PostOkAsync(books.Client, $"{books.Buchungen}/{gutschrift.GetProperty("id").GetGuid()}/storno", new { datum = "2026-07-08", begruendung = "Doppelt gutgeschrieben" });
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var alt = UvaMeldung.Create(
                Guid.CreateVersion7(), books.MandantId, 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 10, 12),
                [
                    new("000", -112.37m), new("001", 0m), new("021", -112.37m), new("022", 0m, 0m), new("029", 0m, 0m),
                    new("070", 0m), new("072", 0m, 0m), new("060", 0m), new("065", 0m), new("095", 0m),
                ],
                0m,
                "Regelwerk 2026",
                new Confirmation(books.User.Id, new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero)));
            context.Add(alt);
            var gespeichert = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == storno.GetProperty("id").GetGuid() && buchung.MandantId == books.MandantId);
            gespeichert.MarkGemeldet(alt.Id);
            await context.SaveChangesAsync();
        }

        // Act
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        using var excel = await books.Client.GetAsync($"{books.Path}/export/excel?jahr=2026");
        using var mappe = await ExportTests.WorkbookAsync(excel);

        // Assert: today's figures report 000 and 021 as zero, with what they are by their items and a hint.
        var kz021 = Kennzahl(q3.GetProperty("kennzahlen"), "021");
        Assert.AreEqual((0m, -112.37m), (kz021.GetProperty("betrag").GetDecimal(), kz021.GetProperty("rechnerischBetrag").GetDecimal()));
        Assert.HasCount(1, kz021.GetProperty("posten").EnumerateArray().ToList(), "The item stays visible.");
        Assert.AreEqual(0m, Betrag(q3, "090"), "Without tax there is nothing to correct.");
        var hinweise = q3.GetProperty("hinweise").EnumerateArray().Select(hinweis => hinweis.GetString()!).ToList();
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.StartsWith("Kennzahl 021 ist in diesem Zeitraum rechnerisch negativ (−112,37 €)", StringComparison.Ordinal) && hinweis.Contains("auf die Zahlung wirkt sich das nicht aus", StringComparison.Ordinal)));
        Assert.AreEqual((0m, -112.37m), (Betrag(q3, "000"), Kennzahl(q3.GetProperty("kennzahlen"), "000").GetProperty("rechnerischBetrag").GetDecimal()));

        // The old report stays as stored and shows no difference that is only the new way of writing it.
        Assert.AreEqual(-112.37m, Betrag(q3, "021", "gemeldet"));
        Assert.IsFalse(q3.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean());
        Assert.IsEmpty(q3.GetProperty("abweichungen").EnumerateArray().ToList());

        // In Excel, the items below zero against a reported figure: the check stays at zero for the old report as well.
        var blatt = mappe.Worksheet("UVA 3. Quartal");
        var zeile000 = blatt.RowsUsed().First(row => row.Cell(1).GetString() == "000");
        Assert.AreEqual((-112.37m, 0m), (Math.Round(zeile000.Cell(7).GetValue<decimal>(), 2), Math.Round(zeile000.Cell(8).GetValue<decimal>(), 2)), "Excel computes in binary floating point.");
    }

    private static string UvaHinweiseGrundlage => Application.Uva.UvaHinweise.Grundlage;

    private static async Task<JsonElement> PutOkAsync(Books books, Guid id, object body)
    {
        using var response = await books.Client.PutAsJsonAsync($"{books.Buchungen}/{id}", body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    /// <summary>The periods the start page names as open, by Kennung.</summary>
    private static async Task<string[]> FristenAsync(Books books) =>
        [.. (await GetOkAsync(books.Client, $"{books.Path}/offene-punkte?jahr=2026")).GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()!)];

    private static async Task<bool[]> VorDerAnwendungAsync(Books books, int jahr) =>
        [.. (await GetOkAsync(books.Client, $"{books.Uva}?jahr={jahr}")).GetProperty("zeitraeume").EnumerateArray().Select(zeitraum => zeitraum.GetProperty("vorDerAnwendung").GetBoolean())];

    [TestMethod]
    public async Task OpenPeriods_ACreditOfDecemberPaidInJanuary_MakesNothingOfTheOldYearDue()
    {
        // Arrange: the books begin with the credit for December 2025, paid on 12 January 2026 – as after the takeover.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "GS-2025-1201", "2026-01-05", "2026-01-12", "2025-12-31", Position(books.Einnahme, "Einspeisung Dezember 2025", "RC", 48.96m, 0m)));

        // Act
        var fristen = await FristenAsync(books);
        var jahr2025 = await VorDerAnwendungAsync(books, 2025);
        var q1 = await GetOkAsync(books.Client, $"{books.Uva}/2025-Q1");

        // Assert: 2025 was filed outside the application; only the open periods of 2026 are due.
        Assert.IsFalse(fristen.Any(kennung => kennung.StartsWith("2025", StringComparison.Ordinal)), string.Join(", ", fristen));
        CollectionAssert.AreEqual(new[] { "2026-Q1", "2026-Q2", "2026-Q3", "2026-Q4" }, fristen);
        Assert.IsTrue(jahr2025.All(vorher => vorher));
        Assert.IsTrue(q1.GetProperty("zeitraum").GetProperty("vorDerAnwendung").GetBoolean());
    }

    [TestMethod]
    public async Task OpenPeriods_ABuchungThatCountsInTheLastQuarterOfTheOldYear_MakesOnlyThatQuarterDue()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2025-0390", "2025-11-14", "2025-11-20", null, Position(books.Ausgabe, "Wartung", "VSt20", 100.00m, 20.00m)));

        var fristen = await FristenAsync(books);
        var jahr2025 = await VorDerAnwendungAsync(books, 2025);

        Assert.AreEqual("2025-Q4", fristen[0], "The oldest due first.");
        Assert.IsFalse(fristen.Any(kennung => kennung is "2025-Q1" or "2025-Q2" or "2025-Q3"));
        CollectionAssert.AreEqual(new[] { true, true, true, false }, jahr2025);
    }

    [TestMethod]
    public async Task OpenPeriods_AReportInTheOldYear_MakesItsLaterPeriodsDue()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2025-Q2/meldung", new { gemeldetAm = "2025-08-12" });

        var fristen = await FristenAsync(books);
        var jahr2025 = await VorDerAnwendungAsync(books, 2025);

        CollectionAssert.AreEqual(new[] { "2025-Q3", "2025-Q4" }, fristen.Where(kennung => kennung.StartsWith("2025", StringComparison.Ordinal)).ToArray());
        CollectionAssert.AreEqual(new[] { true, false, false, false }, jahr2025, "Q2 is reported here; Q1 lies before.");
    }

    [TestMethod]
    public async Task Vorschlag_AnAusgabeOfAReportedQuarter_ShowsTheQuarterItWillBeCaughtUpIn()
    {
        // Arrange: Q3 reported, then an import proposes an invoice paid in August.
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        await ProposeAsync(books, new BuchungData(
            BuchungArt.Ausgabe, books.Partner, "WR-2026-120", new DateOnly(2026, 8, 14), null, new DateOnly(2026, 8, 20), Zahlungsweg.Bank, null, null,
            [new BuchungPositionData("Wartung Wechselrichter", books.Ausgabe, "VSt20", 380.00m, 76.00m, 456.00m, null)]));

        // Act
        var eingang = await GetOkAsync(books.Client, $"{books.Path}/vorschlaege");
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");

        // Assert: a hint, not a refusal; it counts where confirming will put it.
        var vorschlag = eingang.EnumerateArray().Single();
        var buchung = vorschlag.GetProperty("buchung");
        Assert.AreEqual("4. Quartal 2026", vorschlag.GetProperty("zeitraum").GetString());
        Assert.IsFalse(buchung.GetProperty("gesperrt").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, buchung.GetProperty("gemeldetIn").ValueKind);
        Assert.AreEqual("4. Quartal 2026", buchung.GetProperty("nachgeholtIn").GetString());
        Assert.AreEqual("3. Quartal 2026", buchung.GetProperty("nachgeholtAus").GetString());
        Assert.AreEqual("2026-08-20", buchung.GetProperty("stichtag").GetString());
        Assert.IsEmpty(vorschlag.GetProperty("regelverstoesse").EnumerateArray().ToList());
        Assert.AreEqual(1, q4.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
        Assert.AreEqual(0, q3.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
    }

    [TestMethod]
    public async Task Vorschlag_AnEinnahmeOfAReportedQuarter_IsShownAsLocked()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        await ProposeAsync(books, new BuchungData(
            BuchungArt.Einnahme, books.Partner, "GS-2026-0801", new DateOnly(2026, 8, 5), new DateOnly(2026, 7, 31), new DateOnly(2026, 8, 12), Zahlungsweg.Bank, null, null,
            [new BuchungPositionData("Einspeisung Juli 2026", books.Einnahme, "RC", 98.40m, 0m, 98.40m, null)]));

        var vorschlag = (await GetOkAsync(books.Client, $"{books.Path}/vorschlaege")).EnumerateArray().Single();
        var buchung = vorschlag.GetProperty("buchung");

        Assert.IsTrue(buchung.GetProperty("gesperrt").GetBoolean());
        Assert.AreEqual("3. Quartal 2026", buchung.GetProperty("gemeldetIn").GetString());
        Assert.AreEqual(JsonValueKind.Null, buchung.GetProperty("nachgeholtIn").ValueKind);
        Assert.AreEqual("3. Quartal 2026", vorschlag.GetProperty("zeitraum").GetString());
    }

    /// <summary>Hands a Vorschlag in as an importer does: through the service, in the open Mandant.</summary>
    private static async Task ProposeAsync(Books books, BuchungData data)
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Application.Mandanten.MandantScope>().Open(books.MandantId);
        var eingereicht = await scope.ServiceProvider.GetRequiredService<Application.Buchhaltung.IVorschlagService>()
            .ProposeAsync(new Application.Buchhaltung.VorschlaegeEinreichen(Herkunft.Uebernahme, "Übernahme Testjahr", [new Application.Buchhaltung.VorschlagEingabe(data, null)]), CancellationToken.None);
        Assert.IsTrue(eingereicht.Succeeded, string.Join(", ", eingereicht.Fehler.Select(fehler => fehler.Result.Failure)));
    }
    [TestMethod]
    public async Task Einordnung_SaysWhereABuchungGoes_WhileTyping()
    {
        using var books = await NewBooksAsync();
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        var gwg = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Geringwertige Wirtschaftsgüter", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "GeringwertigeWirtschaftsgueter" } } });
        var wiederkehrend = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Netzentgelt", kind = "Ausgabe", isActive = true, regelmaessigWiederkehrend = true });

        var ausgabe = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-09-10", zahlungsdatum = "2026-09-12", positionen = new[] { new { kategorieId = gwg.Id, netto = 1_200.00m, steuerschluessel = "VSt20", umsatzsteuer = 240.00m }, new { kategorieId = gwg.Id, netto = 450.00m, steuerschluessel = "VSt20", umsatzsteuer = 90.00m } } });
        var einnahme = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Einnahme", belegdatum = "2026-09-10", zahlungsdatum = "2026-09-12", positionen = new[] { new { kategorieId = books.Einnahme, netto = 10.00m, steuerschluessel = "RC", umsatzsteuer = 0m } } });
        var offen = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-10-10", zahlungsdatum = "2026-10-12", positionen = Array.Empty<object>() });
        var jahreswechsel = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe", belegdatum = "2026-01-03", leistungsdatum = "2025-12-31", zahlungsdatum = "2026-01-08", positionen = new[] { new { kategorieId = wiederkehrend.Id, netto = 38.90m } } });
        var leer = await PostOkAsync(books.Client, $"{books.Buchungen}/einordnung", new { art = "Ausgabe" });

        Assert.AreEqual("3. Quartal 2026", ausgabe.GetProperty("gemeldet").GetProperty("bezeichnung").GetString());
        Assert.AreEqual("4. Quartal 2026", ausgabe.GetProperty("nachgeholtIn").GetString());
        Assert.IsFalse(ausgabe.GetProperty("nurNachtrag").GetBoolean());
        var gwgHinweis = ausgabe.GetProperty("gwg").EnumerateArray().Single();
        Assert.AreEqual((0, 1_000m), (gwgHinweis.GetProperty("index").GetInt32(), gwgHinweis.GetProperty("grenze").GetDecimal()), "Only the position above the limit.");
        Assert.IsTrue(einnahme.GetProperty("nurNachtrag").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, einnahme.GetProperty("nachgeholtIn").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("gemeldet").ValueKind);
        var wechsel = jahreswechsel.GetProperty("jahreswechsel");
        Assert.AreEqual((2026, 2025, false), (wechsel.GetProperty("zahlungsjahr").GetInt32(), wechsel.GetProperty("zieljahr").GetInt32(), wechsel.GetProperty("zugeordnet").GetBoolean()));
        Assert.AreEqual(JsonValueKind.Null, leer.GetProperty("gemeldet").ValueKind);
    }

    [TestMethod]
    public async Task Storno_OfABuchungWithAKeyOfTheYearBefore_MirrorsItsOriginal_AndTheReportedFiguresStay()
    {
        // Arrange: a fictitious sale at 0 % (USt0, valid only in 2025) in the first quarter of 2025, reported.
        using var books = await NewBooksAsync();
        var original = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Einnahme", "AR-2025-007", "2025-03-03", "2025-03-10", null, Position(books.Einnahme, "Lieferung Modul", "USt0", 2_400.00m, 0m)));
        await PostOkAsync(books.Client, $"{books.Uva}/2025-Q1/meldung", new { gemeldetAm = "2025-04-14" });

        // Act: cancelled in November 2026, when 2026 no longer knows USt0.
        var storno = await PostOkAsync(books.Client, $"{books.Buchungen}/{original.GetProperty("id").GetGuid()}/storno", new { datum = "2026-11-20", begruendung = "Lieferung rückabgewickelt" });
        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");
        var q1 = await GetOkAsync(books.Client, $"{books.Uva}/2025-Q1");

        // Assert: the Storno takes the 2.400 out of Kennzahl 000 in Q4 2026, as USt0 put it in; Q1 2025 stays as reported.
        Assert.AreEqual("2026-11-20", storno.GetProperty("stichtag").GetString());
        Assert.AreEqual((0m, -2_400.00m), (Betrag(q4, "000"), Kennzahl(q4.GetProperty("kennzahlen"), "000").GetProperty("rechnerischBetrag").GetDecimal()), "Negative without tax: reported as zero, nothing to correct.");
        Assert.AreEqual(0m, Betrag(q4, "095"));
        Assert.IsFalse(q1.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean());
        Assert.AreEqual(2_400.00m, Betrag(q1, "000", "gemeldet"));
    }
    [TestMethod]
    public async Task Nachtrag_ShowsTheDifference_AndTheBerichtigungReportsItAsAReportOfItsOwn()
    {
        using var books = await NewBooksAsync();
        await WorkedQuarterAsync(books);
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });

        using var nothingYet = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-20" });
        using var intoOpenQuarter = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q4/nachtraege", Eingabe(books, "Ausgabe", "RE-2026-0300", "2026-10-20", "2026-10-21", null, Position(books.Ausgabe, "Kabel", "VSt20", 10m, 2m)));
        using var notInQ3 = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/nachtraege", Eingabe(books, "Ausgabe", "RE-2026-0301", "2026-09-20", "2026-10-02", null, Position(books.Ausgabe, "Kabel", "VSt20", 10m, 2m)));
        var mistake = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/nachtraege", Eingabe(books, "Ausgabe", "RE-2026-0299", "2026-09-18", "2026-09-19", null, Position(books.Ausgabe, "Doppelt erfasst", "VSt20", 1m, 0.20m)));
        using var takeBack = await books.Client.DeleteAsync($"{books.Buchungen}/{mistake.GetProperty("id").GetGuid()}");
        var nachtrag = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/nachtraege", Eingabe(books, "Ausgabe", "RE-2026-0245", "2026-09-18", "2026-09-20", null, Position(books.Ausgabe, "Ersatzsicherung", "VSt20", 50.00m, 10.00m)));
        var differs = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        using var tooEarly = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-09" });
        var corrected = await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-27" });
        using var again = await books.Client.PostAsJsonAsync($"{books.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-28" });

        Assert.AreEqual("Nichts zu berichtigen", (await ProblemAsync(nothingYet, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual(HttpStatusCode.Conflict, intoOpenQuarter.StatusCode, "An open quarter takes Buchungen the usual way.");
        Assert.IsTrue((await ErrorsAsync(notInQ3)).ContainsKey("zahlungsdatum"), "Paid in October: belongs to Q4, not into Q3.");
        Assert.AreEqual(HttpStatusCode.OK, takeBack.StatusCode, "A Nachtrag not yet reported can be taken back.");
        Assert.AreEqual("Geprueft", nachtrag.GetProperty("status").GetString());

        var zeitraum = differs.GetProperty("zeitraum");
        Assert.IsTrue(zeitraum.GetProperty("abweichung").GetBoolean());
        Assert.AreEqual(101.00m, zeitraum.GetProperty("gemeldet").GetProperty("ergebnis").GetProperty("betrag").GetDecimal(), "What was reported stays as reported.");
        Assert.AreEqual(111.00m, differs.GetProperty("ergebnis").GetProperty("betrag").GetDecimal(), "Today's data give 10,00 more Guthaben.");
        var abweichungen = differs.GetProperty("abweichungen").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "060", "095" }, abweichungen.Select(entry => entry.GetProperty("nummer").GetString()).ToArray());
        Assert.AreEqual(139.00m, abweichungen[0].GetProperty("gemeldet").GetDecimal());
        Assert.AreEqual(149.00m, abweichungen[0].GetProperty("heute").GetDecimal());
        Assert.AreEqual(10.00m, abweichungen[0].GetProperty("differenz").GetDecimal());
        Assert.AreEqual(-10.00m, abweichungen[1].GetProperty("differenz").GetDecimal());
        var cause = abweichungen[0].GetProperty("posten").EnumerateArray().Single();
        Assert.AreEqual(nachtrag.GetProperty("id").GetGuid(), cause.GetProperty("buchungId").GetGuid(), "The difference names the Buchung that causes it.");
        Assert.AreEqual("RE-2026-0245", differs.GetProperty("nachtraege").EnumerateArray().Single().GetProperty("belegnummer").GetString());
        Assert.AreEqual(139.00m, Betrag(differs, "060", "gemeldet"));
        Assert.Contains("10.11.2026", (await ErrorsAsync(tooEarly))["gemeldetAm"][0]);

        var afterwards = corrected.GetProperty("zeitraum");
        Assert.AreEqual("Berichtigt", afterwards.GetProperty("status").GetString());
        Assert.IsFalse(afterwards.GetProperty("abweichung").GetBoolean());
        Assert.IsTrue(afterwards.GetProperty("gemeldet").GetProperty("berichtigung").GetBoolean());
        Assert.AreEqual(111.00m, afterwards.GetProperty("gemeldet").GetProperty("ergebnis").GetProperty("betrag").GetDecimal());
        var chain = corrected.GetProperty("meldungen").EnumerateArray().ToList();
        Assert.HasCount(2, chain);
        Assert.AreEqual("2026-11-10", chain[0].GetProperty("gemeldetAm").GetString());
        Assert.AreEqual("2026-11-27", chain[1].GetProperty("gemeldetAm").GetString());
        Assert.IsEmpty(corrected.GetProperty("nachtraege").EnumerateArray().ToList());
        Assert.AreEqual(149.00m, Betrag(corrected, "060", "gemeldet"));
        Assert.AreEqual("Nichts zu berichtigen", (await ProblemAsync(again, HttpStatusCode.Conflict)).Title);

        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldungen = await context.Set<UvaMeldung>().AsNoTracking().Where(entry => entry.MandantId == books.MandantId).ToListAsync();
        var first = meldungen.Single(entry => !entry.IsBerichtigung);
        var berichtigung = meldungen.Single(entry => entry.IsBerichtigung);
        Assert.AreEqual(first.Id, berichtigung.BerichtigtMeldungId);
        Assert.AreEqual(-101.00m, first.Ergebnis, "The first report is not touched.");
        Assert.AreEqual("060: 139.00", first.Kennzahlen.Single(wert => wert.Kennzahl == "060").ToString());
        Assert.AreEqual(-111.00m, berichtigung.Ergebnis);
        var late = await context.Set<Buchung>().AsNoTracking().SingleAsync(buchung => buchung.Id == nachtrag.GetProperty("id").GetGuid());
        Assert.AreEqual(BuchungStatus.Gemeldet, late.Status);
        Assert.AreEqual(berichtigung.Id, late.MeldungId);
    }

    [TestMethod]
    public async Task NochOffen_CountsVorschlaegeAndBelegeOfThePeriod_AndBuchungenWithoutBeleg()
    {
        using var books = await NewBooksAsync();
        var mitBeleg = await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0310", "2026-11-03", "2026-11-04", null, Position(books.Ausgabe, "Kabel", "VSt20", 10m, 2m)));
        await PostOkAsync(books.Client, books.Buchungen, Eingabe(books, "Ausgabe", "RE-2026-0311", "2026-11-05", "2026-11-06", null, Position(books.Ausgabe, "Schrauben", "VSt20", 5m, 1m)));
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var data = new BuchungData(
                BuchungArt.Einnahme, books.Partner, "GS-2026-1001", new DateOnly(2026, 11, 5), new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 12), Zahlungsweg.Bank, null, null,
                [new BuchungPositionData("Einspeisung Oktober 2026", books.Einnahme, "RC", 158.59m, 0m, 158.59m, null)]);
            context.Add(Buchung.Propose(Guid.CreateVersion7(), books.MandantId, data, Herkunft.Email, "Postfach-Import", Today));

            // Unpaid under Istbesteuerung: confirming it would put it in no period yet, so it waits in none.
            context.Add(Buchung.Propose(Guid.CreateVersion7(), books.MandantId, data with { Belegnummer = "GS-2026-1002", Zahlungsdatum = null }, Herkunft.Email, null, Today));
            context.Add(Buchung.Propose(Guid.CreateVersion7(), books.MandantId, data with { Belegnummer = "GS-2026-0601", Belegdatum = new DateOnly(2026, 6, 5), Leistungsdatum = new DateOnly(2026, 5, 31), Zahlungsdatum = new DateOnly(2026, 6, 10) }, Herkunft.Email, null, Today));
            context.Add(NewBeleg(books.MandantId, new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero)));
            context.Add(NewBeleg(books.MandantId, new DateTimeOffset(2026, 9, 30, 21, 30, 0, TimeSpan.Zero)));
            var gelegt = NewBeleg(books.MandantId, new DateTimeOffset(2026, 11, 3, 8, 0, 0, TimeSpan.Zero));
            gelegt.LinkTo(await context.Set<Buchung>().SingleAsync(buchung => buchung.Id == mitBeleg.GetProperty("id").GetGuid()));
            context.Add(gelegt);
            await context.SaveChangesAsync();
        }

        var q4 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q4");
        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");

        var offen = q4.GetProperty("nochOffen");
        Assert.AreEqual(1, offen.GetProperty("vorschlaege").GetInt32());
        Assert.AreEqual(1, offen.GetProperty("belegeZuPruefen").GetInt32());
        Assert.AreEqual("RE-2026-0311", offen.GetProperty("ohneBeleg").EnumerateArray().Single().GetProperty("belegnummer").GetString());
        Assert.AreEqual(0m, Betrag(q4, "000"), "A Vorschlag counts nowhere.");
        Assert.AreEqual(1, q3.GetProperty("nochOffen").GetProperty("belegeZuPruefen").GetInt32(), "Received late on 30 September, Austrian time.");
        Assert.AreEqual(0, q3.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
    }

    [TestMethod]
    public async Task Uva_OfAnotherMandant_IsNotFound_AndClosedWithoutSecondFactorOrSession()
    {
        using var first = await NewBooksAsync();
        using var stranger = await NewBooksAsync(name: "Fremder Mandant");
        await PostOkAsync(first.Client, first.Buchungen, Eingabe(first, "Ausgabe", "WR-2026-117", "2026-07-14", "2026-07-28", null, Position(first.Ausgabe, "Wartung", "VSt20", 380.00m, 76.00m)));
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var nachtrag = Eingabe(first, "Ausgabe", "RE-FREMD", "2026-09-18", "2026-09-20", null, Position(first.Ausgabe, "Kabel", "VSt20", 10m, 2m));

        foreach (var client in new[] { stranger.Client, admin })
        {
            using var list = await client.GetAsync($"{first.Uva}?jahr=2026");
            using var get = await client.GetAsync($"{first.Uva}/2026-Q3");
            using var melden = await client.PostAsJsonAsync($"{first.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
            using var berichtigen = await client.PostAsJsonAsync($"{first.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-10" });
            using var nachtragen = await client.PostAsJsonAsync($"{first.Uva}/2026-Q3/nachtraege", nachtrag);
            foreach (var response in new[] { list, get, melden, berichtigen, nachtragen })
            {
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
            }
        }

        using var halfList = await passwordOnly.GetAsync($"{first.Uva}?jahr=2026");
        using var halfMelden = await passwordOnly.PostAsJsonAsync($"{first.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        using var noneGet = await anonymous.GetAsync($"{first.Uva}/2026-Q3");
        using var noneMelden = await anonymous.PostAsJsonAsync($"{first.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        Assert.AreEqual(HttpStatusCode.Forbidden, halfList.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, halfMelden.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, noneGet.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, noneMelden.StatusCode);

        var stillOpen = await GetOkAsync(first.Client, $"{first.Uva}/2026-Q3");
        Assert.AreEqual("Offen", stillOpen.GetProperty("zeitraum").GetProperty("status").GetString());
        Assert.AreEqual(76.00m, Betrag(stillOpen, "060"));
    }

    [TestMethod]
    public async Task Report_CannotBeChangedOrRemovedThroughTheApi_AndEveryStepIsInTheChangeLog()
    {
        using var books = await NewBooksAsync();
        await WorkedQuarterAsync(books);
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" });
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/nachtraege", Eingabe(books, "Ausgabe", "RE-2026-0245", "2026-09-18", "2026-09-20", null, Position(books.Ausgabe, "Ersatzsicherung", "VSt20", 50.00m, 10.00m)));
        await PostOkAsync(books.Client, $"{books.Uva}/2026-Q3/berichtigung", new { gemeldetAm = "2026-11-27" });

        using var put = await books.Client.PutAsJsonAsync($"{books.Uva}/2026-Q3/meldung", new { gemeldetAm = "2026-11-11" });
        using var delete = await books.Client.DeleteAsync($"{books.Uva}/2026-Q3/meldung");
        using var deleteBerichtigung = await books.Client.DeleteAsync($"{books.Uva}/2026-Q3/berichtigung");
        using var patch = await books.Client.PatchAsJsonAsync($"{books.Uva}/2026-Q3", new { gemeldetAm = "2026-11-11" });
        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=300");

        foreach (var response in new[] { put, delete, deleteBerichtigung, patch })
        {
            Assert.IsTrue(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{response.RequestMessage?.Method} {response.StatusCode}");
        }

        var q3 = await GetOkAsync(books.Client, $"{books.Uva}/2026-Q3");
        Assert.AreEqual("2026-11-10", q3.GetProperty("meldungen")[0].GetProperty("gemeldetAm").GetString());
        Assert.AreEqual("2026-11-27", q3.GetProperty("meldungen")[1].GetProperty("gemeldetAm").GetString());

        var entries = log!.Entries;
        Assert.IsTrue(entries.Any(entry => entry is { EntityType: "UvaMeldung", Action: "Created", EntityLabel: "UVA 3. Quartal 2026" }));
        Assert.IsTrue(entries.Any(entry => entry is { EntityType: "UvaMeldung", Action: "Created", EntityLabel: "Berichtigung UVA 3. Quartal 2026" }));
        Assert.AreEqual(9, entries.Count(entry => entry is { EntityType: "Buchung", Action: "Changed" }), "Eight Buchungen reported with Q3 (not the insurance without Vorsteuer), one Nachtrag with the Berichtigung.");
        Assert.IsFalse(entries.Any(entry => entry is { EntityType: "UvaMeldung", Action: "Changed" or "Deleted" }));
    }

    [TestMethod]
    public async Task DemoMode_HasTheFirstThreeQuartersReported_AndTheFourthOpen()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var own = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");

        var jahr = await GetOkAsync(demo, $"/api/mandanten/{sonnenstrom.Id}/uva?jahr=2026");
        var q3 = await GetOkAsync(demo, $"/api/mandanten/{sonnenstrom.Id}/uva/2026-Q3");
        var q4 = await GetOkAsync(demo, $"/api/mandanten/{sonnenstrom.Id}/uva/2026-Q4");

        var zeitraeume = jahr.GetProperty("zeitraeume").EnumerateArray().ToList();
        CollectionAssert.AreEqual(new[] { "Gemeldet", "Gemeldet", "Gemeldet", "Offen" }, zeitraeume.Select(z => z.GetProperty("status").GetString()).ToArray());
        CollectionAssert.AreEqual(new[] { "2026-05-12", "2026-08-11", "2026-11-10" }, zeitraeume.Take(3).Select(z => z.GetProperty("gemeldet").GetProperty("gemeldetAm").GetString()).ToArray());
        Assert.IsTrue(zeitraeume.All(z => !z.GetProperty("abweichung").GetBoolean()), "What was reported is what the books say.");
        Assert.IsFalse(string.IsNullOrEmpty(q3.GetProperty("meldungen")[0].GetProperty("erfasstVon").GetString()), "Marked by the demo user.");
        Assert.IsEmpty(q3.GetProperty("nachtraege").EnumerateArray().ToList());
        Assert.AreEqual(1, q3.GetProperty("nochOffen").GetProperty("unbezahlt").GetArrayLength(), "The phone bill of September is still unpaid.");
        Assert.AreEqual(0m, Kennzahl(q4.GetProperty("kennzahlen"), "060").GetProperty("posten").EnumerateArray()
            .Where(posten => posten.GetProperty("belegnummer").GetString() == "RE-2026-0231").Sum(posten => posten.GetProperty("betrag").GetDecimal()),
            "Paid in October and cancelled in October: both in Q4, together zero.");
    }

    private static Beleg NewBeleg(Guid mandantId, DateTimeOffset eingegangenAm) =>
        Beleg.Create(
            Guid.CreateVersion7(),
            mandantId,
            Guid.NewGuid().ToString("N"),
            "Rechnung.pdf",
            "application/pdf",
            1_024,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())),
            Herkunft.Upload,
            null,
            eingegangenAm);

    /// <summary>A clock that stands still, so that „running“ and „over“ do not depend on the day the tests run.</summary>
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
