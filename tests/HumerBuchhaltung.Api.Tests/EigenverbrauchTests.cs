using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Eigenverbrauch through the API: sources, invoices, the calculation, taking a year over into the
/// books with its PDF annex, taking it back, and who may do it. Fictitious figures of a house with a
/// 6,6 kWp roof plant and a storage; a meadow with trackers is a second site that does not count.
/// </summary>
[TestClass]
public sealed class EigenverbrauchTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    internal sealed record Stored(Guid Id, JsonElement Data);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with two sites, plants, the Kategorie „Eigenverbrauch“, two suppliers and the Beteiligten, and a client of a person who may work in it.</summary>
    internal sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Haus, Guid Wiese, Guid StromAlt, Guid StromNeu, Guid Beteiligte, Guid? Kategorie) : IDisposable
    {
        public string Eigenverbrauch(int jahr = 2026) => $"{Path}/eigenverbrauch/{jahr}/{Haus}";

        public string Get(int jahr = 2026) => $"{Path}/eigenverbrauch?jahr={jahr}";

        public string Uebernahme(int jahr = 2026) => $"{Eigenverbrauch(jahr)}/uebernahme";

        public void Dispose() => Client.Dispose();
    }

    /// <summary>February after the year: 2026 has ended and can be taken over, the fourth quarter is due for its UVA.</summary>
    internal static readonly DateTimeOffset Heute = new(2027, 2, 20, 10, 0, 0, TimeSpan.Zero);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTime(Heute));
            },
        };
        await s_factory.InitializeAsync();
    }

    /// <summary>A clock that stands still, so that a running or ended year does not depend on the day the tests run.</summary>
    internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    internal static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster", bool mitKategorie = true, AppUser? alsoFor = null, ApiFactory? factory = null)
    {
        factory ??= s_factory;
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds });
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

        // The meadow sorts first by name; the house is chosen because it has the meter for electricity bought.
        var wiese = await CreateAsync(client, $"{path}/standorte", new { name = "Musterwiese" });
        var haus = await CreateAsync(client, $"{path}/standorte", new { name = "Wohnhaus" });
        await CreateAsync(client, $"{path}/anlagen", new { standortId = wiese.Id, name = "PV Tracker", kind = "Photovoltaik", powerKwp = 18.4m, einspeisung = "Volleinspeisung", inOperationSince = "2013-05-14" });
        var dach = await CreateAsync(client, $"{path}/anlagen", new { standortId = haus.Id, name = "PV Dach", kind = "Photovoltaik", powerKwp = 6.6m, einspeisung = "Ueberschuss", inOperationSince = "2024-09-16" });
        await CreateAsync(client, $"{path}/anlagen", new { standortId = haus.Id, name = "Speicher", kind = "Speicher", capacityKwh = 12.8m, einspeisung = "Keine", inOperationSince = "2024-08-12" });
        await CreateAsync(client, $"{path}/zaehlpunkte", new { standortId = haus.Id, label = "Bezug Haus", direction = "Bezug" });
        await CreateAsync(client, $"{path}/zaehlpunkte", new { standortId = haus.Id, label = "Einspeisung Haus", direction = "Einspeisung", technischeAnlageId = dach.Id });
        Guid? kategorie = mitKategorie
            ? (await CreateAsync(client, $"{path}/kategorien", new
            {
                name = "Eigenverbrauch",
                kind = "Einnahme",
                isActive = true,
                auswertungszeilen = new[] { new { jahr = 2025, zeile = "Eigenverbrauch" }, new { jahr = 2026, zeile = "Eigenverbrauch" } },
            })).Id
            : null;
        var alt = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Strom Muster AG", isSupplier = true });
        var neu = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Energie Beispiel GmbH", isSupplier = true });
        var beteiligte = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Beteiligte (privat)", isCustomer = true, defaultKategorieId = kategorie });
        return new Books(client, user, mandantId, path, haus.Id, wiese.Id, alt.Id, neu.Id, beteiligte.Id, kategorie);
    }

    internal static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    internal static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        return await OkAsync(response);
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    internal static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    internal static async Task<JsonElement> JahrAsync(Books books, int jahr = 2026) =>
        await books.Client.GetFromJsonAsync<JsonElement>(books.Get(jahr));

    internal static int Version(JsonElement jahr) => jahr.GetProperty("version").GetInt32();

    internal static object Quelle(string menge, string art, decimal kwh, int version, decimal? beginn = null, decimal? ende = null, int jahr = 2026) =>
        new { menge, art, kwh, zaehlerstandBeginn = beginn, zaehlerstandEnde = ende, von = $"{jahr}-01-01", bis = $"{jahr}-12-31", version };

    internal static object Rechnung(Guid lieferant, string von, string bis, decimal kwh, decimal kosten, int version) =>
        new { von, bis, lieferantId = lieferant, kwh, energiekostenNetto = kosten, version };

    /// <summary>
    /// The worked year: Zukauf 2.815 kWh by the meter and 2.801,4 by the invoices, Erzeugung 6.930, Verkauf 3.560,
    /// three invoices across a change of supplier in June. 3.370 kWh × 5,9 Cent = 198,83 €.
    /// </summary>
    internal static async Task<JsonElement> WorkedYearAsync(Books books, int j = 2026, bool zukaufspreis = true)
    {
        var pfad = books.Eigenverbrauch(j);
        var jahr = await JahrAsync(books, j);
        if (zukaufspreis)
        {
            jahr = await BewertungAsync(books, jahr, j, "Durchschnittspreis");
        }

        jahr = await PostOkAsync(books.Client, $"{pfad}/quellen", Quelle("Zukauf", "Zaehlerstand", 2_815m, Version(jahr), 41_250m, 44_065m, j));
        jahr = await PostOkAsync(books.Client, $"{pfad}/quellen", Quelle("Zukauf", "Lieferantenrechnungen", 2_801.4m, Version(jahr), jahr: j));
        jahr = await PostOkAsync(books.Client, $"{pfad}/quellen", Quelle("Erzeugung", "Wechselrichterportal", 6_930m, Version(jahr), jahr: j));
        jahr = await PostOkAsync(books.Client, $"{pfad}/quellen", Quelle("Verkauf", "Netzbetreiber", 3_560m, Version(jahr), jahr: j));
        jahr = await PostOkAsync(books.Client, $"{pfad}/rechnungen", Rechnung(books.StromAlt, $"{j}-01-01", $"{j}-04-30", 1_120m, 66.08m, Version(jahr)));
        jahr = await PostOkAsync(books.Client, $"{pfad}/rechnungen", Rechnung(books.StromAlt, $"{j}-05-01", $"{j}-05-31", 180m, 10.80m, Version(jahr)));
        return await PostOkAsync(books.Client, $"{pfad}/rechnungen", Rechnung(books.StromNeu, $"{j}-06-01", $"{j}-12-31", 1_501.4m, 87.08m, Version(jahr)));
    }

    /// <summary>Chooses the valuation of the year: by the purchase price, or by an own value with its source.</summary>
    internal static async Task<JsonElement> BewertungAsync(Books books, JsonElement jahr, int j, string methode, decimal? cent = null, string? quelle = null) =>
        await OkAsync(await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch(j)}/einstellungen", new
        {
            methode,
            eigenerWertCent = cent,
            eigenerWertQuelle = quelle,
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis.",
            umsatzsteuer = "KeineUmsatzsteuer",
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version = Version(jahr),
        }));

    private static JsonElement Menge(JsonElement jahr, string menge) =>
        jahr.GetProperty("berechnung").GetProperty("mengen").EnumerateArray().Single(stand => stand.GetProperty("menge").GetString() == menge);

    private static JsonElement Ergebnis(JsonElement jahr) => jahr.GetProperty("berechnung").GetProperty("ergebnis");

    private static async Task<JsonElement> UebernehmenAsync(Books books, JsonElement jahr) =>
        await PostOkAsync(books.Client, books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });

    /// <summary>
    /// Marks a quarter as reported as the UVA does: a report, and every paid Buchung of the quarter that feeds a Kennzahl
    /// marked Gemeldet with it.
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
            new DateOnly(jahr, 12, 31),
            [new("000", 0m), new("095", 0m)],
            0m,
            $"Regelwerk {jahr}",
            new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
        context.Add(meldung);
        var buchungen = await context.Set<Buchung>()
            .Where(buchung => buchung.MandantId == books.MandantId && buchung.Status == BuchungStatus.Geprueft && buchung.Zahlungsdatum != null)
            .ToListAsync();
        foreach (var buchung in buchungen.Where(buchung => meldung.Von <= buchung.Zahlungsdatum && buchung.Zahlungsdatum <= meldung.Bis
            && !BuchungPerioden.BeruehrtKeineKennzahl(buchung.Positionen.Select(position => position.Steuerschluessel), jahr)))
        {
            buchung.MarkGemeldet(meldung.Id);
        }

        await context.SaveChangesAsync();
    }

    [TestMethod]
    public async Task Year_StartsOnTheSiteWithTheHouseMeter_WithTheStandardSettings_AndIsStoredWithItsFirstChange()
    {
        using var books = await NewBooksAsync();

        var leer = await JahrAsync(books);
        var erste = await PostOkAsync(books.Client, $"{books.Eigenverbrauch()}/quellen", Quelle("Erzeugung", "Wechselrichterportal", 6_930m, 0));

        Assert.AreEqual((books.Haus, "Wohnhaus", false, 0), (leer.GetProperty("standortId").GetGuid(), leer.GetProperty("standortName").GetString(), leer.GetProperty("angelegt").GetBoolean(), Version(leer)));
        Assert.IsTrue(leer.GetProperty("standorte")[0].GetProperty("hauszaehler").GetBoolean());
        Assert.AreEqual(2, leer.GetProperty("standorte").GetArrayLength());
        var einstellungen = leer.GetProperty("einstellungen");
        Assert.AreEqual(("EigenerWert", "Energiepreis", "KeineUmsatzsteuer"), (einstellungen.GetProperty("methode").GetString(), einstellungen.GetProperty("preisbestandteile").GetString(), einstellungen.GetProperty("umsatzsteuer").GetString()));
        Assert.AreEqual(JsonValueKind.Null, einstellungen.GetProperty("eigenerWertCent").ValueKind, "The family's way, the value still to be entered.");
        Assert.Contains("Steuerberater", einstellungen.GetProperty("umsatzsteuerBegruendung").GetString()!);
        CollectionAssert.AreEqual(new[] { "Zukauf", "Erzeugung", "Verkauf", "EigenerWert" }, leer.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray(), "No invoice is asked for.");
        Assert.AreEqual(JsonValueKind.Null, Ergebnis(leer).ValueKind);
        Assert.AreEqual(books.Kategorie, leer.GetProperty("kategorien")[0].GetProperty("id").GetGuid());
        Assert.AreEqual(books.Beteiligte, leer.GetProperty("vorgeschlagenerPartnerId").GetGuid(), "Its usual Kategorie is the Eigenverbrauch.");
        CollectionAssert.AreEqual(new[] { "EVUSt20" }, leer.GetProperty("steuerschluessel").EnumerateArray().Select(key => key.GetProperty("code").GetString()).ToArray());
        Assert.AreEqual(EigenverbrauchRechner.RundungsregelEigenerWert, leer.GetProperty("rundungsregel").GetString(), "The own value counts as entered; only the amount is rounded.");

        Assert.IsTrue(erste.GetProperty("angelegt").GetBoolean());
        Assert.AreEqual(1, Version(erste));
        Assert.IsTrue(Menge(erste, "Erzeugung").GetProperty("quellen")[0].GetProperty("gewaehlt").GetBoolean(), "The first source of a quantity is chosen by itself.");
        Assert.AreEqual(6_930m, Menge(erste, "Erzeugung").GetProperty("kwh").GetDecimal());
    }

    [TestMethod]
    public async Task VolleinspeisungAtTheSameSite_DoesNotCountForTheProductionPerKwp()
    {
        using var books = await NewBooksAsync();
        await CreateAsync(books.Client, $"/api/mandanten/{books.MandantId}/anlagen", new { standortId = books.Haus, name = "PV Carport", kind = "Photovoltaik", powerKwp = 10m, einspeisung = "Volleinspeisung", inOperationSince = "2020-03-02" });

        var berechnung = (await WorkedYearAsync(books)).GetProperty("berechnung");

        Assert.AreEqual((6.6m, 1_050m), (berechnung.GetProperty("leistungKwp").GetDecimal(), berechnung.GetProperty("ertragJeKwp").GetDecimal()));
        Assert.Contains("(PV Carport, 10 kWp)", berechnung.GetProperty("befunde").EnumerateArray().Single(befund => befund.GetProperty("code").GetString() == "ErtragJeKwp").GetProperty("text").GetString()!);
    }

    [TestMethod]
    public async Task SourcesAndInvoices_GiveTheResult_AndAPersonChoosesBetweenDifferingSources()
    {
        using var books = await NewBooksAsync();

        var jahr = await WorkedYearAsync(books);

        var berechnung = jahr.GetProperty("berechnung");
        Assert.AreEqual((3_370m, 0.059m, 198.83m, 0m, 198.83m), (
            Ergebnis(jahr).GetProperty("kwh").GetDecimal(),
            Ergebnis(jahr).GetProperty("durchschnittspreis").GetDecimal(),
            Ergebnis(jahr).GetProperty("betragNetto").GetDecimal(),
            Ergebnis(jahr).GetProperty("umsatzsteuer").GetDecimal(),
            Ergebnis(jahr).GetProperty("betragBrutto").GetDecimal()));
        Assert.AreEqual((2_801.4m, 163.96m, 0.058528m), (berechnung.GetProperty("preis").GetProperty("kwhSumme").GetDecimal(), berechnung.GetProperty("preis").GetProperty("kostenSumme").GetDecimal(), berechnung.GetProperty("preis").GetProperty("exakt").GetDecimal()));
        Assert.AreEqual(197.24m, berechnung.GetProperty("betragMitExaktemPreis").GetDecimal());
        Assert.AreEqual(6_185m, berechnung.GetProperty("standortverbrauchKwh").GetDecimal());
        Assert.AreEqual(1_050m, berechnung.GetProperty("ertragJeKwp").GetDecimal(), "Only the roof plant of the house counts.");
        Assert.AreEqual("Energie Beispiel GmbH", berechnung.GetProperty("rechnungen")[2].GetProperty("lieferantName").GetString());
        var zukauf = Menge(jahr, "Zukauf").GetProperty("quellen");
        Assert.AreEqual((-13.6m, -0.48m), (zukauf[1].GetProperty("differenzKwh").GetDecimal(), zukauf[1].GetProperty("differenzProzent").GetDecimal()));

        // The invoices are the valid figure for Zukauf: one click, and the comparison turns around.
        var rechnungen = zukauf[1].GetProperty("id").GetGuid();
        using var stale = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen/{rechnungen}/wahl", new { version = Version(jahr) - 1 });
        var gewaehlt = await PostOkAsync(books.Client, $"{books.Eigenverbrauch()}/quellen/{rechnungen}/wahl", new { version = Version(jahr) });

        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(stale)).Title);
        Assert.AreEqual(2_801.4m, Menge(gewaehlt, "Zukauf").GetProperty("kwh").GetDecimal());
        Assert.AreEqual(13.6m, Menge(gewaehlt, "Zukauf").GetProperty("quellen")[0].GetProperty("differenzKwh").GetDecimal());
        Assert.AreEqual(198.83m, Ergebnis(gewaehlt).GetProperty("betragNetto").GetDecimal(), "Zukauf does not change the Eigenverbrauch.");
        Assert.AreEqual(Version(jahr) + 1, Version(gewaehlt));
    }

    [TestMethod]
    public async Task WrongInput_IsRefusedField_ByField_AndAForeignSupplierIsNotFound()
    {
        using var books = await NewBooksAsync();
        using var other = await NewBooksAsync("Anderer Mandant");

        using var leer = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", new { version = 0 });
        using var zuGenau = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Netzbetreiber", 2_815.0001m, 0));
        using var zaehler = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Zaehlerstand", 3_000m, 0, 41_250m, 44_065m));
        using var ohneVersion = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/rechnungen", new { von = "2026-01-01", bis = "2026-04-30", lieferantId = books.StromAlt, kwh = 1_120m, energiekostenNetto = 66.08m });
        using var fremderLieferant = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/rechnungen", Rechnung(other.StromAlt, "2026-01-01", "2026-04-30", 1_120m, 66.08m, 0));
        using var anderesJahr = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/rechnungen", Rechnung(books.StromAlt, "2027-01-01", "2027-04-30", 1_120m, 66.08m, 0));
        using var fremderStandort = await books.Client.PostAsJsonAsync($"{books.Path}/eigenverbrauch/2026/{other.Haus}/quellen", Quelle("Zukauf", "Netzbetreiber", 2_815m, 0));
        using var unbekannteQuelle = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen/{Guid.CreateVersion7()}/wahl", new { version = 0 });

        CollectionAssert.AreEquivalent(new[] { "menge", "art", "kwh" }, (await ErrorsAsync(leer)).Keys.ToArray());
        Assert.Contains("drei Nachkommastellen", (await ErrorsAsync(zuGenau))["kwh"][0]);
        Assert.Contains("Unterschied der beiden Ablesungen", (await ErrorsAsync(zaehler))["kwh"][0]);
        CollectionAssert.AreEqual(new[] { "version" }, (await ErrorsAsync(ohneVersion)).Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "lieferantId" }, (await ErrorsAsync(fremderLieferant)).Keys.ToArray());
        Assert.Contains("2026", (await ErrorsAsync(anderesJahr))["von"][0]);
        Assert.AreEqual(HttpStatusCode.NotFound, fremderStandort.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, unbekannteQuelle.StatusCode);
        Assert.IsFalse((await JahrAsync(books)).GetProperty("angelegt").GetBoolean(), "Nothing refused is stored.");
    }

    [TestMethod]
    public async Task DeleteBeleg_ThatProvesAnElectricityBill_IsRefused_UntilItIsTakenOutOfTheLine()
    {
        using var books = await NewBooksAsync();
        using var upload = await BelegeTests.UploadAsync(books.Client, books.Path, TestFiles.Pdf("Stromrechnung Jänner bis April"), "strom.pdf");
        var belegId = (await OkAsync(upload)).GetProperty("beleg").GetProperty("id").GetGuid();
        var jahr = await JahrAsync(books);
        jahr = await PostOkAsync(books.Client, $"{books.Eigenverbrauch()}/rechnungen", new { von = "2026-01-01", bis = "2026-04-30", lieferantId = books.StromAlt, kwh = 1_120m, energiekostenNetto = 66.08m, belegId, version = Version(jahr) });
        var zeile = jahr.GetProperty("berechnung").GetProperty("rechnungen")[0].GetProperty("id").GetGuid();

        using var refused = await books.Client.DeleteAsync($"{books.Path}/belege/{belegId}");
        StringAssert.Contains((await ProblemAsync(refused)).Detail, "beim Eigenverbrauch als Nachweis einer Stromrechnung");
        Assert.AreEqual(HttpStatusCode.OK, (await books.Client.GetAsync($"{books.Path}/belege/{belegId}")).StatusCode, "The Beleg stays.");

        await OkAsync(await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/rechnungen/{zeile}", Rechnung(books.StromAlt, "2026-01-01", "2026-04-30", 1_120m, 66.08m, Version(jahr))));
        using var deleted = await books.Client.DeleteAsync($"{books.Path}/belege/{belegId}");
        Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Settings_StateTheTreatment_AndATaxableOneNeedsAnIncomeKeyWithARate()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books);
        object Einstellungen(string umsatzsteuer, string? steuerschluessel, int version) => new
        {
            methode = "Durchschnittspreis",
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis, wie in den Vorjahren.",
            umsatzsteuer,
            steuerschluessel,
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version,
        };

        using var ohneSchluessel = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", Einstellungen("Umsatzsteuerpflichtig", null, Version(jahr)));
        using var ohneSatz = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", Einstellungen("Umsatzsteuerpflichtig", "EVohneUSt", Version(jahr)));
        using var ohneBegruendung = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", new { methode = "Durchschnittspreis", preisbestandteile = "Energiepreis", umsatzsteuer = "KeineUmsatzsteuer", version = Version(jahr) });
        using var allgemein = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", Einstellungen("Umsatzsteuerpflichtig", "USt20", Version(jahr)));
        using var mitUst = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", Einstellungen("Umsatzsteuerpflichtig", "EVUSt20", Version(jahr)));

        Assert.Contains("Steuerschlüssel", (await ErrorsAsync(ohneSchluessel))["steuerschluessel"][0]);
        Assert.Contains("nicht für steuerpflichtige Einnahmen", (await ErrorsAsync(ohneSatz))["steuerschluessel"][0]);
        Assert.Contains("nicht für steuerpflichtige Einnahmen", (await ErrorsAsync(allgemein))["steuerschluessel"][0], "Only a key marked for the Eigenverbrauch, so that it lands in Kennzahl 001.");
        CollectionAssert.AreEquivalent(new[] { "preisbestandteileBegruendung", "umsatzsteuerBegruendung" }, (await ErrorsAsync(ohneBegruendung)).Keys.ToArray());
        var steuerpflichtig = await OkAsync(mitUst);
        Assert.AreEqual((198.83m, 39.77m, 238.60m), (Ergebnis(steuerpflichtig).GetProperty("betragNetto").GetDecimal(), Ergebnis(steuerpflichtig).GetProperty("umsatzsteuer").GetDecimal(), Ergebnis(steuerpflichtig).GetProperty("betragBrutto").GetDecimal()));
        Assert.AreEqual("EVUSt20", steuerpflichtig.GetProperty("einstellungen").GetProperty("steuerschluessel").GetString());
    }

    [TestMethod]
    public async Task CarriedOverKeyMissingInTheYear_GivesNoResult_UntilANewOneIsChosen()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books);

        // A taxable year stored with a key this year's rule set no longer has for the Eigenverbrauch (as before „EVUSt20“).
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var record = await context.Set<Domain.Eigenverbrauch.EigenverbrauchJahr>().SingleAsync(entry => entry.MandantId == books.MandantId);
            record.Change(record.ToData() with { Umsatzsteuer = Domain.Eigenverbrauch.EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig, Steuerschluessel = "USt20" });
            await context.SaveChangesAsync();
        }

        var ohneSchluessel = await JahrAsync(books);
        using var transfer = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(ohneSchluessel) });

        CollectionAssert.AreEqual(new[] { "Steuerschluessel" }, ohneSchluessel.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray());
        Assert.AreEqual(JsonValueKind.Null, Ergebnis(ohneSchluessel).ValueKind, "Never a silent 0 %.");
        Assert.Contains("Steuerschlüssel", (await ProblemAsync(transfer)).Detail!);
        Assert.AreEqual(Version(jahr) + 1, Version(ohneSchluessel));
    }

    [TestMethod]
    public async Task OwnValue_ValuesTheYearWithoutInvoices_ShowsThePurchasePriceForComparison_AndIsTakenOverSo()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books, zukaufspreis: false);

        var ohneWert = jahr;
        using var ohneQuelle = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", new
        {
            methode = "EigenerWert",
            eigenerWertCent = 2.9m,
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis.",
            umsatzsteuer = "KeineUmsatzsteuer",
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version = Version(jahr),
        });
        var bewertet = await BewertungAsync(books, jahr, 2026, "EigenerWert", 2.9m, "Durchschnittlicher Einspeisepreis laut Portal");
        var uebernommen = await UebernehmenAsync(books, bewertet);
        var buchungId = uebernommen.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");
        using var datei = await books.Client.GetAsync($"{books.Path}/belege/{uebernommen.GetProperty("uebernahme").GetProperty("anhangBelegId").GetGuid()}/file");
        var pdf = Encoding.Latin1.GetString(await datei.Content.ReadAsByteArrayAsync());
        using var andereBewertung = await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch()}/einstellungen", new
        {
            methode = "Durchschnittspreis",
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis.",
            umsatzsteuer = "KeineUmsatzsteuer",
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version = Version(uebernommen),
        });

        CollectionAssert.AreEqual(new[] { "EigenerWert" }, ohneWert.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray(), "The invoices are there, but they do not value the year.");
        Assert.Contains("woher der Wert kommt", (await ErrorsAsync(ohneQuelle))["eigenerWertQuelle"][0], "A value without its source is refused.");
        var berechnung = bewertet.GetProperty("berechnung");
        Assert.AreEqual((0.029m, 97.73m), (Ergebnis(bewertet).GetProperty("durchschnittspreis").GetDecimal(), Ergebnis(bewertet).GetProperty("betragNetto").GetDecimal()), "3.370 kWh × 2,9 Cent.");
        Assert.AreEqual(("EigenerWert", 198.83m), (berechnung.GetProperty("methode").GetString(), berechnung.GetProperty("betragMitZukaufspreis").GetDecimal()), "The purchase price, for comparison.");
        Assert.Contains("gewählte Bewertung, mit dem Steuerberater klären", berechnung.GetProperty("bewertung").GetString()!);
        Assert.AreEqual((97.73m, "EVohneUSt"), (buchung.GetProperty("positionen")[0].GetProperty("netto").GetDecimal(), buchung.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString()));
        Assert.Contains("eigener Wert, Durchschnittlicher Einspeisepreis laut Portal", buchung.GetProperty("begruendung").GetString()!);
        Assert.Contains("Bewertung EigenerWert", pdf, "The annex names the valuation.");
        Assert.Contains("Preis 0.029 EUR/kWh", pdf);
        Assert.AreEqual("Jahr übernommen", (await ProblemAsync(andereBewertung)).Title, "The valuation does not change after the transfer.");
    }

    [TestMethod]
    public async Task OwnValue_IsProposedForTheNextYear_AndTakenOverOnlyOnceConfirmed()
    {
        using var books = await NewBooksAsync();
        var vorjahr = await JahrAsync(books, 2025);
        await BewertungAsync(books, vorjahr, 2025, "EigenerWert", 3.1m, "Durchschnittlicher Einspeisepreis laut Portal");

        var jahr = await WorkedYearAsync(books, zukaufspreis: false);
        using var vorschnell = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });
        var bestaetigt = await BewertungAsync(books, jahr, 2026, "EigenerWert", 3.1m, "Durchschnittlicher Einspeisepreis laut Portal");

        var einstellungen = jahr.GetProperty("einstellungen");
        Assert.AreEqual((3.1m, true), (einstellungen.GetProperty("eigenerWertCent").GetDecimal(), einstellungen.GetProperty("eigenerWertZuPruefen").GetBoolean()), "Last year's value, to be checked for this year.");
        CollectionAssert.AreEqual(new[] { "EigenerWertPruefen" }, jahr.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray());
        Assert.AreEqual(104.47m, Ergebnis(jahr).GetProperty("betragNetto").GetDecimal(), "The result is shown meanwhile.");
        Assert.Contains("Bestätigung des eigenen Werts", (await ProblemAsync(vorschnell)).Detail!);
        Assert.IsFalse(bestaetigt.GetProperty("einstellungen").GetProperty("eigenerWertZuPruefen").GetBoolean());
        Assert.AreEqual(0, bestaetigt.GetProperty("berechnung").GetProperty("fehlt").GetArrayLength());
        await UebernehmenAsync(books, bestaetigt);
    }

    [TestMethod]
    public async Task Transfer_BooksOneEinnahme_WithItsAnnex_CountsInTheStatement_LeavesTheUvaAlone_AndCanBeTakenBack()
    {
        using var books = await NewBooksAsync();
        var vorher = await WorkedYearAsync(books);

        var jahr = await UebernehmenAsync(books, vorher);
        var uebernahme = jahr.GetProperty("uebernahme");
        var buchungId = uebernahme.GetProperty("buchungId").GetGuid();
        var anhangId = uebernahme.GetProperty("anhangBelegId").GetGuid();
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");

        // One Einnahme of the year, „paid“ on 31.12. as an Entnahme, without Umsatzsteuer, its origin in Belegnummer and text.
        Assert.AreEqual(("Einnahme", "Entnahme", "Eigenverbrauch 2026", "2026-12-31", "2026-12-31", "Geprueft"), (
            buchung.GetProperty("art").GetString(),
            buchung.GetProperty("zahlungsweg").GetString(),
            buchung.GetProperty("belegnummer").GetString(),
            buchung.GetProperty("belegdatum").GetString(),
            buchung.GetProperty("zahlungsdatum").GetString(),
            buchung.GetProperty("status").GetString()));
        var position = buchung.GetProperty("positionen").EnumerateArray().Single();
        Assert.AreEqual(("Eigenverbrauch", "EVohneUSt", 198.83m, 0m, 198.83m), (
            position.GetProperty("kategorieName").GetString(),
            position.GetProperty("steuerschluessel").GetString(),
            position.GetProperty("netto").GetDecimal(),
            position.GetProperty("umsatzsteuer").GetDecimal(),
            position.GetProperty("brutto").GetDecimal()));
        Assert.Contains("3.370 kWh", buchung.GetProperty("begruendung").GetString()!);
        Assert.Contains("5,9 Cent", buchung.GetProperty("begruendung").GetString()!);
        Assert.AreEqual(("Eigenverbrauch", 2026), (buchung.GetProperty("jahresuebernahme").GetProperty("art").GetString(), buchung.GetProperty("jahresuebernahme").GetProperty("jahr").GetInt32()));
        CollectionAssert.AreEqual(new[] { anhangId }, buchung.GetProperty("belegIds").EnumerateArray().Select(id => id.GetGuid()).ToArray(), "The annex is the Beleg of the Buchung.");
        Assert.AreEqual(("Zuruecknehmen", true), (uebernahme.GetProperty("ruecknahme").GetString(), uebernahme.GetProperty("zuruecknehmbar").GetBoolean()));
        Assert.AreEqual(198.83m, Ergebnis(jahr).GetProperty("betragNetto").GetDecimal(), "The calculation as taken over.");

        // The annex: a PDF of the Mandant, with the key figures.
        var beleg = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{anhangId}");
        using var datei = await books.Client.GetAsync($"{books.Path}/belege/{anhangId}/file");
        var pdf = await datei.Content.ReadAsByteArrayAsync();
        Assert.AreEqual(("Berechnung Eigenverbrauch 2026.pdf", "application/pdf", "Zugeordnet", "Erzeugt"), (beleg.GetProperty("fileName").GetString(), beleg.GetProperty("mediaType").GetString(), beleg.GetProperty("zustand").GetString(), beleg.GetProperty("herkunft").GetString()));
        Assert.Contains($"Buchung {buchungId:D}", Encoding.Latin1.GetString(pdf), "The Buchung names the file apart from every earlier one.");

        // The annex stays with its Buchung while the transfer stands: not laid off, not discarded in the Belege.
        using var loesen = await books.Client.DeleteAsync($"{books.Path}/belege/{anhangId}/buchung");
        using var verwerfen = await books.Client.PostAsync($"{books.Path}/belege/{anhangId}/discard", null);
        foreach (var refused in new[] { loesen, verwerfen })
        {
            Assert.Contains("„Eigenverbrauch“", (await ProblemAsync(refused)).Detail!);
        }
        CollectionAssert.AreEqual("%PDF"u8.ToArray(), pdf[..4]);
        var text = Encoding.Latin1.GetString(pdf);
        foreach (var figure in new[] { "Eigenverbrauch 2026", "kWh 3370", "Preis 0.059 EUR/kWh", "Netto 198.83 EUR" })
        {
            Assert.Contains(figure, text, $"The document properties name {figure}.");
        }

        // In the Einnahmen-Ausgaben-Rechnung: in the line „Eigenverbrauch“, not as unpaid.
        var rechnung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var zeile = rechnung.GetProperty("zeilen").EnumerateArray().Single(entry => entry.GetProperty("code").GetString() == "Eigenverbrauch");
        Assert.AreEqual(198.83m, zeile.GetProperty("summe").GetDecimal());
        Assert.AreEqual(buchungId, zeile.GetProperty("posten")[0].GetProperty("buchungId").GetGuid());
        Assert.AreEqual(0, rechnung.GetProperty("nichtBezahlt").GetArrayLength());
        Assert.AreEqual(198.83m, rechnung.GetProperty("summeEinnahmen").GetDecimal());

        // Not in the UVA: the stated choice without Umsatzsteuer touches no Kennzahl.
        var q4 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        Assert.IsTrue(q4.GetProperty("kennzahlen").EnumerateArray().All(kennzahl => kennzahl.GetProperty("betrag").GetDecimal() == 0m), q4.GetProperty("kennzahlen").ToString());

        // Once only; the year, its sources and its Buchung stay as taken over.
        var quelle = Menge(jahr, "Erzeugung").GetProperty("quellen")[0].GetProperty("id").GetGuid();
        using var again = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });
        using var add = await books.Client.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Sonstige", 1m, Version(jahr)));
        using var remove = await books.Client.DeleteAsync($"{books.Eigenverbrauch()}/quellen/{quelle}?version={Version(jahr)}");
        using var changeBuchung = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{buchungId}", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Beteiligte,
            belegnummer = "Eigenverbrauch 2026",
            belegdatum = "2026-12-31",
            zahlungsdatum = "2026-12-31",
            zahlungsweg = "Entnahme",
            positionen = new[] { new { kategorieId = books.Kategorie, steuerschluessel = "EVohneUSt", netto = 250.00m, umsatzsteuer = 0m, brutto = 250.00m } },
            version = buchung.GetProperty("version").GetInt32(),
        });
        using var deleteBuchung = await books.Client.DeleteAsync($"{books.Path}/buchungen/{buchungId}");
        foreach (var refused in new[] { again, add, remove })
        {
            Assert.AreEqual("Jahr übernommen", (await ProblemAsync(refused)).Title, refused.RequestMessage!.RequestUri!.ToString());
        }

        foreach (var refused in new[] { changeBuchung, deleteBuchung })
        {
            var problem = await ProblemAsync(refused);
            Assert.AreEqual("Aus einer Jahresübernahme", problem.Title);
            Assert.Contains("„Eigenverbrauch 2026“", problem.Detail!);
            Assert.Contains("Übernahme zurücknehmen", problem.Detail!);
        }

        // A Beleg a person laid to the Buchung does not block taking back: it goes back to the Belegprüfung.
        using var weiterer = await BelegeTests.UploadAsync(books.Client, books.Path, TestFiles.Pdf("Zusatz Eigenverbrauch"), "Zusatz.pdf", $"?buchungId={buchungId}");
        var weitererId = (await OkAsync(weiterer)).GetProperty("beleg").GetProperty("id").GetGuid();

        // Taken back: the Buchung goes, the annex stays as a discarded Beleg with its file, the year is open again.
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());
        var offen = await OkAsync(undo);
        using var buchungGone = await books.Client.GetAsync($"{books.Path}/buchungen/{buchungId}");
        var anhang = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{anhangId}");
        using var dateiDanach = await books.Client.GetAsync($"{books.Path}/belege/{anhangId}/file");
        using var undoAgain = await books.Client.DeleteAsync(books.Uebernahme());

        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("uebernahme").ValueKind);
        Assert.AreEqual(HttpStatusCode.NotFound, buchungGone.StatusCode);
        Assert.AreEqual("Verworfen", anhang.GetProperty("zustand").GetString());
        Assert.AreEqual("Offen", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{weitererId}")).GetProperty("zustand").GetString());
        Assert.AreEqual(HttpStatusCode.OK, dateiDanach.StatusCode, "Nothing is physically deleted.");
        Assert.AreEqual("Nicht übernommen", (await ProblemAsync(undoAgain)).Title);
        Assert.AreEqual(0m, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026")).GetProperty("summeEinnahmen").GetDecimal());

        // And it can be taken over anew – unchanged, under the same clock – with a new annex of its own.
        var neu = await UebernehmenAsync(books, offen);
        var neuerAnhang = neu.GetProperty("uebernahme").GetProperty("anhangBelegId").GetGuid();
        Assert.AreNotEqual(anhangId, neuerAnhang);
        Assert.AreEqual("Zugeordnet", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{neuerAnhang}")).GetProperty("zustand").GetString());
    }

    /// <summary>Changes the year to the taxable treatment with the key of the Eigenverbrauch.</summary>
    private static async Task<JsonElement> SteuerpflichtigAsync(Books books, JsonElement jahr, int j = 2026) =>
        await OkAsync(await books.Client.PutAsJsonAsync($"{books.Eigenverbrauch(j)}/einstellungen", new
        {
            methode = "Durchschnittspreis",
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis.",
            umsatzsteuer = "Umsatzsteuerpflichtig",
            steuerschluessel = "EVUSt20",
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version = Version(jahr),
        }));

    private static decimal Kennzahl(JsonElement uva, string nummer, string wert = "betrag") =>
        uva.GetProperty("kennzahlen").EnumerateArray().Single(kennzahl => kennzahl.GetProperty("nummer").GetString() == nummer).GetProperty(wert).GetDecimal();

    [TestMethod]
    public async Task Transfer_Taxable_GoesIntoKennzahl001_WithTwentyPercentIn022()
    {
        using var books = await NewBooksAsync();
        var jahr = await SteuerpflichtigAsync(books, await WorkedYearAsync(books));

        await UebernehmenAsync(books, jahr);

        var q4 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        Assert.AreEqual((0m, 198.83m, 198.83m, 39.77m, 39.77m), (Kennzahl(q4, "000"), Kennzahl(q4, "001"), Kennzahl(q4, "022"), Kennzahl(q4, "022", "steuer"), q4.GetProperty("ergebnis").GetProperty("betrag").GetDecimal()));
        var rechnung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        Assert.AreEqual(198.83m, rechnung.GetProperty("zeilen").EnumerateArray().Single(entry => entry.GetProperty("code").GetString() == "Eigenverbrauch").GetProperty("summe").GetDecimal(), "Net method: the Umsatzsteuer is no income.");
    }

    [TestMethod]
    public async Task KeysAndEntnahmeOfTheEigenverbrauch_AreRefusedForAnOrdinaryBuchung()
    {
        using var books = await NewBooksAsync();
        var erloese = await CreateAsync(books.Client, $"{books.Path}/kategorien", new
        {
            name = "Sonstige Erlöse",
            kind = "Einnahme",
            isActive = true,
            auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeErtraege" } },
        });
        object Verkauf(string steuerschluessel, string zahlungsweg, Guid kategorie) => new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.StromAlt,
            belegnummer = $"AR-{steuerschluessel}-{zahlungsweg}",
            belegdatum = "2026-09-02",
            zahlungsdatum = "2026-09-09",
            zahlungsweg,
            positionen = new[] { new { kategorieId = kategorie, steuerschluessel, netto = 150.00m, umsatzsteuer = 0m, brutto = 150.00m } },
        };

        using var ohneUst = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", Verkauf("EVohneUSt", "Bank", erloese.Id));
        using var entnahme = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", Verkauf("USt20", "Entnahme", erloese.Id));
        using var eigenverbrauch = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", Verkauf("EVohneUSt", "Entnahme", books.Kategorie!.Value));

        Assert.Contains("Eigenverbrauch", (await ErrorsAsync(ohneUst))["positionen.0.steuerschluessel"][0]);
        Assert.Contains("Entnahme", (await ErrorsAsync(entnahme))["zahlungsweg"][0]);
        Assert.AreEqual(HttpStatusCode.OK, eigenverbrauch.StatusCode, "On the Kategorie of the Eigenverbrauch both are right.");
    }

    [TestMethod]
    public async Task Transfer_WithoutUmsatzsteuer_GoesIntoTheYear_AlsoWhenTheLastQuarterIsReported_AndCanBeTakenBack()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books);
        await ReportAsync(books, 4);

        var uebernommen = await UebernehmenAsync(books, jahr);
        var buchungId = uebernommen.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        var q4 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());

        Assert.AreEqual("Geprueft", buchung.GetProperty("status").GetString(), "It feeds no Kennzahl: no report contains it.");
        Assert.IsTrue(buchung.GetProperty("gesperrt").GetBoolean(), "Not changed in the Buchungen but where it came from.");
        Assert.Contains("Eigenverbrauch", buchung.GetProperty("sperrgrund").GetString()!);
        Assert.AreEqual(0, q4.GetProperty("nachtraege").GetArrayLength(), "Not a Nachtrag: nothing differs from the report.");
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Transfer_Taxable_IntoAReportedQuarter_IsANachtragForItsBerichtigung()
    {
        using var books = await NewBooksAsync();
        var jahr = await SteuerpflichtigAsync(books, await WorkedYearAsync(books));
        await ReportAsync(books, 4);

        var uebernommen = await UebernehmenAsync(books, jahr);
        var buchungId = uebernommen.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        var q4 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());

        Assert.IsTrue(q4.GetProperty("nachtraege").EnumerateArray().Any(posten => posten.GetProperty("buchungId").GetGuid() == buchungId), "The UVA page shows it as a Nachtrag.");
        Assert.IsTrue(q4.GetProperty("abweichungen").EnumerateArray().Any(entry => entry.GetProperty("nummer").GetString() == "001"));
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, "A Nachtrag waiting for its Berichtigung is part of no report yet.");
    }

    [TestMethod]
    public async Task StornoOfTheTransferBuchung_IsRefused_ItIsTakenBack_AlsoOnceReported()
    {
        // Arrange: the Eigenverbrauch 2025 taken over, its fourth quarter reported.
        using var books = await NewBooksAsync();
        var jahr = await SteuerpflichtigAsync(books, await WorkedYearAsync(books, 2025), 2025);
        jahr = await PostOkAsync(books.Client, books.Uebernahme(2025), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });
        var buchungId = jahr.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        await ReportAsync(books, 4, 2025);

        // Act
        using var storno = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{buchungId}/storno", new { datum = "2026-02-20" });
        var gemeldet = await JahrAsync(books, 2025);
        using var undo = await books.Client.DeleteAsync(books.Uebernahme(2025));

        // Assert: until the year is closed the transfer is taken back where it came from, reported or not.
        var problem = await ProblemAsync(storno);
        Assert.AreEqual("Aus einer Jahresübernahme", problem.Title);
        Assert.Contains("„Eigenverbrauch“", problem.Detail!);
        Assert.AreEqual(("Zuruecknehmen", true, "4. Quartal 2025"), (
            gemeldet.GetProperty("uebernahme").GetProperty("ruecknahme").GetString(),
            gemeldet.GetProperty("uebernahme").GetProperty("zuruecknehmbar").GetBoolean(),
            gemeldet.GetProperty("uebernahme").GetProperty("gemeldetIn").GetString()));
        Assert.AreEqual(JsonValueKind.Null, (await OkAsync(undo)).GetProperty("uebernahme").ValueKind);
        using var gone = await books.Client.GetAsync($"{books.Path}/buchungen/{buchungId}");
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [TestMethod]
    public async Task ExistingStornoOfTheTransferBuchung_ReleasesTheYear_BuchungStornoAndAnnexStay()
    {
        // Arrange: a transfer of 2025 cancelled under the earlier rule (docs/AENDERN-STATT-STORNO.md: existing pairs stay valid).
        using var books = await NewBooksAsync();
        var jahr = await SteuerpflichtigAsync(books, await WorkedYearAsync(books, 2025), 2025);
        jahr = await PostOkAsync(books.Client, books.Uebernahme(2025), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });
        var buchungId = jahr.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        var anhangId = jahr.GetProperty("uebernahme").GetProperty("anhangBelegId").GetGuid();
        await ReportAsync(books, 4, 2025);
        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, buchungId, new DateOnly(2026, 2, 20));

        // Act
        var storniert = await JahrAsync(books, 2025);
        using var freigeben = await books.Client.DeleteAsync(books.Uebernahme(2025));
        var offen = await OkAsync(freigeben);
        var neu = await PostOkAsync(books.Client, books.Uebernahme(2025), new { geschaeftspartnerId = books.Beteiligte, version = Version(offen) });
        var alte = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");

        // Assert
        Assert.AreEqual("Freigeben", storniert.GetProperty("uebernahme").GetProperty("ruecknahme").GetString());
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("uebernahme").ValueKind, "Released: the year is open again.");
        Assert.AreEqual(JsonValueKind.Object, alte.GetProperty("storniertDurch").ValueKind, "Buchung and Storno stay.");
        Assert.AreEqual("Zugeordnet", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{anhangId}")).GetProperty("zustand").GetString(), "The annex stays with the cancelled Buchung.");
        Assert.AreEqual("Eigenverbrauch 2025 (2)", neu.GetProperty("uebernahme").GetProperty("belegnummer").GetString(), "The new transfer passes the duplicate check with a number of its own.");
    }

    [TestMethod]
    public async Task ParallelTransfers_AndParallelUndos_LeaveOneConsistentState_WithoutAServerError()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books);

        var transfers = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) })));
        var nachTransfer = await JahrAsync(books);
        var undos = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => books.Client.DeleteAsync(books.Uebernahme())));
        var nachUndo = await JahrAsync(books);
        var buchungen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen?jahr=2026");

        foreach (var response in transfers.Concat(undos))
        {
            Assert.IsTrue(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"{response.RequestMessage!.Method}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            response.Dispose();
        }

        Assert.AreEqual(1, transfers.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.AreEqual(1, undos.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.AreEqual(JsonValueKind.Object, nachTransfer.GetProperty("uebernahme").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, nachUndo.GetProperty("uebernahme").ValueKind);
        Assert.AreEqual(0, buchungen.GetProperty("buchungen").GetArrayLength(), "No Buchung of a refused or taken-back transfer stays.");
    }

    [TestMethod]
    public async Task SecondSite_InTheSameYear_GetsItsOwnBelegnummer()
    {
        using var books = await NewBooksAsync();
        await UebernehmenAsync(books, await WorkedYearAsync(books));
        var wiese = $"{books.Path}/eigenverbrauch/2026/{books.Wiese}";
        var jahr = await OkAsync(await books.Client.PutAsJsonAsync($"{wiese}/einstellungen", new
        {
            methode = "EigenerWert",
            eigenerWertCent = 2.9m,
            eigenerWertQuelle = "Durchschnittlicher Einspeisepreis laut Portal",
            preisbestandteile = "Energiepreis",
            preisbestandteileBegruendung = "Nur der Energiepreis.",
            umsatzsteuer = "KeineUmsatzsteuer",
            umsatzsteuerBegruendung = "Fiktive Annahme für den Test.",
            version = 0,
        }));
        jahr = await PostOkAsync(books.Client, $"{wiese}/quellen", Quelle("Zukauf", "Netzbetreiber", 400m, Version(jahr)));
        jahr = await PostOkAsync(books.Client, $"{wiese}/quellen", Quelle("Erzeugung", "Wechselrichterportal", 19_300m, Version(jahr)));
        jahr = await PostOkAsync(books.Client, $"{wiese}/quellen", Quelle("Verkauf", "Netzbetreiber", 19_100m, Version(jahr)));
        jahr = await PostOkAsync(books.Client, $"{wiese}/rechnungen", Rechnung(books.StromAlt, "2026-01-01", "2026-12-31", 400m, 24.00m, Version(jahr)));

        var zweite = await PostOkAsync(books.Client, $"{wiese}/uebernahme", new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) });

        Assert.AreEqual("Eigenverbrauch 2026 Musterwiese", zweite.GetProperty("uebernahme").GetProperty("belegnummer").GetString());
        Assert.AreEqual(2, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen?jahr=2026")).GetProperty("buchungen").GetArrayLength());
    }

    [TestMethod]
    public async Task Transfer_SaysWhatIsMissing_InsteadOfGuessing()
    {
        using var ohneKategorie = await NewBooksAsync(mitKategorie: false);
        using var books = await NewBooksAsync();
        var leer = await JahrAsync(books);

        using var keineKategorie = await ohneKategorie.Client.PostAsJsonAsync(ohneKategorie.Uebernahme(), new { geschaeftspartnerId = ohneKategorie.Beteiligte, version = 0 });
        using var keinErgebnis = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(leer) });
        var jahr = await WorkedYearAsync(books);
        using var ohnePartner = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { version = Version(jahr) });
        using var veraltet = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = Version(jahr) - 1 });

        var problem = await ProblemAsync(keineKategorie);
        Assert.AreEqual("Keine Kategorie für den Eigenverbrauch", problem.Title);
        Assert.Contains("Stammdaten", problem.Detail!);
        var fehlt = await ProblemAsync(keinErgebnis);
        Assert.AreEqual("Noch kein Ergebnis", fehlt.Title);
        Assert.Contains("eine gewählte Quelle für die Erzeugung", fehlt.Detail!);
        CollectionAssert.AreEqual(new[] { "geschaeftspartnerId" }, (await ErrorsAsync(ohnePartner)).Keys.ToArray());
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(veraltet)).Title);
        Assert.AreEqual(JsonValueKind.Null, (await JahrAsync(books)).GetProperty("uebernahme").ValueKind, "Nothing of a refused transfer stays.");
    }

    [TestMethod]
    public async Task BuchungOfTheFahrtenliste_IsReadOnlyInTheBuchungen_TooAndItsUndoStillWorks()
    {
        using var books = await NewBooksAsync();
        var fahrtkosten = await CreateAsync(books.Client, $"{books.Path}/kategorien", new
        {
            name = "Fahrtkosten",
            kind = "Ausgabe",
            isActive = true,
            auswertungszeilen = new[] { new { jahr = 2026, zeile = "ReiseUndFahrtspesen" } },
        });
        var fahrer = await CreateAsync(books.Client, $"{books.Path}/personen", new { firstName = "Anna", lastName = "Muster" });
        await PostOkAsync(books.Client, $"{books.Path}/fahrten", new { datum = "2026-06-12", von = "Musterweg 1", nach = "Feldweg", kmEinfach = 8.4m, hinUndZurueck = true, zweck = "Tracker geprüft", fahrerId = fahrer.Id });
        var fahrten = await PostOkAsync(books.Client, $"{books.Path}/fahrten/jahre/2026/uebernahme", new { geschaeftspartnerId = books.Beteiligte, kategorieId = fahrtkosten.Id });
        var buchungId = fahrten.GetProperty("uebernahme").GetProperty("buchungId").GetGuid();
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");

        using var change = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{buchungId}", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Beteiligte,
            belegnummer = "Fahrtenliste 2026",
            belegdatum = "2026-12-31",
            zahlungsdatum = "2026-12-31",
            zahlungsweg = "PrivatAusgelegt",
            positionen = new[] { new { kategorieId = fahrtkosten.Id, steuerschluessel = "VSt0", netto = 99.00m, umsatzsteuer = 0m, brutto = 99.00m } },
            version = buchung.GetProperty("version").GetInt32(),
        });
        using var delete = await books.Client.DeleteAsync($"{books.Path}/buchungen/{buchungId}");

        Assert.AreEqual(("Fahrtenliste", 2026), (buchung.GetProperty("jahresuebernahme").GetProperty("art").GetString(), buchung.GetProperty("jahresuebernahme").GetProperty("jahr").GetInt32()));
        foreach (var refused in new[] { change, delete })
        {
            var problem = await ProblemAsync(refused);
            Assert.AreEqual("Aus einer Jahresübernahme", problem.Title);
            Assert.Contains("Fahrtenliste 2026", problem.Detail!);
            Assert.Contains("„Fahrten“", problem.Detail!);
        }

        using var undo = await books.Client.DeleteAsync($"{books.Path}/fahrten/jahre/2026/uebernahme");
        using var gone = await books.Client.GetAsync($"{books.Path}/buchungen/{buchungId}");
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
        var andere = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen?jahr=2026");
        Assert.AreEqual(0, andere.GetProperty("buchungen").GetArrayLength());
    }

    [TestMethod]
    public async Task Eigenverbrauch_OfAnotherMandant_CanNeitherBeSeenChangedNorTakenOver()
    {
        using var first = await NewBooksAsync("Mandant mit Eigenverbrauch");
        using var second = await NewBooksAsync("Zweiter Mandant", alsoFor: first.User);
        using var stranger = await NewBooksAsync("Fremder Mandant");
        var jahr = await WorkedYearAsync(first);
        var quelle = Menge(jahr, "Erzeugung").GetProperty("quellen")[0].GetProperty("id").GetGuid();
        var rechnung = jahr.GetProperty("berechnung").GetProperty("rechnungen")[0].GetProperty("id").GetGuid();
        var version = Version(jahr);

        // The user of both Mandanten sees in each address only that Mandant: the site of the first is not found in the second.
        using var viaSecond = await first.Client.PostAsJsonAsync($"{second.Path}/eigenverbrauch/2026/{first.Haus}/quellen", Quelle("Zukauf", "Netzbetreiber", 1m, 0));
        using var siteViaSecond = await first.Client.GetAsync($"{second.Path}/eigenverbrauch?jahr=2026&standortId={first.Haus}");

        // Someone without access to the first Mandant gets nothing at all.
        var requests = new List<HttpResponseMessage>
        {
            await stranger.Client.GetAsync(first.Get()),
            await stranger.Client.PutAsJsonAsync($"{first.Eigenverbrauch()}/einstellungen", new { version }),
            await stranger.Client.PostAsJsonAsync($"{first.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Netzbetreiber", 1m, version)),
            await stranger.Client.PutAsJsonAsync($"{first.Eigenverbrauch()}/quellen/{quelle}", Quelle("Erzeugung", "Netzbetreiber", 1m, version)),
            await stranger.Client.DeleteAsync($"{first.Eigenverbrauch()}/quellen/{quelle}?version={version}"),
            await stranger.Client.PostAsJsonAsync($"{first.Eigenverbrauch()}/quellen/{quelle}/wahl", new { version }),
            await stranger.Client.PostAsJsonAsync($"{first.Eigenverbrauch()}/rechnungen", Rechnung(first.StromAlt, "2026-01-01", "2026-01-31", 1m, 1m, version)),
            await stranger.Client.PutAsJsonAsync($"{first.Eigenverbrauch()}/rechnungen/{rechnung}", Rechnung(first.StromAlt, "2026-01-01", "2026-01-31", 1m, 1m, version)),
            await stranger.Client.DeleteAsync($"{first.Eigenverbrauch()}/rechnungen/{rechnung}?version={version}"),
            await stranger.Client.PostAsJsonAsync(first.Uebernahme(), new { geschaeftspartnerId = first.Beteiligte, version }),
            await stranger.Client.DeleteAsync(first.Uebernahme()),
            viaSecond,
            siteViaSecond,
        };

        foreach (var response in requests)
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
            response.Dispose();
        }

        var danach = await JahrAsync(first);
        Assert.AreEqual(version, Version(danach), "Nothing changed.");
        Assert.AreEqual(JsonValueKind.Null, danach.GetProperty("uebernahme").ValueKind);
        Assert.IsFalse((await JahrAsync(second)).GetProperty("angelegt").GetBoolean());
    }

    [TestMethod]
    public async Task Eigenverbrauch_IsClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        using var getAsAdmin = await admin.GetAsync(books.Get());
        using var getPasswordOnly = await passwordOnly.GetAsync(books.Get());
        using var getAnonymous = await anonymous.GetAsync(books.Get());
        using var addAsAdmin = await admin.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Netzbetreiber", 1m, 0));
        using var addPasswordOnly = await passwordOnly.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Netzbetreiber", 1m, 0));
        using var addAnonymous = await anonymous.PostAsJsonAsync($"{books.Eigenverbrauch()}/quellen", Quelle("Zukauf", "Netzbetreiber", 1m, 0));
        using var transferAsAdmin = await admin.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = 0 });
        using var transferPasswordOnly = await passwordOnly.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = 0 });
        using var undoAnonymous = await anonymous.DeleteAsync(books.Uebernahme());

        Assert.AreEqual(HttpStatusCode.NotFound, getAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, getPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, getAnonymous.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, addAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, addPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, addAnonymous.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, transferAsAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, transferPasswordOnly.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, undoAnonymous.StatusCode);
        Assert.IsFalse((await JahrAsync(books)).GetProperty("angelegt").GetBoolean());
    }

    [TestMethod]
    public async Task ChangeLog_RecordsTheYearItsSourcesAndInvoices_AndTheTransferWithBuchungAndAnnex()
    {
        using var books = await NewBooksAsync();
        var jahr = await WorkedYearAsync(books);
        var rechnung = jahr.GetProperty("berechnung").GetProperty("rechnungen")[1].GetProperty("id").GetGuid();
        jahr = await OkAsync(await books.Client.DeleteAsync($"{books.Eigenverbrauch()}/rechnungen/{rechnung}?version={Version(jahr)}"));
        jahr = await UebernehmenAsync(books, jahr);
        using var undo = await books.Client.DeleteAsync(books.Uebernahme());
        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());

        var log = await books.Client.GetFromJsonAsync<AuditPageBody>($"{books.Path}/audit?take=200");

        var entries = log!.Entries.Select(entry => (entry.EntityType, entry.EntityLabel, entry.Action)).ToList();
        CollectionAssert.IsSubsetOf(
            new[]
            {
                ("EigenverbrauchJahr", "Eigenverbrauch 2026, Wohnhaus", "Created"),
                ("EigenverbrauchJahr", "Eigenverbrauch 2026, Wohnhaus", "Changed"),
                ("EigenverbrauchQuelle", "Eigenverbrauch 2026, Wohnhaus, Quelle für Zukauf", "Created"),
                ("EigenverbrauchRechnungszeile", "Eigenverbrauch 2026, Wohnhaus, Rechnung 01.01.2026 bis 30.04.2026", "Created"),
                ("EigenverbrauchRechnungszeile", "Eigenverbrauch 2026, Wohnhaus, Rechnung 01.05.2026 bis 31.05.2026", "Deleted"),
                ("Buchung", "Eigenverbrauch 2026 vom 31.12.2026", "Created"),
                ("Buchung", "Eigenverbrauch 2026 vom 31.12.2026", "Deleted"),
                ("Beleg", "Berechnung Eigenverbrauch 2026.pdf", "Created"),
                ("Beleg", "Berechnung Eigenverbrauch 2026.pdf", "Changed"),
            },
            entries,
            string.Join(Environment.NewLine, entries));
    }
}
