using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static HumerBuchhaltung.Api.Tests.AssistentTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The tools the Assistent advises with, through the API with a scripted model: what they return, that they stay within the
/// open Mandant, that they only read, and that nothing identifying goes along. All values are invented.
/// </summary>
[TestClass]
public sealed class AssistentBeratungTests
{
    private static ApiFactory s_factory = null!;
    private static readonly SkriptModell s_modell = new();

    private sealed record Betrieb(HttpClient Client, Guid MandantId) : IDisposable
    {
        public string Path => $"/api/mandanten/{MandantId}";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("Assistent:FragenJeMinute", "1000"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, s_modell);
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Betrieb> NewMandantAsync(string type, string name = "Beispielbetrieb")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type });
            var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return new Betrieb(client, mandantId);
        }
    }

    private static async Task<JsonElement> SaveAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>
    /// Lets the model call one tool and answer with <paramref name="antwort"/>; gives the raw result the model got and the
    /// message as the thread keeps it.
    /// </summary>
    private static async Task<(string Roh, JsonElement Ergebnis, NachrichtBody Nachricht)> RufeAsync(HttpClient client, string path, string werkzeug, string argumente, string antwort = "Laut [V1].")
    {
        var marke = Guid.NewGuid().ToString("N");
        var roh = string.Empty;
        s_modell.Skripte[marke] = (_, ergebnisse) =>
        {
            if (ergebnisse.Count == 0)
            {
                return SkriptModell.Rufe((werkzeug, argumente));
            }

            roh = ergebnisse.Single().Ergebnis;
            return SkriptModell.Text(antwort);
        };
        var thread = await SaveAsync(client, HttpMethod.Post, $"{path}/assistent/threads", new { });
        using var response = await SendAsync(client, $"{path}/assistent", thread.GetProperty("kopf").GetProperty("id").GetGuid(), $"Bitte ansehen {marke}");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.IsLessThanOrEqualTo(new AssistentOptions().MaxErgebnisZeichen, roh.Length);
        using var document = JsonDocument.Parse(roh);
        Assert.IsFalse(document.RootElement.TryGetProperty("gekuerzt", out _), "The result fits as a whole.");
        return (roh, document.RootElement.Clone(), (await response.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last());
    }

    [TestMethod]
    public async Task Steuerprofil_SaysHowTheMandantIsTaxed_WithTheValuesOfTheYear_AndNothingIdentifying()
    {
        using var betrieb = await NewMandantAsync("Personengemeinschaft");
        await SaveAsync(betrieb.Client, HttpMethod.Put, $"{betrieb.Path}/stammdaten", new
        {
            officialName = "Beispielbetrieb GesbR",
            street = "Geheimweg 17",
            postalCode = "4999",
            city = "Verborgenau",
            steuernummer = "00 111/2222",
            uid = "ATU11223344",
        });
        await SaveAsync(betrieb.Client, HttpMethod.Post, $"{betrieb.Path}/bankkonten", new { label = "Firmenkonto", iban = "AT61 1904 3002 3457 3201", isActive = true });
        var clara = (await SaveAsync(betrieb.Client, HttpMethod.Post, $"{betrieb.Path}/personen", new
        {
            firstName = "Clara",
            lastName = "Erfunden",
            birthDate = "1980-01-31",
            steuernummer = "00 333/4444",
            street = "Privatgasse 5",
            postalCode = "4998",
            city = "Stillhausen",
            email = "clara@example.invalid",
        })).GetProperty("id").GetGuid();
        var david = (await SaveAsync(betrieb.Client, HttpMethod.Post, $"{betrieb.Path}/personen", new { firstName = "David", lastName = "Ausgedacht" })).GetProperty("id").GetGuid();
        await SaveAsync(betrieb.Client, HttpMethod.Put, $"{betrieb.Path}/beteiligungen", new { validFrom = "2020-01-01", anteile = new[] { new { personId = clara, sharePercent = 60 }, new { personId = david, sharePercent = 40 } } });
        await SaveAsync(betrieb.Client, HttpMethod.Post, $"{betrieb.Path}/steuerprofile", new
        {
            validFrom = "2020-01-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Kleinunternehmer",
            uvaZeitraum = "Keiner",
            note = "Steuernummer 00 111/2222 laut Bescheid",
        });
        await SaveAsync(betrieb.Client, HttpMethod.Post, $"{betrieb.Path}/steuerprofile", new
        {
            validFrom = "2024-01-01",
            gewinnermittlung = "EinnahmenAusgabenRechnung",
            umsatzsteuer = "Regelbesteuerung",
            verzichtAufKleinunternehmerbefreiung = true,
            uvaZeitraum = "Quartal",
        });

        var (roh, ergebnis, nachricht) = await RufeAsync(betrieb.Client, betrieb.Path, "steuerprofil_lesen", """{ "jahr": 2025 }""", "Regelbesteuerung laut Steuerprofil.");

        Assert.AreEqual((2025, "Personengemeinschaft"), (ergebnis.GetProperty("jahr").GetInt32(), ergebnis.GetProperty("art").GetString()));
        var geltend = ergebnis.GetProperty("steuerprofile").EnumerateArray().Single(profil => profil.GetProperty("gilt").GetBoolean());
        Assert.AreEqual(("2024-01-01", "Regelbesteuerung", "Quartal"), (geltend.GetProperty("gueltigAb").GetString(), geltend.GetProperty("umsatzsteuer").GetString(), geltend.GetProperty("uvaZeitraum").GetString()));
        Assert.IsTrue(geltend.GetProperty("verzichtAufKleinunternehmerbefreiung").GetBoolean());
        CollectionAssert.AreEquivalent(
            new[] { ("Clara Erfunden", 60m), ("David Ausgedacht", 40m) },
            ergebnis.GetProperty("beteiligte").EnumerateArray().Select(person => (person.GetProperty("name").GetString()!, person.GetProperty("anteilProzent").GetDecimal())).ToArray());
        Assert.IsTrue(ergebnis.TryGetProperty("kleinunternehmer", out var zaehler) && zaehler.TryGetProperty("bisZurGrenze", out _), roh);
        var regelwerk = ergebnis.GetProperty("regelwerk");
        foreach (var wert in new[] { "kilometergeld", "geringwertigeWirtschaftsgueterBis", "grundfreibetrag", "kleinunternehmer", "gsvgAusnahme", "veranlagung", "vorlaeufig", "nichtEnthalten" })
        {
            Assert.IsTrue(regelwerk.TryGetProperty(wert, out _), $"{wert} is missing: {roh}");
        }

        foreach (var geheim in new[] { "00 111/2222", "ATU11223344", "AT61", "19043002", "Geheimweg", "Verborgenau", "4999", "00 333/4444", "Privatgasse", "Stillhausen", "example.invalid", "1980" })
        {
            Assert.DoesNotContain(geheim, roh);
        }

        CollectionAssert.AreEqual(new[] { "sieht das Steuerprofil an" }, nachricht.Schritte);
    }

    [TestMethod]
    public async Task Steuerprofil_YearWithoutRuleSet_SaysSo_InsteadOfInventingValues()
    {
        using var betrieb = await NewMandantAsync("Einzelunternehmen");

        var (roh, ergebnis, _) = await RufeAsync(betrieb.Client, betrieb.Path, "steuerprofil_lesen", """{ "jahr": 2010 }""");
        var (_, falsch, _) = await RufeAsync(betrieb.Client, betrieb.Path, "steuerprofil_lesen", """{ "jahr": 1850 }""");

        Assert.IsFalse(ergebnis.TryGetProperty("regelwerk", out _), roh);
        Assert.Contains("kein Regelwerk", ergebnis.GetProperty("regelwerkHinweis").GetString()!);
        Assert.Contains("kein Steuerprofil", ergebnis.GetProperty("hinweis").GetString()!);
        Assert.IsTrue(falsch.TryGetProperty("fehler", out _));
    }

    [TestMethod]
    public async Task Pruefhinweise_ShowTheDuplicateWithItsBuchungen_RecordNoRun_AndCallNoModel()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var zweite = await SaveAsync(work.Client, HttpMethod.Post, $"{work.Path}/buchungen", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = work.Partner,
            belegnummer = "RE-2026-0262",
            belegdatum = "2026-10-15",
            zahlungsdatum = "2026-10-21",
            zahlungsweg = "Bank",
            trotzdemSpeichern = true,
            positionen = new[] { new { bezeichnung = "Steckverbinder getauscht", kategorieId = work.Instandhaltung, steuerschluessel = "VSt20", netto = 232.00m, umsatzsteuer = 46.40m, brutto = 278.40m } },
        });
        var vorher = await BestandAsync(work.MandantId);

        var (roh, ergebnis, nachricht) = await RufeAsync(work.Client, work.Path, "pruefhinweise_lesen", """{ "jahr": 2026 }""");

        // Every call of the model is counted for its Mandant: the two rounds of the answer itself, and no review by the model.
        var status = await work.Client.GetFromJsonAsync<JsonElement>(work.Assistent);
        Assert.AreEqual(2 * (s_modell.TokensJeAufruf + s_modell.TokensJeAufruf / 4), status.GetProperty("verbrauch").GetProperty("tokens").GetInt32());
        Assert.AreEqual(vorher, await BestandAsync(work.MandantId), "No run and no change outside the thread.");
        Assert.AreEqual(0, vorher.Laeufe);
        var dublette = ergebnis.GetProperty("hinweise").EnumerateArray().First(hinweis => hinweis.GetProperty("regel").GetString() == "DubletteBelegnummer");
        Assert.AreEqual(("Fehler", "Belegnummer doppelt"), (dublette.GetProperty("schwere").GetString(), dublette.GetProperty("titel").GetString()));
        Assert.IsTrue(dublette.GetProperty("vorgaenge").EnumerateArray().All(vorgang => vorgang.TryGetProperty("verweis", out _)), roh);
        Assert.HasCount(2, dublette.GetProperty("vorgaenge").EnumerateArray());
        Assert.IsGreaterThanOrEqualTo(1, ergebnis.GetProperty("anzahl").GetProperty("fehler").GetInt32());
        Assert.AreEqual(0, ergebnis.GetProperty("anzahl").GetProperty("entschieden").GetInt32());
        Assert.AreEqual(("Pruefung", "2026", 2026), (nachricht.Verweise.Single().Art, nachricht.Verweise.Single().Kennung, nachricht.Verweise.Single().Jahr));
        Assert.AreNotEqual(Guid.Empty, zweite.GetProperty("id").GetGuid());

        // The page still records its run, and shows the same hints.
        var lauf = await SaveAsync(work.Client, HttpMethod.Post, $"{work.Path}/pruefung/laeufe", new { jahr = 2026 });
        Assert.AreEqual(ergebnis.GetProperty("anzahl").GetProperty("offen").GetInt32(), lauf.GetProperty("offen").GetArrayLength());
        Assert.AreEqual(JsonValueKind.Null, lauf.GetProperty("vorherigerLauf").ValueKind, "The look of the Assistent was no run.");
        Assert.AreEqual(1, (await BestandAsync(work.MandantId)).Laeufe);
    }

    [TestMethod]
    public async Task Pruefhinweise_UnknownPeriod_IsAnError_AndNoOtherMandantIsRead()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        using var fremd = await NewMandantAsync("Einzelunternehmen");

        var (_, falsch, _) = await RufeAsync(work.Client, work.Path, "pruefhinweise_lesen", """{ "zeitraum": "2026-Q9" }""");
        var (roh, ergebnis, _) = await RufeAsync(fremd.Client, fremd.Path, "pruefhinweise_lesen", """{ "jahr": 2026 }""");

        Assert.IsTrue(falsch.TryGetProperty("fehler", out _));
        Assert.DoesNotContain("RE-2026-0262", roh);
        Assert.DoesNotContain("Elektro Probe", roh);
        Assert.DoesNotContain(work.Buchung.ToString(), roh);
        Assert.AreEqual(0, ergebnis.GetProperty("anzahl").GetProperty("fehler").GetInt32());
    }

    [TestMethod]
    public async Task Veranlagung_ShowsTheAusfuellhilfe_OfTheOpenMandantOnly_AndWritesNothing()
    {
        using var privat = await NewMandantAsync("Privatperson");
        using var andere = await NewMandantAsync("Privatperson");
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            await VeranlagungSamples.AddAsync(books, privat.MandantId);
        }

        var vorher = await BestandAsync(privat.MandantId);
        var (roh, ergebnis, nachricht) = await RufeAsync(privat.Client, privat.Path, "veranlagung_lesen", """{ "jahr": 2025 }""");
        var (fremdRoh, fremd, _) = await RufeAsync(andere.Client, andere.Path, "veranlagung_lesen", """{ "jahr": 2025 }""");

        Assert.AreEqual(vorher, await BestandAsync(privat.MandantId));
        Assert.AreEqual(2, ergebnis.GetProperty("lohnzettel").GetProperty("anzahl").GetInt32());
        foreach (var feld in new[] { "zeilen", "zeilenOhneBetrag", "gruppen", "werbungskosten", "telearbeit", "mobiliar", "pflichtveranlagung", "hinweise", "buchungenOhneZeile", "nichtBezahlt", "eingereicht" })
        {
            Assert.IsTrue(ergebnis.TryGetProperty(feld, out _), $"{feld} is missing: {roh}");
        }

        Assert.AreEqual("2026-03-20", ergebnis.GetProperty("eingereicht").GetProperty("am").GetString());
        Assert.DoesNotContain("Vortrag laut Bescheid", roh, "The free note of the year stays on the page.");
        Assert.AreEqual(("Veranlagung", "2025", 2025), (nachricht.Verweise.Single().Art, nachricht.Verweise.Single().Kennung, nachricht.Verweise.Single().Jahr));
        Assert.AreEqual(0, fremd.GetProperty("lohnzettel").GetProperty("anzahl").GetInt32(), fremdRoh);
        Assert.IsFalse(fremd.TryGetProperty("eingereicht", out _), "The Einreichung of another Mandant does not appear.");
        Assert.IsEmpty(fremd.GetProperty("zeilen").EnumerateArray());
    }

    [TestMethod]
    public async Task Veranlagung_ForABusiness_OrAYearWithoutRules_IsAClearSentence()
    {
        using var betrieb = await NewMandantAsync("Personengemeinschaft");
        using var privat = await NewMandantAsync("Privatperson");

        var (_, ohne, _) = await RufeAsync(betrieb.Client, betrieb.Path, "veranlagung_lesen", """{ "jahr": 2026 }""");
        var (_, alt, _) = await RufeAsync(privat.Client, privat.Path, "veranlagung_lesen", """{ "jahr": 2010 }""");

        Assert.Contains("keine Privatperson", ohne.GetProperty("fehler").GetString()!);
        Assert.Contains("2025", alt.GetProperty("fehler").GetString()!, "It names the years with rules.");
    }

    [TestMethod]
    public async Task Beratung_ForAPrivatpersonWithoutAnything_StillReadsProfileAndPruefung()
    {
        using var privat = await NewMandantAsync("Privatperson");

        var (roh, profil, _) = await RufeAsync(privat.Client, privat.Path, "steuerprofil_lesen", "{}");
        var (_, pruefung, _) = await RufeAsync(privat.Client, privat.Path, "pruefhinweise_lesen", "{}");

        Assert.AreEqual("Privatperson", profil.GetProperty("art").GetString());
        Assert.IsFalse(profil.TryGetProperty("kleinunternehmer", out _), roh);
        Assert.IsFalse(profil.TryGetProperty("beteiligte", out _), roh);
        Assert.IsFalse(pruefung.TryGetProperty("fehler", out _));
    }

    /// <summary>What a tool that only reads leaves as it is: the runs of the Prüfung and the change log apart from the threads.</summary>
    private static async Task<(int Laeufe, int Protokoll)> BestandAsync(Guid mandantId)
    {
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return (
            await books.Set<Prueflauf>().IgnoreQueryFilters().CountAsync(lauf => lauf.MandantId == mandantId),
            await books.Set<AuditEntry>().IgnoreQueryFilters().CountAsync(entry => entry.MandantId == mandantId && !entry.EntityType.StartsWith("Assistent")));
    }
}
