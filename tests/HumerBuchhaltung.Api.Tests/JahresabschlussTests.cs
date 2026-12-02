using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Closing a year (S1-14) through the API, with a fixed clock on 20 February 2027: a fictitious Mandant with quarterly UVA
/// (Istbesteuerung) books 2026, reports its four quarters and closes the year. Then every way into the closed year is tried.
/// </summary>
[TestClass]
public sealed class JahresabschlussTests
{
    private static readonly DateTimeOffset Heute = new(2027, 2, 20, 9, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new EigenverbrauchTests.FixedTime(Heute));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>
    /// The books of 2026. E1 and A1 count in 2026 and its UVA. U1 is not paid. J1 is the December lease paid on 5 January 2027,
    /// assigned to 2026 in the Einnahmen-Ausgaben-Rechnung, its Umsatzsteuer in the first quarter of 2027. J2 is the January
    /// rent paid on 28 December 2026, reported in the fourth quarter of 2026, assigned to 2027.
    /// </summary>
    internal sealed record Jahr(RechnungsBooks Books, Guid MandantId, Guid Ausgaben, Dictionary<string, Guid> Ids) : IDisposable
    {
        public HttpClient Client => Books.Client;

        public string Path => Books.Path;

        public string Abschluss(int jahr = 2026) => $"{Path}/jahresabschluss/{jahr}";

        public void Dispose() => Books.Dispose();
    }

