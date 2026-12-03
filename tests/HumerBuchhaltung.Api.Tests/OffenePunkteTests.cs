using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The start page through the API: what is open in a Mandant for a year, each figure equal to the list
/// it leads to, the deadlines, the running quarter and the next step. Today is fixed to Monday,
/// 30 November 2026: the third quarter is due since 15 November, the fourth is running. All values fictitious.
/// </summary>
[TestClass]
public sealed class OffenePunkteTests
{
    private static readonly DateTimeOffset Today = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
    private static ApiFactory s_factory = null!;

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

    [TestMethod]
    public async Task OffenePunkte_OfAMandantWithOneOfEachKind_AreTheLengthsOfTheListsBehindThem()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await books.VorlageAsync(erwartetAb: "2026-09-01");

        // September's credit note with its Beleg; October's is missing; November's waits in the Eingang.
        var september = await books.BuchungAsync("Einnahme", "GS-2026-09", "2026-10-05", "2026-10-12", books.Gutschrift(180.00m), leistungsdatum: "2026-09-30");
        await books.UploadAsync(TestFiles.Pdf("Gutschrift September"), september);
        await books.VorschlagAsync("GS-2026-11", new DateOnly(2026, 11, 28), new DateOnly(2026, 11, 30), new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero));

        // A repair without Beleg counts; a cancelled invoice has its Beleg, and its Storno needs none.
        await books.BuchungAsync("Ausgabe", "WR-2026-117", "2026-11-10", "2026-11-12", books.Reparatur(380.00m, 76.00m));
        var falsch = await books.BuchungAsync("Ausgabe", "RE-2026-0231", "2026-10-20", "2026-10-22", books.Reparatur(100.00m, 20.00m));
        await books.UploadAsync(TestFiles.Pdf("Rechnung RE-2026-0231"), falsch);
        await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{falsch}/storno", new { datum = "2026-11-03", begruendung = "Falscher Stundensatz" }));

        // A Beleg waiting for the Belegprüfung.
        await books.UploadAsync(TestFiles.Pdf("Kassenbon Baumarkt"), buchungId: null);

        var offen = await books.OffenePunkteAsync(2026);

        Assert.AreEqual(2026, offen.GetProperty("jahr").GetInt32());
        Assert.AreEqual("2026-11-30", offen.GetProperty("heute").GetString());
        Assert.AreEqual((1, "2026-11-27"), Wartend(offen, "eingang"));
        Assert.AreEqual((1, "2026-11-30"), Wartend(offen, "belege"));
        Assert.AreEqual(1, offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(456.00m, offen.GetProperty("ohneBeleg").GetProperty("summe").GetDecimal(), "380,00 + 76,00 gross; the Storno and the Vorschlag do not count.");

        // Each count is the length of the list it opens.
        var belegpruefung = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/belege?filter=Offen");
        var buchungsliste = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/buchungen?jahr=2026");
        var ohneBelegInListe = buchungsliste.GetProperty("buchungen").EnumerateArray()
            .Count(buchung => buchung.GetProperty("belegIds").GetArrayLength() == 0 && buchung.GetProperty("stornoVonId").ValueKind == JsonValueKind.Null);
        Assert.AreEqual(belegpruefung.GetArrayLength(), offen.GetProperty("belege").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(ohneBelegInListe, offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32());

        var fehlend = offen.GetProperty("fehlend").EnumerateArray().ToList();
        Assert.HasCount(1, fehlend);
        Assert.AreEqual("Oktober 2026", fehlend[0].GetProperty("zeitraum").GetString());
        Assert.AreEqual(books.VorlageId, fehlend[0].GetProperty("vorlageId").GetGuid());
        Assert.AreEqual("2026-10-31", fehlend[0].GetProperty("leistungsdatum").GetString(), "What the link „Buchung erfassen“ needs.");

        var fristen = offen.GetProperty("fristen").EnumerateArray().ToList();
        Assert.HasCount(2, fristen);
        Assert.AreEqual(("Uva", "UVA 3. Quartal 2026", "2026-11-16", -14, true, 2026, "2026-Q3"), Frist(fristen[0]), "Not reported and overdue: it comes first. The 15th was a Sunday, so it was due on Monday.");
        Assert.AreEqual(("Uva", "UVA 4. Quartal 2026", "2027-02-15", 77, false, 2026, "2026-Q4"), Frist(fristen[1]));

        var laufend = offen.GetProperty("laufend");
        Assert.AreEqual(("4. Quartal 2026", "2026-10-01", "2026-12-31"), (laufend.GetProperty("bezeichnung").GetString(), laufend.GetProperty("von").GetString(), laufend.GetProperty("bis").GetString()));
        var uva = laufend.GetProperty("uva");
        var q4 = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/uva/2026-Q4");
        Assert.AreEqual("2026-Q4", uva.GetProperty("kennung").GetString());
        Assert.AreEqual(((string?)"Guthaben", (decimal?)76.00m), Ergebnis(uva), "76,00 Vorsteuer of the repair; the cancelled invoice and its Storno in the quarter cancel out.");
        Assert.AreEqual(Ergebnis(q4.GetProperty("zeitraum")), Ergebnis(uva), "The same figure the UVA page shows.");
        Assert.AreEqual((3, 1), (laufend.GetProperty("vorlagen").GetProperty("erwartet").GetInt32(), laufend.GetProperty("vorlagen").GetProperty("da").GetInt32()), "October, November, December expected; November waits in the Eingang.");

        Assert.AreEqual("Eingang", offen.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task OffenePunkte_OfAMandantWithNothingOpen_SayAllIsDone()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await StartBooks.OkAsync(await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" }));

        var offen = await books.OffenePunkteAsync(2026);

        Assert.AreEqual((0, (string?)null), Wartend(offen, "eingang"));
        Assert.AreEqual((0, (string?)null), Wartend(offen, "belege"));
        Assert.AreEqual((0, 0.00m), (offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32(), offen.GetProperty("ohneBeleg").GetProperty("summe").GetDecimal()));
        Assert.AreEqual(0, offen.GetProperty("fehlend").GetArrayLength());
        Assert.AreEqual(("Uva", "UVA 4. Quartal 2026", "2027-02-15", 77, false, 2026, "2026-Q4"), Frist(offen.GetProperty("fristen").EnumerateArray().Single()), "The reported quarter is done.");
        Assert.AreEqual(0, offen.GetProperty("laufend").GetProperty("vorlagen").GetProperty("erwartet").GetInt32());
        Assert.AreEqual("Erledigt", offen.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task OffenePunkte_WithoutUva_LeaveOutDeadlinesAndResult_ButShowTheRest()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: null);
        await books.VorlageAsync(erwartetAb: "2026-10-01");
        await books.BuchungAsync("Ausgabe", "WR-2026-201", "2026-11-10", "2026-11-12", books.Reparatur(100.00m, 0.00m, "VSt0"));

        var offen = await books.OffenePunkteAsync(2026);

        Assert.AreEqual(0, offen.GetProperty("fristen").GetArrayLength(), "Without UVA nothing is due.");
        var laufend = offen.GetProperty("laufend");
        Assert.AreEqual(JsonValueKind.Null, laufend.GetProperty("uva").ValueKind);
        Assert.AreEqual(("4. Quartal 2026", "2026-10-01", "2026-12-31"), (laufend.GetProperty("bezeichnung").GetString(), laufend.GetProperty("von").GetString(), laufend.GetProperty("bis").GetString()), "The calendar quarter instead.");
        Assert.AreEqual((3, 0), (laufend.GetProperty("vorlagen").GetProperty("erwartet").GetInt32(), laufend.GetProperty("vorlagen").GetProperty("da").GetInt32()));
        Assert.AreEqual("Oktober 2026", offen.GetProperty("fehlend").EnumerateArray().Single().GetProperty("zeitraum").GetString());
        Assert.AreEqual((1, 100.00m), (offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32(), offen.GetProperty("ohneBeleg").GetProperty("summe").GetDecimal()));
        Assert.AreEqual("Fehlend", offen.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task OffenePunkte_OfAPastYear_HaveNoRunningPeriod_ButTheDeadlinesOfToday()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");

        var offen = await books.OffenePunkteAsync(2025);
        var ohneRegelwerk = await books.OffenePunkteAsync(2010);

        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("laufend").ValueKind);
        CollectionAssert.AreEqual(new[] { "2026-Q3", "2026-Q4" }, offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()).ToArray());
        Assert.AreEqual("Frist", offen.GetProperty("naechsterSchritt").GetString(), "The third quarter is overdue.");
        Assert.AreEqual(2010, ohneRegelwerk.GetProperty("jahr").GetInt32(), "A year without rule set is no reason to fail.");
    }

    [TestMethod]
    public async Task Year2024_WithRulesButWithoutData_StaysQuiet_OnTheStartPageInThePrueflaufAndTheCounters()
    {
        // Arrange: a profile with quarterly UVA since 2024, but the books start in 2026.
        using var books = await StartBooks.NewAsync(s_factory, uva: null);
        await StartBooks.CreateAsync(books.Client, $"{books.Path}/steuerprofile", new
        {
            validFrom = "2024-01-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            verzichtAufKleinunternehmerbefreiung = true,
            uvaZeitraum = "Quartal",
            versteuerungsart = "Istbesteuerung",
        });
        await books.BuchungAsync("Ausgabe", "WR-2026-301", "2026-11-10", "2026-11-12", books.Reparatur(100.00m, 20.00m));

        // Act
        var offen = await books.OffenePunkteAsync(2024);
        using var lauf = await books.Client.PostAsJsonAsync($"{books.Path}/pruefung/laeufe", new { jahr = 2024 });
        using var kleinunternehmer = await books.Client.GetAsync($"{books.Path}/rechnungen/kleinunternehmer?jahr=2024");
        using var gsvg = await books.Client.GetAsync($"{books.Path}/gsvg-ausnahmen/stand?jahr=2024");

        // Assert: only the deadlines of today (every quarter of 2026 counts as kept here); nothing of 2024 or 2025 is claimed.
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("laufend").ValueKind);
        Assert.AreEqual(0, offen.GetProperty("fehlend").GetArrayLength());
        CollectionAssert.AreEqual(new[] { "2026-Q1", "2026-Q2", "2026-Q3", "2026-Q4" }, offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()).ToArray());
        var pruefung = await StartBooks.OkAsync(lauf);
        Assert.IsTrue(pruefung.GetProperty("regelwerk").GetBoolean());
        Assert.AreEqual(0, pruefung.GetProperty("offen").GetArrayLength(), pruefung.GetProperty("offen").ToString());
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, kleinunternehmer.StatusCode);
        Assert.AreEqual("Kleinunternehmerregelung nicht abgebildet", (await kleinunternehmer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, gsvg.StatusCode);
        Assert.AreEqual("Grenzen nicht abgebildet", (await gsvg.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [TestMethod]
    public async Task OffenePunkte_WithoutOrWithAnImpossibleYear_AreRefusedInGerman()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");

        using var ohne = await books.Client.GetAsync($"{books.Path}/offene-punkte");
        using var zuFrueh = await books.Client.GetAsync($"{books.Path}/offene-punkte?jahr=1999");
        using var leer = await books.Client.GetAsync($"{books.Path}/offene-punkte?jahr=");

        Assert.AreEqual(HttpStatusCode.BadRequest, ohne.StatusCode);
        Assert.Contains("Jahr", await ohne.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.BadRequest, zuFrueh.StatusCode);
        Assert.Contains("zwischen 2000 und 2100", await zuFrueh.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.BadRequest, leer.StatusCode);
    }

    [TestMethod]
    public async Task OffenePunkte_OfAnotherMandant_AreNotFound_AndClosedWithoutSecondFactorOrSession()
    {
        using var first = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        using var stranger = await StartBooks.NewAsync(s_factory, uva: "Quartal", name: "Fremder Mandant");
        await first.BuchungAsync("Ausgabe", "WR-2026-117", "2026-11-10", "2026-11-12", first.Reparatur(380.00m, 76.00m));
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var path = $"{first.Path}/offene-punkte?jahr=2026";

        using var foreign = await stranger.Client.GetAsync(path);
        using var asAdmin = await admin.GetAsync(path);
        using var half = await passwordOnly.GetAsync(path);
        using var none = await anonymous.GetAsync(path);
        var own = await stranger.OffenePunkteAsync(2026);

        Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode, "The administrator right gives no access to a Mandant's data.");
        Assert.AreEqual(HttpStatusCode.Forbidden, half.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.AreEqual(0, own.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32(), "The other Mandant's Buchung does not count here.");
    }

    internal static (int Anzahl, string? Aeltester) Wartend(JsonElement offen, string name)
    {
        var wartend = offen.GetProperty(name);
        return (wartend.GetProperty("anzahl").GetInt32(), wartend.GetProperty("aeltester").GetString());
    }

    internal static (string?, string?, string?, int, bool, int, string?) Frist(JsonElement frist) =>
        (frist.GetProperty("art").GetString(),
            frist.GetProperty("titel").GetString(),
            frist.GetProperty("faelligAm").GetString(),
            frist.GetProperty("tageBis").GetInt32(),
            frist.GetProperty("ueberfaellig").GetBoolean(),
            frist.GetProperty("jahr").GetInt32(),
            frist.GetProperty("zeitraum").GetString());

    internal static (string?, decimal?) Ergebnis(JsonElement zeitraum) =>
        zeitraum.GetProperty("ergebnis") is { ValueKind: JsonValueKind.Object } ergebnis
            ? (ergebnis.GetProperty("art").GetString(), ergebnis.GetProperty("betrag").GetDecimal())
            : (null, null);

    internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

/// <summary>
/// A fictitious PV business for the start page: a buyer of the feed-in and a supplier, a Kategorie for
/// each side, optionally a Steuerprofil with UVA from 1 July 2026, and a person who works in it.
/// </summary>
internal sealed class StartBooks(ApiFactory factory, HttpClient client, Guid mandantId, Guid abnehmer, Guid lieferant, Guid einspeisung, Guid instandhaltung) : IDisposable
{
    private sealed record MandantRow(Guid Id);

    private sealed record Stored(Guid Id);

    public HttpClient Client => client;

    public Guid MandantId => mandantId;

    public string Path => $"/api/mandanten/{mandantId}";

    public Guid VorlageId { get; private set; }

    public static async Task<StartBooks> NewAsync(ApiFactory factory, string? uva, string name = "Sonnenstrom Muster")
    {
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        Guid mandantId;
        using (admin)
        {
            (client, var user) = await factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        if (uva is not null)
        {
            await CreateAsync(client, $"{path}/steuerprofile", new
            {
                validFrom = "2026-07-01",
                gewinnermittlung = "EinnahmenAusgabenRechnung",
                umsatzsteuer = "Regelbesteuerung",
                verzichtAufKleinunternehmerbefreiung = true,
                uvaZeitraum = uva,
                versteuerungsart = "Istbesteuerung",
            });
        }

        var abnehmer = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Stromabnehmer Muster AG", isCustomer = true });
        var lieferant = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Elektro Probe", isSupplier = true });
        var einspeisung = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });
        var instandhaltung = await CreateAsync(client, $"{path}/kategorien", new { name = "Instandhaltung", kind = "Ausgabe", isActive = true });
        return new StartBooks(factory, client, mandantId, abnehmer, lieferant, einspeisung, instandhaltung);
    }

    public void Dispose() => client.Dispose();

    public object Gutschrift(decimal netto) =>
        new { bezeichnung = "Einspeisung", kategorieId = einspeisung, steuerschluessel = "RC", netto, umsatzsteuer = 0m, brutto = netto };

    public object Reparatur(decimal netto, decimal steuer, string schluessel = "VSt20") =>
        new { bezeichnung = "Reparatur Wechselrichter", kategorieId = instandhaltung, steuerschluessel = schluessel, netto, umsatzsteuer = steuer, brutto = netto + steuer };

    /// <summary>A monthly credit note of 180,00 € from the buyer, expected from <paramref name="erwartetAb"/>.</summary>
    public async Task VorlageAsync(string erwartetAb)
    {
        var vorlage = await CreateAsync(client, $"{Path}/vorlagen", new
        {
            bezeichnung = "Gutschrift Einspeisung",
            art = "Einnahme",
            geschaeftspartnerId = abnehmer,
            kategorieId = einspeisung,
            steuerschluessel = "RC",
            rhythmus = "Monatlich",
            erwartetBrutto = 180.00m,
            zahlungsweg = "Bank",
            erwartetAb,
            isActive = true,
        });
        VorlageId = vorlage;
    }

    /// <summary>Enters a confirmed Buchung through the API; an Einnahme from the buyer, an Ausgabe to the supplier.</summary>
    public async Task<Guid> BuchungAsync(string art, string belegnummer, string belegdatum, string? zahlungsdatum, object position, string? leistungsdatum = null)
    {
        using var response = await client.PostAsJsonAsync($"{Path}/buchungen", new
        {
            art,
            geschaeftspartnerId = art == "Einnahme" ? abnehmer : lieferant,
            belegnummer,
            belegdatum,
            leistungsdatum,
            zahlungsdatum,
            zahlungsweg = "Bank",
            positionen = new[] { position },
        });
        return (await OkAsync(response)).GetProperty("id").GetGuid();
    }

    /// <summary>A credit note an import prepared, written straight into the database: it waits in the Eingang.</summary>
    public async Task VorschlagAsync(string belegnummer, DateOnly belegdatum, DateOnly leistungsdatum, DateTimeOffset eingegangen)
    {
        var data = new BuchungData(
            BuchungArt.Einnahme,
            abnehmer,
            belegnummer,
            belegdatum,
            leistungsdatum,
            null,
            Zahlungsweg.Bank,
            null,
            null,
            [new BuchungPositionData("Einspeisung", einspeisung, "RC", 180.00m, 0m, 180.00m, null)]);
        await using var context = StandaloneAppDbContext.Create(factory.ConnectionString);
        context.Add(Buchung.Propose(Guid.CreateVersion7(), mandantId, data, Herkunft.Email, "Testimport", eingegangen));
        await context.SaveChangesAsync();
    }

    public async Task UploadAsync(byte[] content, Guid? buchungId)
    {
        using var response = await BelegeTests.UploadAsync(client, Path, content, "Beleg.pdf", buchungId is { } id ? $"?buchungId={id}" : string.Empty);
        await OkAsync(response);
    }

    public Task<JsonElement> OffenePunkteAsync(int jahr) => GetOkAsync(client, $"{Path}/offene-punkte?jahr={jahr}");

    public static async Task<JsonElement> GetOkAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return await OkAsync(response);
    }

    public static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    public static async Task<Guid> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!.Id;
    }
}
