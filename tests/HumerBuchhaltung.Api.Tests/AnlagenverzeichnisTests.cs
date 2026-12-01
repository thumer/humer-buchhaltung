using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The asset register through the API (S1-5). The Wirtschaftsgüter are the fictitious examples of
/// the domain tests (Domain.Tests/Anlagen/Beispiele.cs), so that every amount here is the one the
/// domain asserts, to the cent.
/// </summary>
[TestClass]
public sealed class AnlagenverzeichnisTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record StoredRecord(Guid Id);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    // --- The examples of the domain, as entered on the screen ------------------------------------

    private static WirtschaftsgutInput DachSued(decimal? buchwert = 9_833.31m) => Gut("Dach Süd", 18_437.50m, "2019-04-14", 15, buchwert);

    private static WirtschaftsgutInput Carport(decimal? buchwert = 6_251.71m) => Gut("Carport", 9_871.15m, "2020-11-20", 15, buchwert);

    private static WirtschaftsgutInput Scheune(decimal? buchwert = 8_072.15m) => Gut("Scheune", 12_345.67m, "2021-09-03", 13, buchwert);

    private static WirtschaftsgutInput Speicher(decimal? buchwert = 5_770.55m) => Gut("Speicher", 7_990.00m, "2023-07-01", 9, buchwert);

    private static WirtschaftsgutInput HalleOst(decimal? buchwert = 22_767.32m) => Gut("Halle Ost", 24_613.33m, "2024-10-15", 20, buchwert);

    private static WirtschaftsgutInput Wechselrichter() => Gut("Wechselrichter alt", 1_500.00m, "2010-02-01", 5, 0.00m);

    private static WirtschaftsgutInput Gut(string bezeichnung, decimal kosten, string inbetriebnahme, int jahre, decimal? buchwert = null) =>
        new(
            bezeichnung,
            null,
            null,
            null,
            DateOnly.Parse(inbetriebnahme, System.Globalization.CultureInfo.InvariantCulture),
            kosten,
            jahre,
            null,
            buchwert is { } wert ? new UebernahmeInput(new DateOnly(2025, 12, 31), wert) : null,
            null);

    // --- Helpers ----------------------------------------------------------------------------------

    /// <summary>A new Mandant and a client of a user who may work in it.</summary>
    private static async Task<(HttpClient Client, string Path, Guid MandantId, AppUser User)> NewMandantAsync(string name = "Sonnenstrom Muster", AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return (client, $"/api/mandanten/{mandant.Id}", mandant.Id, user);
        }
    }

    private static async Task<WirtschaftsgutStand> CreateAsync(HttpClient client, string path, WirtschaftsgutInput input)
    {
        using var response = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", input, Json);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WirtschaftsgutStand>(Json))!;
    }

    private static async Task<AnlagenverzeichnisJahr> RegisterAsync(HttpClient client, string path, int jahr)
    {
        using var response = await client.GetAsync($"{path}/wirtschaftsgueter?jahr={jahr}");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AnlagenverzeichnisJahr>(Json))!;
    }

    private static async Task<WirtschaftsgutDetail> DetailAsync(HttpClient client, string path, Guid id, int jahr = 2026)
    {
        using var response = await client.GetAsync($"{path}/wirtschaftsgueter/{id}?jahr={jahr}");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WirtschaftsgutDetail>(Json))!;
    }

    private static Task<HttpResponseMessage> UpdateAsync(HttpClient client, string path, Guid id, int version, WirtschaftsgutInput input) =>
        client.PutAsJsonAsync($"{path}/wirtschaftsgueter/{id}", new VersionedInput<WirtschaftsgutInput>(version, input), Json);

    private static Task<HttpResponseMessage> AbgangAsync(HttpClient client, string path, Guid id, int version, string datum, AbgangArt art = AbgangArt.Verkauf, decimal? erloes = 4_000.00m) =>
        client.PostAsJsonAsync(
            $"{path}/wirtschaftsgueter/{id}/abgang",
            new VersionedInput<AbgangInput>(version, new AbgangInput(DateOnly.Parse(datum, System.Globalization.CultureInfo.InvariantCulture), art, erloes, null)),
            Json);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.AreEqual(status, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    // --- The register of a year -------------------------------------------------------------------

    [TestMethod]
    public async Task Register2026_LinesAndSums_AreTheDomainsToTheCent()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        foreach (var input in new[] { DachSued(), Carport(), Scheune(), Speicher(), HalleOst(), Wechselrichter(), Gut("Zugang 2026", 2_400.00m, "2026-08-05", 8), Gut("Zugang 2027", 3_000.00m, "2027-04-01", 10) })
        {
            await CreateAsync(client, path, input);
        }

        var register = await RegisterAsync(client, path, 2026);

        Assert.AreEqual(new AnlagenverzeichnisSummen(2026, 7, 77_157.65m, 52_695.04m, 2_400.00m, 5_105.37m, 0m, 49_989.67m), register.Summen);
        Assert.IsFalse(register.Abgeschlossen);
        CollectionAssert.AreEqual(
            new[] { "Dach Süd", "Carport", "Scheune", "Speicher", "Halle Ost", "Zugang 2026", "Wechselrichter alt" },
            register.Zeilen.Select(zeile => zeile.Bezeichnung).ToArray(),
            "Still depreciating first, by the day they were put into operation; the fully depreciated one last; the one of 2027 not yet.");
        var speicher = register.Zeilen.Single(zeile => zeile.Bezeichnung == "Speicher");
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 7_990.00m, 5_770.55m, 0m, 887.78m, 0m, 4_882.77m, false), speicher.Zeile);
        Assert.AreEqual(2032, speicher.LetztesJahr, "Half a year in 2023, so one year longer than its nine.");
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 2_400.00m, 0m, 2_400.00m, 150.00m, 0m, 2_250.00m, false), register.Zeilen.Single(zeile => zeile.Bezeichnung == "Zugang 2026").Zeile);
        Assert.AreEqual(AnlageVerlauf.Abgeschrieben, register.Zeilen[^1].Zeile.Verlauf);
        Assert.IsTrue(register.Zeilen.All(zeile => !zeile.Abweichung), "Every book value was taken over as calculated.");
        Assert.IsEmpty(register.EndetBald);
    }

    [TestMethod]
    public async Task Register_NamesWhatEndsThisYearOrNext()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gateway = await CreateAsync(client, path, Gut("Monitoring-Gateway", 1_140.00m, "2022-03-10", 5, 228.00m));
        await CreateAsync(client, path, Speicher());

        var register2025 = await RegisterAsync(client, path, 2025);
        var register2026 = await RegisterAsync(client, path, 2026);

        CollectionAssert.AreEqual(new[] { new EndetBaldEintrag(gateway.Id, "Monitoring-Gateway", 2026) }, register2025.EndetBald.ToArray());
        CollectionAssert.AreEqual(new[] { new EndetBaldEintrag(gateway.Id, "Monitoring-Gateway", 2026) }, register2026.EndetBald.ToArray());
        Assert.AreEqual(AnlageVerlauf.EndetImJahr, register2026.Zeilen.Single(zeile => zeile.Id == gateway.Id).Zeile.Verlauf);
        Assert.IsTrue(register2025.Zeilen.Single(zeile => zeile.Id == gateway.Id).Zeile.Rekonstruiert, "2025 lies before the takeover and is calculated for display.");
    }

    [TestMethod]
    public async Task Register_YearWithoutRuleSet_IsAClearError_AndTheYearMustBeGiven()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher());

        var ohne = HumerBuchhaltung.Domain.Regelwerk.Regelwerke.ErstesJahrOhne;
        using var ohneRegelwerk = await client.GetAsync($"{path}/wirtschaftsgueter?jahr={ohne}");
        using var planOhneRegelwerk = await client.GetAsync($"{path}/wirtschaftsgueter/{gut.Id}?jahr={ohne}");
        using var ohneJahr = await client.GetAsync($"{path}/wirtschaftsgueter");
        using var unsinnig = await client.GetAsync($"{path}/wirtschaftsgueter?jahr=1999");

        var problem = await ProblemAsync(ohneRegelwerk, HttpStatusCode.UnprocessableEntity);
        Assert.AreEqual("Kein Regelwerk", problem.Title);
        Assert.Contains($"{ohne}", problem.Detail!);
        Assert.AreEqual("Kein Regelwerk", (await ProblemAsync(planOhneRegelwerk, HttpStatusCode.UnprocessableEntity)).Title);
        Assert.Contains("zwischen 2000 und 2100", (await ErrorsAsync(ohneJahr))["jahr"][0]);
        Assert.IsTrue((await ErrorsAsync(unsinnig)).ContainsKey("jahr"));
    }

    // --- One Wirtschaftsgut and its plan ---------------------------------------------------------

    [TestMethod]
    public async Task Plan_TakenOverWithDeviatingBookValue_ShowsTheFinding_AndGoesOnFromTheGivenValue()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher(5_770.57m));

        var detail = await DetailAsync(client, path, gut.Id);
        var register = await RegisterAsync(client, path, 2026);

        var plan = detail.Plan;
        Assert.AreEqual(new Buchwertabweichung(2025, 5_770.55m, 5_770.57m), plan.Abweichung);
        Assert.IsTrue(register.Zeilen.Single().Abweichung);
        Assert.AreEqual(887.78m, plan.Jahresbetrag);
        Assert.IsTrue(plan.HalbeAbschreibungImErstenJahr);
        Assert.AreEqual(2023, plan.ErstesJahr);
        Assert.AreEqual(2032, plan.LetztesJahr);
        CollectionAssert.AreEqual(new[] { 2023, 2024, 2025 }, plan.Jahre.Where(jahr => jahr.Rekonstruiert).Select(jahr => jahr.Jahr).ToArray());
        CollectionAssert.AreEqual(
            new[]
            {
                (2026, 887.78m, 3_107.21m, 4_882.79m),
                (2027, 887.78m, 3_994.99m, 3_995.01m),
                (2028, 887.78m, 4_882.77m, 3_107.23m),
                (2029, 887.78m, 5_770.55m, 2_219.45m),
                (2030, 887.78m, 6_658.33m, 1_331.67m),
                (2031, 887.78m, 7_546.11m, 443.89m),
                (2032, 443.89m, 7_990.00m, 0.00m),
            },
            plan.Jahre.Where(jahr => jahr.Jahr > 2025).Select(jahr => (jahr.Jahr, jahr.Abschreibung, jahr.Kumuliert, jahr.BuchwertEnde)).ToArray());
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 7_990.00m, 5_770.57m, 0m, 887.78m, 0m, 4_882.79m, false), plan.Zeile);
        Assert.AreEqual(new UebernahmeInput(new DateOnly(2025, 12, 31), 5_770.57m), detail.Stand.Data.Uebernahme);
    }

    [TestMethod]
    public async Task Plan_NamesPlantSupplierAndBuchung_OfTheOpenMandant()
    {
        var (client, path, mandantId, _) = await NewMandantAsync();
        using var _ = client;
        var stammdaten = await InMandantAsync(mandantId, context => BuchhaltungSamples.AddStammdatenAsync(context, mandantId));
        var buchungId = await InMandantAsync(mandantId, async context =>
        {
            var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, BuchhaltungSamples.Wartung(stammdaten, "RE-2026-0815"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            return buchung.Id;
        });

        var gut = await CreateAsync(client, path, Gut("Wechselrichter neu", 2_890.00m, "2026-08-18", 10) with
        {
            TechnischeAnlageId = stammdaten.Anlage.Id,
            LieferantId = stammdaten.Partner.Id,
            BuchungId = buchungId,
            Anschaffungsdatum = new DateOnly(2026, 8, 11),
        });
        var detail = await DetailAsync(client, path, gut.Id);

        Assert.AreEqual(new Verweis(stammdaten.Anlage.Id, "Tracker Musterwiese, Musterwiese"), detail.TechnischeAnlage);
        Assert.AreEqual(new Verweis(stammdaten.Partner.Id, "Sonnendach Muster GmbH"), detail.Lieferant);
        Assert.AreEqual(new BuchungVerweis(buchungId, "RE-2026-0815", new DateOnly(2026, 8, 14)), detail.Buchung);
        Assert.AreEqual("Sonnendach Muster GmbH", (await RegisterAsync(client, path, 2026)).Zeilen.Single().Lieferant);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 2_890.00m, 0m, 2_890.00m, 144.50m, 0m, 2_745.50m, false), detail.Plan.Zeile);
    }

    // --- Entering and checking -------------------------------------------------------------------

    [TestMethod]
    public async Task Create_InvalidInput_IsAnsweredWithGermanSentencesPerField_AndNothingIsStored()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;

        using var leer = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", new WirtschaftsgutInput(" ", null, null, null, null, 0m, 101, null, null, null), Json);
        using var stichtag = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", Speicher() with { Uebernahme = new UebernahmeInput(new DateOnly(2025, 6, 30), 5_770.55m) }, Json);
        using var zuHoch = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", Speicher(7_990.01m), Json);
        using var vorInbetriebnahme = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", HalleOst() with { Uebernahme = new UebernahmeInput(new DateOnly(2023, 12, 31), 24_613.33m) }, Json);
        using var ohneBuchwert = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", Speicher() with { Uebernahme = new UebernahmeInput(new DateOnly(2025, 12, 31), null) }, Json);
        using var gekauftNachher = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", Speicher() with { Anschaffungsdatum = new DateOnly(2023, 7, 2) }, Json);
        var register = await RegisterAsync(client, path, 2026);

        var errors = await ErrorsAsync(leer);
        Assert.AreEqual("Bitte ausfüllen.", errors["bezeichnung"][0]);
        Assert.AreEqual("Bitte ausfüllen.", errors["inbetriebnahme"][0]);
        Assert.AreEqual("Bitte die Anschaffungskosten netto angeben, mehr als 0 €.", errors["anschaffungskosten"][0]);
        Assert.AreEqual("Die Nutzungsdauer liegt zwischen 1 und 100 Jahren.", errors["nutzungsdauerJahre"][0]);
        Assert.Contains("31.12.", (await ErrorsAsync(stichtag))["uebernahme.stichtag"][0]);
        Assert.AreEqual("Der Buchwert liegt zwischen 0 € und den Anschaffungskosten.", (await ErrorsAsync(zuHoch))["uebernahme.buchwert"][0]);
        Assert.AreEqual("Am Stichtag muss das Wirtschaftsgut schon in Betrieb gewesen sein.", (await ErrorsAsync(vorInbetriebnahme))["uebernahme.stichtag"][0]);
        CollectionAssert.AreEqual(new[] { "Bitte ausfüllen." }, (await ErrorsAsync(ohneBuchwert))["uebernahme.buchwert"]);
        Assert.Contains("nach der Inbetriebnahme", (await ErrorsAsync(gekauftNachher))["anschaffungsdatum"][0]);
        Assert.IsEmpty(register.Zeilen, "Nothing invalid was stored.");
    }

    [TestMethod]
    public async Task Create_ReferenceIntoAnotherMandant_IsRefused_EvenForAUserOfBoth()
    {
        var (client, firstPath, _, user) = await NewMandantAsync("Erster Mandant");
        using var both = client;
        var (otherClient, secondPath, secondId, _) = await NewMandantAsync("Zweiter Mandant", alsoFor: user);
        using var other = otherClient;
        var fremd = await InMandantAsync(secondId, context => BuchhaltungSamples.AddStammdatenAsync(context, secondId));

        using var response = await both.PostAsJsonAsync(
            $"{firstPath}/wirtschaftsgueter",
            Speicher() with { TechnischeAnlageId = fremd.Anlage.Id, LieferantId = fremd.Partner.Id },
            Json);

        var errors = await ErrorsAsync(response);
        Assert.Contains("existiert in diesem Mandanten nicht", errors["technischeAnlageId"][0]);
        Assert.IsTrue(errors.ContainsKey("lieferantId"));
        Assert.IsNotNull(secondPath);
    }

    // --- Changing, with the version --------------------------------------------------------------

    [TestMethod]
    public async Task Update_BasedOnTheCurrentVersion_IsSaved_AnOlderOneIsRefused()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher());

        using var first = await UpdateAsync(client, path, gut.Id, gut.Version, Speicher() with { Bezeichnung = "Speicher Keller" });
        using var stale = await UpdateAsync(client, path, gut.Id, gut.Version, Speicher() with { Bezeichnung = "Speicher Garage" });
        using var withoutVersion = await client.PutAsJsonAsync($"{path}/wirtschaftsgueter/{gut.Id}", new { data = Speicher() }, Json);
        using var unknown = await UpdateAsync(client, path, Guid.NewGuid(), 0, Speicher());

        var saved = await ReadAsync<WirtschaftsgutStand>(first);
        Assert.AreEqual("Speicher Keller", saved.Data.Bezeichnung);
        Assert.AreEqual(gut.Version + 1, saved.Version);
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(stale, HttpStatusCode.Conflict)).Title);
        Assert.IsTrue((await ErrorsAsync(withoutVersion)).ContainsKey("version"));
        Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.AreEqual("Speicher Keller", (await DetailAsync(client, path, gut.Id)).Stand.Data.Bezeichnung);
    }

    [TestMethod]
    public async Task Update_AnotherUsefulLife_ChangesThePlan()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Gut("Carport", 9_871.15m, "2020-11-20", 15));

        var changed = await ReadAsync<WirtschaftsgutStand>(await UpdateAsync(client, path, gut.Id, gut.Version, Gut("Carport", 9_871.15m, "2020-11-20", 10)));
        var plan = (await DetailAsync(client, path, changed.Id)).Plan;

        Assert.AreEqual(987.12m, plan.Jahresbetrag);
        Assert.AreEqual(2030, plan.LetztesJahr);
        Assert.AreEqual(9_871.15m, plan.SummeAbschreibung, "The plan adds up to the cost.");
    }

    // --- Abgang ----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Abgang_RecordedAndTakenBack_TheRegisterFollows()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher());

        var verkauft = await ReadAsync<WirtschaftsgutStand>(await AbgangAsync(client, path, gut.Id, gut.Version, "2026-09-20"));
        var registerVerkauft = await RegisterAsync(client, path, 2026);
        var planVerkauft = (await DetailAsync(client, path, gut.Id)).Plan;
        using var zweimal = await AbgangAsync(client, path, gut.Id, verkauft.Version, "2026-10-01");
        using var veraltet = await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}/abgang?version={gut.Version}");
        var zurueck = await ReadAsync<WirtschaftsgutStand>(await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}/abgang?version={verkauft.Version}"));
        using var nochmalZurueck = await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}/abgang?version={zurueck.Version}");
        var registerZurueck = await RegisterAsync(client, path, 2026);

        Assert.AreEqual(new AbgangInput(new DateOnly(2026, 9, 20), AbgangArt.Verkauf, 4_000.00m, null), verkauft.Abgang);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.ScheidetAus, 7_990.00m, 5_770.55m, 0m, 887.78m, 4_882.77m, 0m, false), registerVerkauft.Zeilen.Single().Zeile);
        Assert.AreEqual(4_882.77m, registerVerkauft.Summen.Abgang);
        Assert.AreEqual(new AbgangErgebnis(new DateOnly(2026, 9, 20), 887.78m, 4_882.77m), planVerkauft.Abgang);
        Assert.IsTrue(planVerkauft.EndetDurchAbgang);
        Assert.AreEqual(2026, planVerkauft.LetztesJahr);
        Assert.AreEqual("Schon ausgeschieden", (await ProblemAsync(zweimal, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual("Inzwischen geändert", (await ProblemAsync(veraltet, HttpStatusCode.Conflict)).Title);
        Assert.IsNull(zurueck.Abgang);
        Assert.AreEqual("Kein Abgang", (await ProblemAsync(nochmalZurueck, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 7_990.00m, 5_770.55m, 0m, 887.78m, 0m, 4_882.77m, false), registerZurueck.Zeilen.Single().Zeile);
    }

    [TestMethod]
    public async Task Abgang_InTheFirstHalfOfTheYear_HalfTheYearlyAmount()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher());

        await ReadAsync<WirtschaftsgutStand>(await AbgangAsync(client, path, gut.Id, gut.Version, "2026-03-15", AbgangArt.Ausscheiden, null));
        var zeile = (await RegisterAsync(client, path, 2026)).Zeilen.Single().Zeile;

        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.ScheidetAus, 7_990.00m, 5_770.55m, 0m, 443.89m, 5_326.66m, 0m, false), zeile);
    }

    [TestMethod]
    public async Task Abgang_OnOrBeforeTheTakeover_OrInvalid_IsRefusedPerField()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher());

        using var amStichtag = await AbgangAsync(client, path, gut.Id, gut.Version, "2025-12-31");
        using var negativ = await AbgangAsync(client, path, gut.Id, gut.Version, "2026-05-01", erloes: -1m);
        using var ohneArt = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter/{gut.Id}/abgang", new { version = gut.Version, data = new { datum = "2026-05-01" } });

        Assert.AreEqual("Ein Abgang liegt nach der Inbetriebnahme und nach dem Stichtag einer Übernahme.", (await ErrorsAsync(amStichtag))["datum"][0]);
        Assert.Contains("nicht negativ", (await ErrorsAsync(negativ))["erloes"][0]);
        Assert.AreEqual("Bitte ausfüllen.", (await ErrorsAsync(ohneArt))["art"][0]);
        Assert.IsNull((await DetailAsync(client, path, gut.Id)).Stand.Abgang);
    }

    [TestMethod]
    public async Task Update_ThatWouldPutTheAbgangBeforeOperation_SaysToTakeItBackFirst()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Gut("Zugang 2026", 2_400.00m, "2026-02-05", 8));
        var verkauft = await ReadAsync<WirtschaftsgutStand>(await AbgangAsync(client, path, gut.Id, gut.Version, "2026-05-31"));

        using var response = await UpdateAsync(client, path, gut.Id, verkauft.Version, Gut("Zugang 2026", 2_400.00m, "2026-06-05", 8));

        Assert.Contains("zuerst den Abgang zurücknehmen", (await ErrorsAsync(response))["abgang"][0]);
    }

    // --- Deleting --------------------------------------------------------------------------------

    [TestMethod]
    public async Task Delete_GivesBackWhatWasDeleted_SoItCanBeEnteredAgain()
    {
        var (client, path, _, _) = await NewMandantAsync();
        using var _ = client;
        var gut = await CreateAsync(client, path, Speicher(5_770.57m));

        using var stale = await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}?version={gut.Version + 1}");
        var deleted = await ReadAsync<WirtschaftsgutStand>(await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}?version={gut.Version}"));
        using var gone = await client.GetAsync($"{path}/wirtschaftsgueter/{gut.Id}?jahr=2026");
        var again = await CreateAsync(client, path, deleted.Data);

        Assert.AreEqual(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.AreEqual(gut.Data, deleted.Data);
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.AreEqual(new Buchwertabweichung(2025, 5_770.55m, 5_770.57m), (await DetailAsync(client, path, again.Id)).Plan.Abweichung);
    }

    // --- Closed years ----------------------------------------------------------------------------

    [TestMethod]
    public async Task ClosedYear_ChangesThatAlterItsRegister_AreRefused_OthersPass()
    {
        var (client, path, mandantId, _) = await NewMandantAsync();
        using var _ = client;
        var speicher = await CreateAsync(client, path, Speicher());
        await FestschreibenAsync(mandantId, new DateOnly(2026, 8, 20));

        using var nutzungsdauer = await UpdateAsync(client, path, speicher.Id, speicher.Version, Speicher() with { NutzungsdauerJahre = 10 });
        var umbenannt = await ReadAsync<WirtschaftsgutStand>(await UpdateAsync(client, path, speicher.Id, speicher.Version, Speicher() with { Bezeichnung = "Speicher Keller" }));
        using var abgang2026 = await AbgangAsync(client, path, speicher.Id, umbenannt.Version, "2026-09-20");
        using var loeschen = await client.DeleteAsync($"{path}/wirtschaftsgueter/{speicher.Id}?version={umbenannt.Version}");
        using var neu2026 = await client.PostAsJsonAsync($"{path}/wirtschaftsgueter", Gut("Zugang 2026", 2_400.00m, "2026-08-05", 8), Json);
        await CreateAsync(client, path, Gut("Zugang 2027", 3_000.00m, "2027-04-01", 10));
        var register = await RegisterAsync(client, path, 2026);
        var register2025 = await RegisterAsync(client, path, 2025);

        var problem = await ProblemAsync(nutzungsdauer, HttpStatusCode.Conflict);
        Assert.AreEqual("Jahr abgeschlossen", problem.Title);
        Assert.Contains("Anlagenverzeichnis 2026", problem.Detail!);
        Assert.AreEqual("Speicher Keller", umbenannt.Data.Bezeichnung, "The name is not on the figures of the sheet.");
        Assert.AreEqual("Jahr abgeschlossen", (await ProblemAsync(abgang2026, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual("Jahr abgeschlossen", (await ProblemAsync(loeschen, HttpStatusCode.Conflict)).Title);
        Assert.AreEqual("Jahr abgeschlossen", (await ProblemAsync(neu2026, HttpStatusCode.Conflict)).Title);
        Assert.IsTrue(register.Abgeschlossen);
        Assert.IsFalse(register2025.Abgeschlossen);
        CollectionAssert.AreEqual(new[] { "Speicher Keller" }, register.Zeilen.Select(zeile => zeile.Bezeichnung).ToArray());
    }

    [TestMethod]
    public async Task ClosedYear_AbgangInALaterYear_IsAllowed()
    {
        var (client, path, mandantId, _) = await NewMandantAsync();
        using var _ = client;
        var speicher = await CreateAsync(client, path, Speicher());
        await FestschreibenAsync(mandantId, new DateOnly(2025, 6, 30));

        using var abgang2026 = await AbgangAsync(client, path, speicher.Id, speicher.Version, "2026-09-20");
        using var nutzungsdauer = await UpdateAsync(client, path, speicher.Id, speicher.Version + 1, Speicher() with { NutzungsdauerJahre = 10 });

        Assert.AreEqual(HttpStatusCode.OK, abgang2026.StatusCode);
        Assert.Contains("2025", (await ProblemAsync(nutzungsdauer, HttpStatusCode.Conflict)).Detail!);
    }

    /// <summary>
    /// The year of <paramref name="zahlungsdatum"/> closed (S1-14), with a Buchung paid that day festgeschrieben in it. A
    /// festgeschriebene Buchung alone closes nothing any more; the record of the closing does.
    /// </summary>
    private static async Task FestschreibenAsync(Guid mandantId, DateOnly zahlungsdatum)
    {
        var stammdaten = await InMandantAsync(mandantId, context => BuchhaltungSamples.AddStammdatenAsync(context, mandantId));
        await InMandantAsync(mandantId, async context =>
        {
            var data = BuchhaltungSamples.Wartung(stammdaten) with { Belegdatum = zahlungsdatum.AddDays(-6), Leistungsdatum = zahlungsdatum.AddDays(-10), Zahlungsdatum = zahlungsdatum };
            var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, data, Herkunft.Manuell, BuchhaltungSamples.ByTester);
            buchung.Festschreiben();
            context.Add(buchung);
            await context.SaveChangesAsync();
            return true;
        });
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, mandantId, zahlungsdatum.Year);
    }

    // --- Who may ---------------------------------------------------------------------------------

    [TestMethod]
    public async Task OtherMandant_CanNeitherSeeChangeNorDelete_AndAdministratorsWithoutAccessSeeNothing()
    {
        var (client, firstPath, _, user) = await NewMandantAsync("Mandant mit Anlagen");
        using var both = client;
        var (otherClient, secondPath, _, _) = await NewMandantAsync("Mandant ohne Anlagen", alsoFor: user);
        using var other = otherClient;
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var (strangerClient, _) = await s_factory.SignInNewUserAsync();
        using var stranger = strangerClient;
        var gut = await CreateAsync(both, firstPath, Speicher());

        // The user may work in both Mandanten, but each address shows its own Mandant only.
        var listedInSecond = await RegisterAsync(both, secondPath, 2026);
        using var detailInSecond = await both.GetAsync($"{secondPath}/wirtschaftsgueter/{gut.Id}?jahr=2026");
        using var updateInSecond = await UpdateAsync(both, secondPath, gut.Id, gut.Version, Speicher() with { Bezeichnung = "Übernommen" });
        using var abgangInSecond = await AbgangAsync(both, secondPath, gut.Id, gut.Version, "2026-09-20");
        using var revokeInSecond = await both.DeleteAsync($"{secondPath}/wirtschaftsgueter/{gut.Id}/abgang?version={gut.Version}");
        using var deleteInSecond = await both.DeleteAsync($"{secondPath}/wirtschaftsgueter/{gut.Id}?version={gut.Version}");

        Assert.IsEmpty(listedInSecond.Zeilen);
        foreach (var response in new[] { detailInSecond, updateInSecond, abgangInSecond, revokeInSecond, deleteInSecond })
        {
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage?.RequestUri?.ToString());
        }

        foreach (var (caller, name) in new[] { (stranger, "user without access"), (admin, "administrator without access") })
        {
            using var list = await caller.GetAsync($"{firstPath}/wirtschaftsgueter?jahr=2026");
            using var detail = await caller.GetAsync($"{firstPath}/wirtschaftsgueter/{gut.Id}?jahr=2026");
            using var create = await caller.PostAsJsonAsync($"{firstPath}/wirtschaftsgueter", Speicher(), Json);
            using var update = await UpdateAsync(caller, firstPath, gut.Id, gut.Version, Speicher() with { Bezeichnung = "Übernommen" });
            using var abgang = await AbgangAsync(caller, firstPath, gut.Id, gut.Version, "2026-09-20");
            using var delete = await caller.DeleteAsync($"{firstPath}/wirtschaftsgueter/{gut.Id}?version={gut.Version}");
            foreach (var response in new[] { list, detail, create, update, abgang, delete })
            {
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, $"{name}: {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}");
            }
        }

        var unchanged = await DetailAsync(both, firstPath, gut.Id);
        Assert.AreEqual("Speicher", unchanged.Stand.Data.Bezeichnung);
        Assert.AreEqual(gut.Version, unchanged.Stand.Version);
        Assert.IsNull(unchanged.Stand.Abgang);
    }

    [TestMethod]
    public async Task WithoutCompleteSession_NothingIsServed()
    {
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        var passwordOnlyUser = await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Mandant für halbe Anmeldung", type = "Personengemeinschaft" });
        var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
        using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { passwordOnlyUser.Id } });
        using var anonymous = s_factory.CreateWebClient();
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);
        var path = $"/api/mandanten/{mandant.Id}/wirtschaftsgueter";

        foreach (var client in new[] { anonymous, passwordOnly })
        {
            using var list = await client.GetAsync($"{path}?jahr=2026");
            using var post = await client.PostAsJsonAsync(path, Speicher(), Json);
            using var abgang = await AbgangAsync(client, $"/api/mandanten/{mandant.Id}", Guid.NewGuid(), 0, "2026-09-20");
            var expected = client == anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;

            Assert.AreEqual(expected, list.StatusCode);
            Assert.AreEqual(expected, post.StatusCode);
            Assert.AreEqual(expected, abgang.StatusCode);
        }
    }

    // --- Change log ------------------------------------------------------------------------------

    [TestMethod]
    public async Task ChangeLog_RecordsEveryChange_WithNamesInsteadOfIds()
    {
        var (client, path, mandantId, _) = await NewMandantAsync();
        using var _ = client;
        var stammdaten = await InMandantAsync(mandantId, context => BuchhaltungSamples.AddStammdatenAsync(context, mandantId));
        var gut = await CreateAsync(client, path, Speicher() with { TechnischeAnlageId = stammdaten.Anlage.Id });
        var changed = await ReadAsync<WirtschaftsgutStand>(await UpdateAsync(client, path, gut.Id, gut.Version, Speicher() with { TechnischeAnlageId = stammdaten.Anlage.Id, Bezeichnung = "Speicher Keller" }));
        var verkauft = await ReadAsync<WirtschaftsgutStand>(await AbgangAsync(client, path, gut.Id, changed.Version, "2026-09-20"));
        await ReadAsync<WirtschaftsgutStand>(await client.DeleteAsync($"{path}/wirtschaftsgueter/{gut.Id}?version={verkauft.Version}"));

        var log = (await client.GetFromJsonAsync<AuditPageBody>($"{path}/audit"))!.Entries.Where(entry => entry.EntityType == "Wirtschaftsgut").ToList();

        CollectionAssert.AreEqual(new[] { "Deleted", "Changed", "Changed", "Created" }, log.Select(entry => entry.Action).ToArray());
        var created = log[^1];
        CollectionAssert.Contains(created.Changes, new ChangeRow("TechnischeAnlage", null, "Tracker Musterwiese"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("UebernahmeBuchwert", null, "5770.55"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("UebernahmeAfaBisher", null, "2219.45"));
        CollectionAssert.AreEqual(new[] { new ChangeRow("Bezeichnung", "Speicher", "Speicher Keller") }, log[2].Changes);
        CollectionAssert.Contains(log[1].Changes, new ChangeRow("AbgangDatum", null, "2026-09-20"));
        CollectionAssert.Contains(log[1].Changes, new ChangeRow("AbgangErloes", null, "4000.00"));
        Assert.AreEqual("Speicher Keller", log[0].EntityLabel);
    }

    // --- Demo mode -------------------------------------------------------------------------------

    [TestMethod]
    public async Task DemoMode_SonnenstromHasTheRegisterOfThePrototype_OnceOnly()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandanten = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var path = $"/api/mandanten/{mandanten!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR").Id}";

        var register = await RegisterAsync(demo, path, 2026);
        var dach = register.Zeilen.Single(zeile => zeile.Bezeichnung.StartsWith("PV-Anlage Dach", StringComparison.Ordinal));
        var dachPlan = (await DetailAsync(demo, path, dach.Id)).Plan;
        var tracker = await DetailAsync(demo, path, register.Zeilen.Single(zeile => zeile.Bezeichnung.StartsWith("PV-Tracker", StringComparison.Ordinal)).Id);

        Assert.HasCount(6, register.Zeilen);
        Assert.AreEqual(AnlageVerlauf.Abgeschrieben, register.Zeilen.Single(zeile => zeile.Bezeichnung.StartsWith("Trackersteuerung", StringComparison.Ordinal)).Zeile.Verlauf);
        CollectionAssert.AreEqual(new[] { "Monitoring-Gateway" }, register.EndetBald.Select(entry => entry.Bezeichnung).ToArray());
        Assert.AreEqual(2_890.00m, register.Summen.Zugang, "The inverter bought in 2026.");
        Assert.AreEqual(new Buchwertabweichung(2025, 11_460.75m, 11_151.00m), dachPlan.Abweichung, "The old sheet gave 2024 a full year.");
        Assert.IsTrue(dach.Abweichung);
        Assert.AreEqual(new AnlagenverzeichnisZeile(2026, AnlageVerlauf.Laufend, 64_800.00m, 22_680.00m, 0m, 3_240.00m, 0m, 19_440.00m, false), tracker.Plan.Zeile);
        Assert.AreEqual("PV Tracker, Musterwiese", tracker.TechnischeAnlage?.Bezeichnung);
        Assert.IsNull(tracker.Buchung, "The demo's Buchungen are seeded elsewhere and not referred to.");

        // A second start leaves the register as it is, also after a Wirtschaftsgut was deleted.
        var gateway = register.Zeilen.Single(zeile => zeile.Bezeichnung == "Monitoring-Gateway");
        var stand = (await DetailAsync(demo, path, gateway.Id)).Stand;
        await ReadAsync<WirtschaftsgutStand>(await demo.DeleteAsync($"{path}/wirtschaftsgueter/{gateway.Id}?version={stand.Version}"));
        await DemoAnlagenSeederRunAsync(factory);
        Assert.HasCount(5, (await RegisterAsync(demo, path, 2026)).Zeilen);
    }

    private static async Task DemoAnlagenSeederRunAsync(ApiFactory factory)
    {
        var seeder = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Single(service => service.GetType().Name == "DemoDataSeeder");
        await seeder.StartAsync(CancellationToken.None);
    }

    /// <summary>Runs <paramref name="work"/> as a request would: in its own scope, with exactly one Mandant open.</summary>
    private static async Task<T> InMandantAsync<T>(Guid mandantId, Func<AppDbContext, Task<T>> work)
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