    internal static async Task<Jahr> NeuesJahrAsync(ApiFactory factory, bool melden = true)
    {
        var books = await RechnungsBooks.NewAsync(factory, Profil.Regel(), "Probe Abschluss");
        var mandantId = Guid.Parse(books.Path.Split('/')[^1]);
        var ausgaben = (await books.PostOkAsync($"{books.Path}/kategorien", new { name = "Büromaterial", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeAufwendungen" }, new { jahr = 2027, zeile = "UebrigeAufwendungen" } } })).GetProperty("id").GetGuid();
        var pacht = (await books.PostOkAsync($"{books.Path}/kategorien", new { name = "Pacht", kind = "Einnahme", isActive = true, regelmaessigWiederkehrend = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" }, new { jahr = 2027, zeile = "Erloese" } } })).GetProperty("id").GetGuid();
        var miete = (await books.PostOkAsync($"{books.Path}/kategorien", new { name = "Miete", kind = "Ausgabe", isActive = true, regelmaessigWiederkehrend = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeAufwendungen" }, new { jahr = 2027, zeile = "UebrigeAufwendungen" } } })).GetProperty("id").GetGuid();
        var jahr = new Jahr(books, mandantId, ausgaben, []);

        jahr.Ids["E1"] = Id(await books.PostOkAsync($"{books.Path}/buchungen", Buchung("Einnahme", "E1", books.Provision, "USt20", 120m, 24m, "2026-03-10", null, "2026-03-15", books.Kunde)));
        jahr.Ids["A1"] = Id(await books.PostOkAsync($"{books.Path}/buchungen", Buchung("Ausgabe", "A1", ausgaben, "VSt20", 50m, 10m, "2026-11-18", null, "2026-11-20", books.Kunde)));
        jahr.Ids["U1"] = Id(await books.PostOkAsync($"{books.Path}/buchungen", Buchung("Ausgabe", "U1", ausgaben, "VSt20", 80m, 16m, "2026-12-28", null, null, books.Kunde)));
        var j1 = await books.PostOkAsync($"{books.Path}/buchungen", Buchung("Einnahme", "J1", pacht, "USt20", 300m, 60m, "2027-01-02", "2026-12-31", "2027-01-05", books.Kunde));
        jahr.Ids["J1"] = Id(j1);
        await books.PutOkAsync($"{books.Path}/buchungen/{Id(j1)}/ea-jahr", new { jahr = 2026, version = j1.GetProperty("version").GetInt32() });
        var j2 = await books.PostOkAsync($"{books.Path}/buchungen", Buchung("Ausgabe", "J2", miete, "VSt20", 400m, 80m, "2026-12-20", "2027-01-31", "2026-12-28", books.Kunde));
        jahr.Ids["J2"] = Id(j2);
        await books.PutOkAsync($"{books.Path}/buchungen/{Id(j2)}/ea-jahr", new { jahr = 2027, version = j2.GetProperty("version").GetInt32() });

        // A Beleg proves E1.
        var beleg = await books.UploadPdfAsync("Beleg E1");
        jahr.Ids["Beleg"] = beleg;
        await books.PutOkAsync($"{books.Path}/belege/{beleg}/buchung", new { buchungId = jahr.Ids["E1"] });

        if (melden)
        {
            foreach (var (quartal, am) in new[] { (1, "2026-04-14"), (2, "2026-07-14"), (3, "2026-10-14"), (4, "2027-02-14") })
            {
                await books.PostOkAsync($"{books.Path}/uva/2026-Q{quartal}/meldung", new { gemeldetAm = am });
            }
        }

        return jahr;
    }

    internal static object Buchung(string art, string nummer, Guid kategorie, string schluessel, decimal netto, decimal ust, string beleg, string? leistung, string? zahlung, Guid partner) =>
        new
        {
            art,
            geschaeftspartnerId = partner,
            belegnummer = nummer,
            belegdatum = beleg,
            leistungsdatum = leistung,
            zahlungsdatum = zahlung,
            zahlungsweg = "Bank",
            positionen = new[] { new { bezeichnung = nummer, kategorieId = kategorie, steuerschluessel = schluessel, netto, umsatzsteuer = ust, brutto = netto + ust } },
        };

    internal static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    internal static async Task<JsonElement> StandAsync(Jahr jahr, int year = 2026) =>
        await jahr.Client.GetFromJsonAsync<JsonElement>(jahr.Abschluss(year));

    internal static async Task<JsonElement> AbschliessenAsync(Jahr jahr, string? notiz = null)
    {
        var stand = await StandAsync(jahr);
        return await jahr.Books.PostOkAsync(jahr.Abschluss(), new { bestaetigt = true, stand = stand.GetProperty("stand").GetString(), notiz });
    }

    internal static async Task<string> StatusAsync(Jahr jahr, string key) =>
        (await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/buchungen/{jahr.Ids[key]}")).GetProperty("status").GetString()!;

    internal static async Task<int> VersionAsync(Jahr jahr, string key) =>
        (await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/buchungen/{jahr.Ids[key]}")).GetProperty("version").GetInt32();

    internal static JsonElement Punkt(JsonElement stand, string art) =>
        stand.GetProperty("punkte").EnumerateArray().Single(punkt => punkt.GetProperty("art").GetString() == art);

    internal static async Task AssertJahrAbgeschlossenAsync(HttpResponseMessage response, string was)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.IsFalse(response.IsSuccessStatusCode, $"{was}: {body}");
        Assert.Contains("2026 ist abgeschlossen", body, $"{was}: {body}");
    }

    // --- The checklist -----------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Stand_BeforeTheQuartersAreReported_IsHinderedByTheUva_AndShowsHints()
    {
        using var jahr = await NeuesJahrAsync(s_factory, melden: false);

        var stand = await StandAsync(jahr);

        Assert.IsFalse(stand.GetProperty("abschliessbar").GetBoolean());
        Assert.AreEqual("Erledigt", Punkt(stand, "JahrVorbei").GetProperty("stand").GetString());
        var uva = Punkt(stand, "Uva");
        Assert.AreEqual(("Hindert", 4, "2026-Q1"), (uva.GetProperty("stand").GetString(), uva.GetProperty("anzahl").GetInt32(), uva.GetProperty("zeitraum").GetString()));
        Assert.AreEqual(("Hinweis", 1), (Punkt(stand, "Unbezahlt").GetProperty("stand").GetString(), Punkt(stand, "Unbezahlt").GetProperty("anzahl").GetInt32()));
        Assert.AreEqual("Hinweis", Punkt(stand, "OhneBeleg").GetProperty("stand").GetString(), "A1 and U1 have no Beleg.");
        Assert.AreEqual("Hinweis", Punkt(stand, "Jahresmappe").GetProperty("stand").GetString());
        Assert.AreEqual("2033-12-31", stand.GetProperty("aufbewahrenBis").GetString());
        Assert.AreNotEqual("Hindert", Punkt(stand, "Pruefung").GetProperty("stand").GetString(), "The Prüfung is a hint; the person decides.");
    }

    [TestMethod]
    public async Task Stand_OfTheRunningYear_IsHinderedUntilItIsOver()
    {
        using var jahr = await NeuesJahrAsync(s_factory, melden: false);

        var stand = await StandAsync(jahr, 2027);

        Assert.AreEqual("Hindert", Punkt(stand, "JahrVorbei").GetProperty("stand").GetString());
        Assert.AreEqual("2028-01-01", stand.GetProperty("fruehestensAm").GetString());
        Assert.IsFalse(stand.GetProperty("abschliessbar").GetBoolean());
    }

    [TestMethod]
    public async Task Stand_AVorschlagThatWouldCountInTheYear_Hinders()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await VorschlagAsync(jahr, "2026-12-01");

        var stand = await StandAsync(jahr);
        using var abschliessen = await jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand = stand.GetProperty("stand").GetString() });

        Assert.AreEqual(("Hindert", 1), (Punkt(stand, "Eingang").GetProperty("stand").GetString(), Punkt(stand, "Eingang").GetProperty("anzahl").GetInt32()));
        Assert.AreEqual(HttpStatusCode.Conflict, abschliessen.StatusCode);
        StringAssert.Contains(await abschliessen.Content.ReadAsStringAsync(), "Vorschlag");
    }

    // --- Closing --------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Abschliessen_FestschreibtWhatCountsInTheYear_LeavesTheUnpaidAndTheNeighbouringYearsOpen()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var vorher = await StandAsync(jahr);

        var abgeschlossen = await AbschliessenAsync(jahr, "Erklärungen abgegeben");

        Assert.IsTrue(vorher.GetProperty("abschliessbar").GetBoolean(), vorher.ToString());
        Assert.AreEqual((2, 1), (vorher.GetProperty("festzuschreiben").GetInt32(), vorher.GetProperty("bleibenOffen").GetInt32()), "E1 and A1; U1 stays open.");
        var abschluss = abgeschlossen.GetProperty("abschluss");
        Assert.AreEqual(("Erklärungen abgegeben", 2), (abschluss.GetProperty("notiz").GetString(), abschluss.GetProperty("festgeschrieben").GetInt32()));
        Assert.IsFalse(string.IsNullOrEmpty(abschluss.GetProperty("abgeschlossenVon").GetString()));
        Assert.AreEqual(("Festgeschrieben", "Festgeschrieben"), (await StatusAsync(jahr, "E1"), await StatusAsync(jahr, "A1")));
        Assert.AreEqual("Geprueft", await StatusAsync(jahr, "U1"), "Unpaid: it counts in the year of its payment.");
        Assert.AreEqual("Geprueft", await StatusAsync(jahr, "J1"), "Its UVA is still to come in 2027; the closed year locks it anyway.");
        Assert.AreEqual("Gemeldet", await StatusAsync(jahr, "J2"), "It counts in the Einnahmen-Ausgaben-Rechnung of 2027, closed with 2027.");
        Assert.AreEqual(0, abgeschlossen.GetProperty("punkte").GetArrayLength());
    }

    [TestMethod]
    public async Task Abschliessen_ASecondTime_OnAStaleState_OrWithoutConfirmation_IsRefused()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var stand = (await StandAsync(jahr)).GetProperty("stand").GetString();

        using var ohneBestaetigung = await jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = false, stand });
        using var veraltet = await jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand = "0123456789abcdef0123456789abcdef" });
        await AbschliessenAsync(jahr);
        using var zweites = await jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand });

        Assert.AreEqual(HttpStatusCode.BadRequest, ohneBestaetigung.StatusCode);
        StringAssert.Contains(await ohneBestaetigung.Content.ReadAsStringAsync(), "bestaetigt");
        Assert.AreEqual(HttpStatusCode.Conflict, veraltet.StatusCode);
        StringAssert.Contains(await veraltet.Content.ReadAsStringAsync(), "Inzwischen geändert");
        Assert.AreEqual(HttpStatusCode.Conflict, zweites.StatusCode);
        StringAssert.Contains(await zweites.Content.ReadAsStringAsync(), "Schon abgeschlossen");
    }

    [TestMethod]
    public async Task Abschliessen_AfterAChangeOfTheBooks_IsRefusedAsStale()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var stand = (await StandAsync(jahr)).GetProperty("stand").GetString();
        await jahr.Books.PostOkAsync($"{jahr.Path}/buchungen", Buchung("Ausgabe", "U2", jahr.Ausgaben, "VSt20", 10m, 2m, "2026-12-29", null, null, jahr.Books.Kunde));

        using var abschliessen = await jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand });

        Assert.AreEqual(HttpStatusCode.Conflict, abschliessen.StatusCode);
        Assert.IsTrue((await StandAsync(jahr)).GetProperty("abschluss").ValueKind == JsonValueKind.Null);
    }

    [TestMethod]
    public async Task Abschliessen_TwiceAtTheSameMoment_ClosesOnce()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var stand = (await StandAsync(jahr)).GetProperty("stand").GetString();

        var antworten = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => jahr.Client.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand })));

        try
        {
            Assert.AreEqual(1, antworten.Count(antwort => antwort.StatusCode == HttpStatusCode.OK), string.Join(" | ", await Task.WhenAll(antworten.Select(antwort => antwort.Content.ReadAsStringAsync()))));
            Assert.AreEqual(1, antworten.Count(antwort => antwort.StatusCode == HttpStatusCode.Conflict));
            Assert.AreEqual(2, (await StandAsync(jahr)).GetProperty("abschluss").GetProperty("festgeschrieben").GetInt32());
        }
        finally
        {
            foreach (var antwort in antworten)
            {
                antwort.Dispose();
            }
        }
    }

    [TestMethod]
    public async Task Abschliessen_AJanuaryPaymentAssignedToTheOldYear_DoesNotCloseTheNewYear()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);

        var stand2027 = await StandAsync(jahr, 2027);
        var neu = await jahr.Books.PostOkAsync($"{jahr.Path}/buchungen", Buchung("Ausgabe", "A2027", jahr.Ausgaben, "VSt20", 20m, 4m, "2027-02-01", null, "2027-02-02", jahr.Books.Kunde));
        using var zurueck2027 = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/buchungen/{jahr.Ids["J2"]}/ea-jahr", new { jahr = (int?)null, version = await VersionAsync(jahr, "J2") });

        Assert.AreEqual(JsonValueKind.Null, stand2027.GetProperty("abschluss").ValueKind, "Only the record closes a year.");
        Assert.AreEqual("Geprueft", neu.GetProperty("status").GetString());
        await AssertJahrAbgeschlossenAsync(zurueck2027, "J2 back into the year of its payment");
    }

    // --- After closing --------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task ClosedYear_RefusesEveryChangeOfTheBooks_AndTellsWhatToDoInstead()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);

        using var neu = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/buchungen", Buchung("Ausgabe", "SPAET", jahr.Ausgaben, "VSt20", 30m, 6m, "2026-12-30", null, "2026-12-30", jahr.Books.Kunde));
        using var bezahltIm = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/buchungen/{jahr.Ids["U1"]}", Mit(Buchung("Ausgabe", "U1", jahr.Ausgaben, "VSt20", 80m, 16m, "2026-12-28", null, "2026-12-31", jahr.Books.Kunde), await VersionAsync(jahr, "U1")));
        using var festgeschrieben = await jahr.Client.DeleteAsync($"{jahr.Path}/buchungen/{jahr.Ids["E1"]}?version={await VersionAsync(jahr, "E1")}");
        using var j1Loeschen = await jahr.Client.DeleteAsync($"{jahr.Path}/buchungen/{jahr.Ids["J1"]}?version={await VersionAsync(jahr, "J1")}");
        using var j1Aendern = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/buchungen/{jahr.Ids["J1"]}/ea-jahr", new { jahr = (int?)null, version = await VersionAsync(jahr, "J1") });
        using var stornoIm = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/buchungen/{jahr.Ids["A1"]}/storno", new { datum = "2026-12-31", begruendung = "Falsch" });
        using var nachtrag = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/uva/2026-Q4/nachtraege", Buchung("Einnahme", "NACHTRAG", jahr.Books.Provision, "USt20", 10m, 2m, "2026-11-02", null, "2026-11-05", jahr.Books.Kunde));

        await AssertJahrAbgeschlossenAsync(neu, "new Buchung paid in the closed year");
        Assert.AreEqual(HttpStatusCode.Conflict, neu.StatusCode);
        await AssertJahrAbgeschlossenAsync(bezahltIm, "payment of an unpaid one in the closed year");
        Assert.AreEqual(HttpStatusCode.Conflict, festgeschrieben.StatusCode);
        StringAssert.Contains(await festgeschrieben.Content.ReadAsStringAsync(), "festgeschrieben");
        await AssertJahrAbgeschlossenAsync(j1Loeschen, "deleting a Buchung of its Einnahmen-Ausgaben-Rechnung");
        await AssertJahrAbgeschlossenAsync(j1Aendern, "taking a Buchung out of it");
        await AssertJahrAbgeschlossenAsync(stornoIm, "Storno dated in it");
        await AssertJahrAbgeschlossenAsync(nachtrag, "Nachtrag of its reported period");
        StringAssert.Contains(await neu.Content.ReadAsStringAsync(), "offenen Jahr", "The answer says what to do instead.");
    }

    [TestMethod]
    public async Task ClosedYear_AStornoToday_AndAnUnpaidBuchungPaidInTheOpenYear_ArePossible()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);

        var storno = await jahr.Books.PostOkAsync($"{jahr.Path}/buchungen/{jahr.Ids["A1"]}/storno", new { begruendung = "Gutschrift erhalten" });
        var bezahlt = await jahr.Books.PutOkAsync($"{jahr.Path}/buchungen/{jahr.Ids["U1"]}", Mit(Buchung("Ausgabe", "U1", jahr.Ausgaben, "VSt20", 80m, 16m, "2026-12-28", null, "2027-01-10", jahr.Books.Kunde), await VersionAsync(jahr, "U1")));

        Assert.AreEqual("2027-02-20", storno.GetProperty("belegdatum").GetString(), "The Storno counts in the open year.");
        Assert.AreEqual("2027-01-10", bezahlt.GetProperty("zahlungsdatum").GetString());
    }

    [TestMethod]
    public async Task ClosedYear_AVorschlagIsNotConfirmedIntoIt_ButCanBeRejected()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);
        var (id, version) = await VorschlagAsync(jahr, "2026-12-01");

        using var bestaetigen = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/vorschlaege/confirm", new { vorschlaege = new[] { new { id, version } } });
        using var verwerfen = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/vorschlaege/reject", new { vorschlaege = new[] { new { id, version } } });

        await AssertJahrAbgeschlossenAsync(bestaetigen, "confirming a Vorschlag into the closed year");
        Assert.AreEqual(HttpStatusCode.OK, verwerfen.StatusCode, await verwerfen.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task ClosedYear_TripsEigenverbrauchAndAnlagen_OfTheYearStay()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var fahrer = await jahr.Books.PostOkAsync($"{jahr.Path}/personen", new { firstName = "Anna", lastName = "Muster" });
        var fahrt = await jahr.Books.PostOkAsync($"{jahr.Path}/fahrten", new { datum = "2026-06-12", von = "Musterweg 1", nach = "Feldweg", kmEinfach = 8.4m, hinUndZurueck = true, zweck = "Kunde besucht", fahrerId = Id(fahrer) });
        var standort = await jahr.Books.PostOkAsync($"{jahr.Path}/standorte", new { name = "Wohnhaus" });
        var stand = await StandAsync(jahr);
        await jahr.Books.PostOkAsync(jahr.Abschluss(), new { bestaetigt = true, stand = stand.GetProperty("stand").GetString() });

        using var neueFahrt = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/fahrten", new { datum = "2026-07-01", von = "Musterweg 1", nach = "Feldweg", kmEinfach = 8.4m, zweck = "Kunde besucht", fahrerId = Id(fahrer) });
        using var fahrtLoeschen = await jahr.Client.DeleteAsync($"{jahr.Path}/fahrten/{Id(fahrt)}?version={fahrt.GetProperty("version").GetInt32()}");
        using var uebernahme = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/fahrten/jahre/2026/uebernahme", new { });
        using var quelle = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/eigenverbrauch/2026/{Id(standort)}/quellen", new { kwh = 1200m, version = 0 });
        using var anlage = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/wirtschaftsgueter", new { bezeichnung = "Speicher", inbetriebnahme = "2026-05-02", anschaffungskosten = 4_800m, nutzungsdauerJahre = 10 });
        var anlage2027 = await jahr.Books.PostOkAsync($"{jahr.Path}/wirtschaftsgueter", new { bezeichnung = "Speicher", inbetriebnahme = "2027-02-02", anschaffungskosten = 4_800m, nutzungsdauerJahre = 10 });

        Assert.AreEqual("Hinweis", Punkt(stand, "Fahrten").GetProperty("stand").GetString(), "One trip, not taken over.");
        Assert.AreEqual("Hinweis", Punkt(stand, "Eigenverbrauch").GetProperty("stand").GetString());
        await AssertJahrAbgeschlossenAsync(neueFahrt, "a trip of the closed year");
        await AssertJahrAbgeschlossenAsync(fahrtLoeschen, "deleting a trip of it");
        await AssertJahrAbgeschlossenAsync(uebernahme, "taking its Fahrtenliste over");
        await AssertJahrAbgeschlossenAsync(quelle, "its Eigenverbrauch");
        Assert.AreEqual(HttpStatusCode.Conflict, anlage.StatusCode, "an Anlage depreciated in it");
        StringAssert.Contains(await anlage.Content.ReadAsStringAsync(), "Anlagenverzeichnis 2026");
        Assert.AreEqual("Speicher", anlage2027.GetProperty("data").GetProperty("bezeichnung").GetString());
    }

    [TestMethod]
    public async Task ClosedYear_TheBelegOfAFestgeschriebenenBuchung_StaysWithIt_AndIsKeptSevenYears()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);

        using var loesen = await jahr.Client.DeleteAsync($"{jahr.Path}/belege/{jahr.Ids["Beleg"]}/buchung");
        var beleg = await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/belege/{jahr.Ids["Beleg"]}");

        Assert.AreEqual(HttpStatusCode.Conflict, loesen.StatusCode);
        StringAssert.Contains(await loesen.Content.ReadAsStringAsync(), "abgeschlossenen Jahres");
        Assert.AreEqual(("2033-12-31", jahr.Ids["E1"]), (beleg.GetProperty("aufbewahrenBis").GetString(), beleg.GetProperty("buchungId").GetGuid()));
    }

    [TestMethod]
    public async Task ClosedYear_AnInvoiceIsNeitherIssuedNorPaidInIt_ButCancelledToday()
    {
        using var jahr = await NeuesJahrAsync(s_factory, melden: false);
        var dezember = await jahr.Books.IssueAsync(await jahr.Books.DraftAsync(200m, leistungBis: "2026-11-30"), "2026-12-01");
        foreach (var (quartal, am) in new[] { (1, "2026-04-14"), (2, "2026-07-14"), (3, "2026-10-14"), (4, "2027-02-14") })
        {
            await jahr.Books.PostOkAsync($"{jahr.Path}/uva/2026-Q{quartal}/meldung", new { gemeldetAm = am });
        }

        await AbschliessenAsync(jahr);

        var entwurf = await jahr.Books.DraftAsync(150m, leistungBis: "2026-12-15");
        using var ausstellen = await jahr.Client.PostAsJsonAsync($"{jahr.Books.Rechnungen}/{Id(entwurf)}/ausstellen", new { rechnungsdatum = "2026-12-30", version = entwurf.GetProperty("version").GetInt32() });
        using var bezahlt = await jahr.Client.PutAsJsonAsync($"{jahr.Books.Rechnungen}/{Id(dezember)}/zahlung", new { bezahltAm = "2026-12-20", version = dezember.GetProperty("version").GetInt32() });
        var storno = await jahr.Books.PostOkAsync($"{jahr.Books.Rechnungen}/{Id(dezember)}/storno", new { korrektur = false, version = dezember.GetProperty("version").GetInt32() });

        await AssertJahrAbgeschlossenAsync(ausstellen, "issuing an invoice dated in the closed year");
        await AssertJahrAbgeschlossenAsync(bezahlt, "a payment in the closed year");
        Assert.IsTrue(storno.GetProperty("stornorechnung").GetProperty("nummer").GetString()!.StartsWith("2027-", StringComparison.Ordinal), storno.ToString());
    }

    [TestMethod]
    public async Task ClosedYear_Sollbesteuerung_AnInvoiceReportedInItButUnpaid_IsPaidInTheOpenYear()
    {
        // Arrange: Sollbesteuerung; a December invoice is reported with the fourth quarter, not paid.
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Regel(soll: true), "Probe Soll");
        var dezember = await books.IssueAsync(await books.DraftAsync(200m, leistungBis: "2026-11-30"), "2026-12-01");
        foreach (var (quartal, am) in new[] { (1, "2026-04-14"), (2, "2026-07-14"), (3, "2026-10-14"), (4, "2027-02-14") })
        {
            await books.PostOkAsync($"{books.Path}/uva/2026-Q{quartal}/meldung", new { gemeldetAm = am });
        }

        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/jahresabschluss/2026");
        await books.PostOkAsync($"{books.Path}/jahresabschluss/2026", new { bestaetigt = true, stand = stand.GetProperty("stand").GetString() });

        // Act
        using var imJahr = await books.Client.PutAsJsonAsync($"{books.Rechnungen}/{Id(dezember)}/zahlung", new { bezahltAm = "2026-12-20", version = dezember.GetProperty("version").GetInt32() });
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(dezember)}/zahlung", new { bezahltAm = "2027-01-20", version = dezember.GetProperty("version").GetInt32() });
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{bezahlt.GetProperty("buchungId").GetGuid()}");

        // Assert: its Umsatzsteuer stays reported in 2026; the money counts in 2027.
        Assert.AreEqual(0, stand.GetProperty("festzuschreiben").GetInt32(), "Unpaid: it counts in no Einnahmen-Ausgaben-Rechnung yet.");
        await AssertJahrAbgeschlossenAsync(imJahr, "a payment dated in the closed year");
        Assert.AreEqual(("Gemeldet", "2027-01-20"), (buchung.GetProperty("status").GetString(), buchung.GetProperty("zahlungsdatum").GetString()));
    }

    [TestMethod]
    public async Task ClosedYear_TheBelegOfABuchungLockedButNotYetFestgeschrieben_StaysToo_AlsoWhenLaidOffBefore()
    {
        // Arrange: J1 counts in the closed Einnahmen-Ausgaben-Rechnung 2026, but is festgeschrieben only with 2027. Beleg A
        // proves it; Beleg B proved it and was laid off before the closing.
        using var jahr = await NeuesJahrAsync(s_factory);
        var a = await jahr.Books.UploadPdfAsync("Beleg A zu J1");
        await jahr.Books.PutOkAsync($"{jahr.Path}/belege/{a}/buchung", new { buchungId = jahr.Ids["J1"] });
        var b = await jahr.Books.UploadPdfAsync("Beleg B zu J1");
        await jahr.Books.PutOkAsync($"{jahr.Path}/belege/{b}/buchung", new { buchungId = jahr.Ids["J1"] });
        using (var loesenVorher = await jahr.Client.DeleteAsync($"{jahr.Path}/belege/{b}/buchung"))
        {
            Assert.AreEqual(HttpStatusCode.OK, loesenVorher.StatusCode, await loesenVorher.Content.ReadAsStringAsync());
        }

        await AbschliessenAsync(jahr);

        // Act
        using var loesen = await jahr.Client.DeleteAsync($"{jahr.Path}/belege/{a}/buchung");
        using var loeschen = await jahr.Client.DeleteAsync($"{jahr.Path}/belege/{b}");
        var beleg = await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/belege/{a}");

        // Assert: kept until the end of 2034 – J1 counts in 2027 too (its UVA), so seven years from the end of 2027.
        Assert.AreEqual("Geprueft", await StatusAsync(jahr, "J1"));
        Assert.AreEqual(HttpStatusCode.Conflict, loesen.StatusCode);
        StringAssert.Contains(await loesen.Content.ReadAsStringAsync(), "abgeschlossenen Jahres");
        Assert.AreEqual(HttpStatusCode.Conflict, loeschen.StatusCode, await loeschen.Content.ReadAsStringAsync());
        StringAssert.Contains(await loeschen.Content.ReadAsStringAsync(), "abgeschlossenen Jahres");
        Assert.AreEqual("2034-12-31", beleg.GetProperty("aufbewahrenBis").GetString());
    }

    // --- Master data ---------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task ClosedYear_AKategorieUsedInIt_KeepsWhatCalculates_ItsNameStaysFree()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);
        var kategorie = $"{jahr.Path}/kategorien/{jahr.Books.Provision}";

        using var zeile2026 = await jahr.Client.PutAsJsonAsync(kategorie, new { auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeErtraege" }, new { jahr = 2027, zeile = "Erloese" } } });
        using var nichtAnsetzbar = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/kategorien/{jahr.Ausgaben}", new { nichtAnsetzbar = true, hinweis = "Nur zur Information.", auswertungszeilen = Array.Empty<object>() });
        var name = await jahr.Books.PutOkAsync(kategorie, new { name = "Provisionen" });
        var zeile2027 = await jahr.Books.PutOkAsync(kategorie, new { auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" }, new { jahr = 2027, zeile = "UebrigeErtraege" } } });

        await AssertFeldAsync(zeile2026, "auswertungszeilen");
        await AssertFeldAsync(nichtAnsetzbar, "nichtAnsetzbar");
        Assert.AreEqual("Provisionen", name.GetProperty("data").GetProperty("name").GetString());
        Assert.AreEqual(2, zeile2027.GetProperty("data").GetProperty("auswertungszeilen").GetArrayLength());
    }

    [TestMethod]
    public async Task ClosedYear_ASteuerprofilCoveringIt_StaysAsItIs_ANewOneFromTheOpenYearIsPossible()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr);
        var profil = (await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/steuerprofile"))[0].GetProperty("id").GetGuid();

        using var monatlich = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/steuerprofile/{profil}", new { uvaZeitraum = "Monat" });
        using var imJahr = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/steuerprofile", new Profil("2026-07-01", "EinnahmenAusgabenRechnung", "Regelbesteuerung", true, "Monat", "Istbesteuerung"));
        using var loeschen = await jahr.Client.DeleteAsync($"{jahr.Path}/steuerprofile/{profil}");
        var notiz = await jahr.Books.PutOkAsync($"{jahr.Path}/steuerprofile/{profil}", new { note = "Seit Gründung" });
        var ab2027 = await jahr.Books.PostOkAsync($"{jahr.Path}/steuerprofile", new Profil("2027-01-01", "EinnahmenAusgabenRechnung", "Regelbesteuerung", true, "Monat", "Istbesteuerung"));

        await AssertFeldAsync(monatlich, "validFrom");
        await AssertFeldAsync(imJahr, "validFrom");
        await AssertFeldAsync(loeschen, "validFrom");
        Assert.AreEqual("Seit Gründung", notiz.GetProperty("data").GetProperty("note").GetString());
        Assert.AreEqual("2027-01-01", ab2027.GetProperty("data").GetProperty("validFrom").GetString());
    }

    [TestMethod]
    public async Task ClosedYear_ADistributionKeyCoveringIt_StaysAsItIs_ANewOneFromTheOpenYearIsPossible()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var anna = Id(await jahr.Books.PostOkAsync($"{jahr.Path}/personen", new { firstName = "Anna", lastName = "Muster" }));
        var bernd = Id(await jahr.Books.PostOkAsync($"{jahr.Path}/personen", new { firstName = "Bernd", lastName = "Beispiel" }));
        await jahr.Books.PutOkAsync($"{jahr.Path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = anna, sharePercent = 100m } } });
        await AbschliessenAsync(jahr);

        var gleich = await jahr.Books.PutOkAsync($"{jahr.Path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = anna, sharePercent = 100m } } });
        using var anders = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/beteiligungen", new { validFrom = "2026-01-01", anteile = new[] { new { personId = anna, sharePercent = 50m }, new { personId = bernd, sharePercent = 50m } } });
        using var imJahr = await jahr.Client.PutAsJsonAsync($"{jahr.Path}/beteiligungen", new { validFrom = "2026-07-01", anteile = new[] { new { personId = bernd, sharePercent = 100m } } });
        using var loeschen = await jahr.Client.DeleteAsync($"{jahr.Path}/beteiligungen/2026-01-01");
        await jahr.Books.PutOkAsync($"{jahr.Path}/beteiligungen", new { validFrom = "2027-01-01", anteile = new[] { new { personId = anna, sharePercent = 50m }, new { personId = bernd, sharePercent = 50m } } });
        using var loeschen2027 = await jahr.Client.DeleteAsync($"{jahr.Path}/beteiligungen/2027-01-01");

        Assert.AreEqual("2026-01-01", gleich.GetProperty("data").GetProperty("validFrom").GetString(), "Stored unchanged: nothing changes.");
        await AssertFeldAsync(anders, "validFrom");
        await AssertFeldAsync(imJahr, "validFrom");
        await AssertFeldAsync(loeschen, "validFrom");
        Assert.AreEqual(HttpStatusCode.NoContent, loeschen2027.StatusCode, await loeschen2027.Content.ReadAsStringAsync());
    }

    // --- The rule on saving --------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task RuleOnSaving_StopsWhatGoesAroundTheServices_WithItsOwnException()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var fahrer = Id(await jahr.Books.PostOkAsync($"{jahr.Path}/personen", new { firstName = "Anna", lastName = "Muster" }));
        await AbschliessenAsync(jahr);

        // The application's own context, with the Mandant open as in a request: its rule on saving runs.
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Application.Mandanten.MandantScope>().Open(jahr.MandantId);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Add(Domain.Fahrten.Fahrt.Create(Guid.CreateVersion7(), jahr.MandantId, new Domain.Fahrten.FahrtData(new DateOnly(2026, 6, 1), null, "Musterweg 1", "Feldweg", 8.4m, false, "Kunde", fahrer, 0, null, null), Heute));
        var fahrt = await Assert.ThrowsExactlyAsync<Application.Jahresabschluss.JahrAbgeschlossenException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        context.Add(Domain.Anlagenverzeichnis.Wirtschaftsgut.Create(Guid.CreateVersion7(), jahr.MandantId, new Domain.Anlagenverzeichnis.WirtschaftsgutData("Speicher", null, null, null, new DateOnly(2026, 5, 2), 4_800m, 10, null, null, null)));
        var anlage = await Assert.ThrowsExactlyAsync<Application.Jahresabschluss.JahrAbgeschlossenException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        var buchung = await context.Set<Domain.Buchhaltung.Buchung>().IgnoreQueryFilters().SingleAsync(entry => entry.Id == jahr.Ids["J1"]);
        context.Remove(buchung);
        var geloescht = await Assert.ThrowsExactlyAsync<Application.Jahresabschluss.JahrAbgeschlossenException>(() => context.SaveChangesAsync());

        Assert.AreEqual((2026, 2026, 2026), (fahrt.Jahr, anlage.Jahr, geloescht.Jahr));
    }

    [TestMethod]
    public async Task RuleOnSaving_ItsExceptionIsAnsweredLikeTheServicesRefusal_NeverAsAnError()
    {
        // The middleware of the application, with a request whose save the rule on saving stopped.
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new Microsoft.AspNetCore.Builder.ApplicationBuilder(services);
        Jahresabschluss.JahrAbgeschlossenAntwort.UseJahrAbgeschlossenAntwort(app);
        Microsoft.AspNetCore.Builder.RunExtensions.Run(app, _ => throw new Application.Jahresabschluss.JahrAbgeschlossenException(2026, "The year 2026 is closed."));
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
        http.Response.Body = new MemoryStream();

        await app.Build()(http);

        http.Response.Body.Position = 0;
        var problem = await JsonDocument.ParseAsync(http.Response.Body);
        Assert.AreEqual(409, http.Response.StatusCode);
        Assert.AreEqual("Jahr abgeschlossen", problem.RootElement.GetProperty("title").GetString());
        StringAssert.Contains(problem.RootElement.GetProperty("detail").GetString(), "Das Jahr 2026 ist abgeschlossen");
    }
    internal static async Task AssertFeldAsync(HttpResponseMessage response, string feld)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, body);
        var errors = JsonDocument.Parse(body).RootElement.GetProperty("errors");
        StringAssert.Contains(errors.GetProperty(feld)[0].GetString(), "2026 ist abgeschlossen", body);
    }

    // --- Who may and the start page -------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task OtherMandant_CanNeitherReadNorClose()
    {
        using var jahr = await NeuesJahrAsync(s_factory);
        var (stranger, _) = await s_factory.SignInNewUserAsync();
        using var _ = stranger;

        using var lesen = await stranger.GetAsync(jahr.Abschluss());
        using var abschliessen = await stranger.PostAsJsonAsync(jahr.Abschluss(), new { bestaetigt = true, stand = "x" });

        Assert.AreEqual((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (lesen.StatusCode, abschliessen.StatusCode));
        Assert.AreEqual(JsonValueKind.Null, (await StandAsync(jahr)).GetProperty("abschluss").ValueKind);
    }

    [TestMethod]
    public async Task StartPage_NamesTheYearThatCanBeClosed_UntilItIs()
    {
        using var jahr = await NeuesJahrAsync(s_factory);

        var vorher = await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/offene-punkte?jahr=2027");
        await AbschliessenAsync(jahr);
        var nachher = await jahr.Client.GetFromJsonAsync<JsonElement>($"{jahr.Path}/offene-punkte?jahr=2027");

        Assert.AreEqual(2026, vorher.GetProperty("abschliessbaresJahr").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, nachher.GetProperty("abschliessbaresJahr").ValueKind);
    }

    // --- Helpers --------------------------------------------------------------------------------------------------------------

    internal static Dictionary<string, object?> Mit(object buchung, int version)
    {
        var json = JsonSerializer.SerializeToElement(buchung, JsonSerializerOptions.Web);
        var felder = json.EnumerateObject().ToDictionary(feld => feld.Name, feld => (object?)feld.Value);
        felder["version"] = version;
        return felder;
    }

    /// <summary>A Vorschlag from an import, paid on <paramref name="zahlung"/>: it counts nowhere until a person confirms it.</summary>
    internal static async Task<(Guid Id, int Version)> VorschlagAsync(Jahr jahr, string zahlung)
    {
        var tag = DateOnly.Parse(zahlung, System.Globalization.CultureInfo.InvariantCulture);
        var data = new BuchungData(BuchungArt.Ausgabe, jahr.Books.Kunde, "IMPORT-1", tag, null, tag, Zahlungsweg.Bank, null, null, [new BuchungPositionData("Import", jahr.Ausgaben, "VSt20", 40m, 8m, 48m, null)]);
        var vorschlag = Domain.Buchhaltung.Buchung.Propose(Guid.CreateVersion7(), jahr.MandantId, data, Herkunft.Email, "Postfach-Import", Heute);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        context.Add(vorschlag);
        await context.SaveChangesAsync();
        return (vorschlag.Id, vorschlag.Version);
    }
}
