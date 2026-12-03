using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Ausfüllhilfe of the Arbeitnehmerveranlagung through the API: what counts from Buchungen, Lohnzettel and work equipment,
/// the settings of a year, the Einreichung and its corrections, the standard Kategorien, the PDF, the start page, and every
/// forbidden access. Today stands still on 3 December 2026. All values fictitious.
/// </summary>
[TestClass]
public sealed class VeranlagungTests
{
    internal static readonly DateTimeOffset Heute = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    /// <summary>A private Mandant with its standard Kategorien, a supplier, and a client of a person who may work in it.</summary>
    private sealed record Privat(HttpClient Client, AppUser User, Guid MandantId, string Path, Dictionary<string, Guid> Kategorien, Guid Partner) : IDisposable
    {
        public string Veranlagung => $"{Path}/veranlagung";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = Factory(Heute);
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static ApiFactory Factory(DateTimeOffset heute) =>
        new()
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new EigenverbrauchTests.FixedTime(heute));
            },
        };

    private static async Task<Privat> NewPrivatAsync(string name = "Anna Probe privat", ApiFactory? factory = null, bool standardkategorien = true)
    {
        factory ??= s_factory;
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Privatperson" });
            var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            var path = $"/api/mandanten/{mandantId}";
            var kategorien = new Dictionary<string, Guid>();
            if (standardkategorien)
            {
                using var standard = await client.PostAsync($"{path}/veranlagung/standardkategorien", null);
                Assert.AreEqual(HttpStatusCode.OK, standard.StatusCode, await standard.Content.ReadAsStringAsync());
                foreach (var kategorie in (await standard.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("angelegt").EnumerateArray())
                {
                    kategorien[kategorie.GetProperty("name").GetString()!] = kategorie.GetProperty("id").GetGuid();
                }
            }

            using var partner = await client.PostAsJsonAsync($"{path}/geschaeftspartner", new { name = "Händler Probe", isSupplier = true, isCustomer = true });
            Assert.AreEqual(HttpStatusCode.OK, partner.StatusCode, await partner.Content.ReadAsStringAsync());
            var partnerId = (await partner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            return new Privat(client, user, mandantId, path, kategorien, partnerId);
        }
    }

    /// <summary>A paid Ausgabe with one position, without Umsatzsteuer.</summary>
    private static Task<Guid> AusgabeAsync(Privat privat, string kategorie, string tag, decimal brutto, decimal? privatanteil = null, string? text = null, Guid[]? belege = null) =>
        BuchungAsync(privat, "Ausgabe", kategorie, tag, brutto, "VSt0", privatanteil, text, belege);

    /// <summary>A paid Einnahme with one position; 20 % with 0,00 € Umsatzsteuer, since a private person has no key of its own.</summary>
    private static Task<Guid> EinnahmeAsync(Privat privat, string kategorie, string tag, decimal brutto, string? text = null) =>
        BuchungAsync(privat, "Einnahme", kategorie, tag, brutto, "USt20", null, text, null);

    private static async Task<Guid> BuchungAsync(Privat privat, string art, string kategorie, string tag, decimal brutto, string schluessel, decimal? privatanteil, string? text, Guid[]? belege)
    {
        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/buchungen", new
        {
            art,
            geschaeftspartnerId = privat.Partner,
            belegnummer = $"P-{Guid.NewGuid():N}"[..14],
            belegdatum = tag,
            zahlungsdatum = tag,
            zahlungsweg = "Bank",
            positionen = new[]
            {
                new { bezeichnung = text, kategorieId = privat.Kategorien[kategorie], steuerschluessel = schluessel, netto = brutto, umsatzsteuer = 0m, brutto, privatanteilProzent = privatanteil },
            },
            belegIds = belege,
        });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task LohnzettelAsync(Privat privat, int jahr, int? tage = null)
    {
        var eingabe = LohnzettelTests.Arbeitgeber(jahr);
        if (tage is { } days)
        {
            eingabe["homeofficeTage"] = days;
            eingabe["homeofficePauschaleArbeitgeber"] = days * 3m;
        }

        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/lohnzettel", eingabe);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> WirtschaftsgutAsync(Privat privat, Guid? buchungId, decimal privatanteil, string zeile)
    {
        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung = "Notebook Probe",
            anschaffungsdatum = "2025-09-08",
            inbetriebnahme = "2025-09-08",
            anschaffungskosten = 1_349.00m,
            nutzungsdauerJahre = 3,
            buchungId,
            privatanteilProzent = privatanteil,
            veranlagungZeile = zeile,
        });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetAsync(Privat privat, int jahr)
    {
        using var response = await privat.Client.GetAsync($"{privat.Veranlagung}?jahr={jahr}");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement? Zeile(JsonElement view, string code) =>
        view.GetProperty("zeilen").EnumerateArray().Where(zeile => zeile.GetProperty("code").GetString() == code).Select(zeile => (JsonElement?)zeile).SingleOrDefault();

    private static JsonElement ZeileOf(JsonElement view, string code) => Zeile(view, code) ?? throw new AssertFailedException($"No line {code}.");

    private static decimal Dec(JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    private static string[] Hinweise(JsonElement view) =>
        [.. view.GetProperty("hinweise").EnumerateArray().Select(hinweis => hinweis.GetProperty("code").GetString()!)];

    private static JsonElement[] Schritte(JsonElement zeile, string art) =>
        [.. zeile.GetProperty("herleitung").EnumerateArray().Where(schritt => schritt.GetProperty("art").GetString() == art)];

    private static async Task<HttpResponseMessage> EinreichenAsync(Privat privat, int jahr, string datum, Guid? berichtigt = null) =>
        await privat.Client.PostAsJsonAsync($"{privat.Veranlagung}/einreichungen", new { jahr, datum, berichtigtEinreichungId = berichtigt });

    private static async Task<JsonElement> EinreichenOkAsync(Privat privat, int jahr, string datum, Guid? berichtigt = null)
    {
        using var response = await EinreichenAsync(privat, jahr, datum, berichtigt);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> ZuruecknehmenAsync(Privat privat, Guid id, string? grund) =>
        privat.Client.PostAsJsonAsync($"{privat.Veranlagung}/einreichungen/{id}/zuruecknahme", new { grund });

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        return new Dictionary<string, string[]>((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors);
    }

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    [TestMethod]
    public async Task Telearbeit2025_ReducesDigitalWorkEquipment_ButTheFullAmountIsEntered()
    {
        // Arrange: 42 days of Telearbeit, paid tax-free in full by the employer; a monitor with 40 % private use and its Beleg.
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025, tage: 42);
        using var upload = await BelegeTests.UploadAsync(privat.Client, privat.Path, TestFiles.Pdf("Bildschirm"), "Bildschirm.pdf");
        var beleg = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg.Id;
        var monitor = await AusgabeAsync(privat, "Digitale Arbeitsmittel", "2025-02-11", 279.00m, privatanteil: 40m, text: "Bildschirm Probe", belege: [beleg]);

        // Act
        var view = await GetAsync(privat, 2025);

        // Assert: 60 % of 279,00 = 167,40, less the 126,00 € Telearbeitspauschale = 41,40; entered without the reduction.
        var zeile = ZeileOf(view, "DigitaleArbeitsmittel");
        Assert.AreEqual("169", zeile.GetProperty("kennzahl").GetString());
        Assert.AreEqual(167.40m, Dec(zeile, "summe"));
        Assert.AreEqual(41.40m, Dec(zeile, "anzusetzen"));
        Assert.AreEqual(167.40m, Dec(zeile, "einzutragen"));
        var position = Schritte(zeile, "Position").Single();
        Assert.AreEqual(279.00m, Dec(position, "ausgangsbetrag"));
        Assert.AreEqual(40m, Dec(position, "privatanteilProzent"));
        Assert.AreEqual(167.40m, Dec(position, "betrag"));
        Assert.AreEqual("2025-02-11", position.GetProperty("datum").GetString());
        Assert.IsTrue(position.GetProperty("mitBeleg").GetBoolean());
        Assert.AreEqual("Buchung", position.GetProperty("referenz").GetProperty("art").GetString());
        Assert.AreEqual(monitor, position.GetProperty("referenz").GetProperty("id").GetGuid());
        Assert.AreEqual("Bildschirm Probe", position.GetProperty("referenz").GetProperty("bezeichnung").GetString());
        var telearbeit = view.GetProperty("telearbeit");
        Assert.AreEqual(42, telearbeit.GetProperty("telearbeitstage").GetInt32());
        Assert.AreEqual(126.00m, Dec(telearbeit, "kuerzungDigitaleArbeitsmittel"));
        Assert.Contains("DigitaleArbeitsmittelGekuerzt", Hinweise(view));
        Assert.DoesNotContain("OhneBeleg", Hinweise(view));
        var lohnzettel = view.GetProperty("lohnzettel");
        Assert.AreEqual(1, lohnzettel.GetProperty("anzahl").GetInt32());
        Assert.AreEqual(28_637.48m, Dec(lohnzettel, "steuerpflichtigeBezuege"));
    }

    [TestMethod]
    public async Task Furniture_AboveTheYearlyMaximum_IsCarriedIntoTheNextYear()
    {
        // Arrange: a chair of 489,00 € in 2025, enough Telearbeitstage in both years.
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025, tage: 42);
        await LohnzettelAsync(privat, 2026, tage: 30);
        await AusgabeAsync(privat, "Ergonomisches Mobiliar", "2025-04-03", 489.00m, text: "Bürostuhl Probe");

        // Act
        var jahr2025 = await GetAsync(privat, 2025);
        var jahr2026 = await GetAsync(privat, 2026);

        // Assert: 300,00 € count in 2025, 189,00 € in 2026; Kennzahl 158 only carries the expenses of the year.
        var mobiliar = jahr2025.GetProperty("mobiliar");
        Assert.IsTrue(mobiliar.GetProperty("voraussetzung").GetBoolean());
        Assert.AreEqual(300.00m, Dec(mobiliar, "anzusetzen"));
        Assert.AreEqual(189.00m, Dec(mobiliar, "vortragInsFolgejahr"));
        Assert.AreEqual("Keiner", mobiliar.GetProperty("vortragQuelle").GetString());
        Assert.AreEqual(489.00m, Dec(ZeileOf(jahr2025, "ErgonomischesMobiliar"), "einzutragen"));
        Assert.AreEqual(300.00m, Dec(ZeileOf(jahr2025, "ErgonomischesMobiliar"), "anzusetzen"));

        var vortrag = jahr2026.GetProperty("mobiliar");
        Assert.AreEqual(189.00m, Dec(vortrag, "vortragAusVorjahren"));
        Assert.AreEqual("AusVorjahr", vortrag.GetProperty("vortragQuelle").GetString());
        Assert.AreEqual(2025, vortrag.GetProperty("vortragAusJahr").GetInt32());
        Assert.IsFalse(vortrag.GetProperty("vortragAusEinreichung").GetBoolean());
        Assert.AreEqual(189.00m, Dec(vortrag, "anzusetzen"));
        Assert.AreEqual(0m, Dec(vortrag, "vortragInsFolgejahr"));
        Assert.AreEqual(2025, jahr2026.GetProperty("vorjahr").GetProperty("jahr").GetInt32());
    }

    [TestMethod]
    public async Task Veranlagung2024_IsCalculatedSubmittedAndPrinted_InTheWordsOfHomeoffice_AndItsFurnitureCarriesInto2025()
    {
        // Arrange: 60 Homeoffice-Tage paid in full by the employer, a desk of 720,00 €, a headset of 450,00 €, a notebook
        // put into use in August 2024, and a Kirchenbeitrag above the maximum; 30 Telearbeitstage in 2025.
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2024, tage: 60);
        await LohnzettelAsync(privat, 2025, tage: 30);
        await AusgabeAsync(privat, "Ergonomisches Mobiliar", "2024-05-06", 720.00m, text: "Schreibtisch Probe");
        await AusgabeAsync(privat, "Digitale Arbeitsmittel", "2024-03-12", 450.00m, text: "Headset Probe");
        await AusgabeAsync(privat, "Kirchenbeitrag", "2024-04-30", 650.00m, text: "Kirchenbeitrag Probe");
        await ArbeitsmittelAsync(privat, "Notebook Probe", "DigitaleArbeitsmittel", 1_290.00m, 3, "2024-08-01");

        // Act
        var jahr2024 = await GetAsync(privat, 2024);
        using var pdf = await privat.Client.GetAsync($"{privat.Path}/export/pdf/veranlagung?jahr=2024");
        await EinreichenOkAsync(privat, 2024, "2025-03-01");
        var jahr2025 = await GetAsync(privat, 2025);

        // Assert: the rules of 2024, under the name Homeoffice.
        Assert.IsTrue(jahr2024.GetProperty("regelnVorhanden").GetBoolean());
        Assert.AreEqual(180.00m, Dec(jahr2024.GetProperty("telearbeit"), "kuerzungDigitaleArbeitsmittel"));
        var digital = ZeileOf(jahr2024, "DigitaleArbeitsmittel");
        Assert.AreEqual(215.00m, Dec(Schritte(digital, "Abschreibung").Single(), "betrag"), "1.290,00 € over three years, half a year in 2024.");
        Assert.AreEqual(180.00m, Dec(digital, "einzutragen") - Dec(digital, "anzusetzen"), "Kennzahl 169 without the reduction by the Homeoffice-Pauschale.");
        StringAssert.Contains(jahr2024.GetProperty("hinweise").EnumerateArray().Single(hinweis => hinweis.GetProperty("code").GetString() == "DigitaleArbeitsmittelGekuerzt").GetProperty("text").GetString(), "um das Homeoffice-Pauschale gekürzt");
        Assert.AreEqual(600.00m, Dec(ZeileOf(jahr2024, "Kirchenbeitrag"), "anzusetzen"));
        var mobiliar = jahr2024.GetProperty("mobiliar");
        Assert.AreEqual((300.00m, 420.00m, "Keiner"), (Dec(mobiliar, "anzusetzen"), Dec(mobiliar, "vortragInsFolgejahr"), mobiliar.GetProperty("vortragQuelle").GetString()));
        Assert.AreEqual(720.00m, Dec(ZeileOf(jahr2024, "ErgonomischesMobiliar"), "einzutragen"));
        var pflicht = jahr2024.GetProperty("pflichtveranlagung");
        Assert.AreEqual((false, "2029-12-31"), (pflicht.GetProperty("pflicht").GetBoolean(), pflicht.GetProperty("antragBis").GetString()));
        Assert.AreEqual(HttpStatusCode.OK, pdf.StatusCode, await pdf.Content.ReadAsStringAsync());
        Assert.AreEqual("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        // The submitted 2024 carries its 420,00 € into 2025, of which 300,00 € count there.
        var vortrag = jahr2025.GetProperty("mobiliar");
        Assert.AreEqual((420.00m, "AusVorjahr", 2024, true), (Dec(vortrag, "vortragAusVorjahren"), vortrag.GetProperty("vortragQuelle").GetString(), vortrag.GetProperty("vortragAusJahr").GetInt32(), vortrag.GetProperty("vortragAusEinreichung").GetBoolean()));
        Assert.AreEqual((300.00m, 120.00m), (Dec(vortrag, "anzusetzen"), Dec(vortrag, "vortragInsFolgejahr")));
        Assert.AreEqual(2024, jahr2025.GetProperty("vorjahr").GetProperty("jahr").GetInt32());
    }

    [TestMethod]
    public async Task WorkEquipmentAboveTheLimit_IsDepreciated_WithItsPrivateShare_AndItsPurchaseCountsOnce()
    {
        // Arrange: the purchase is booked in the line of digital equipment and linked to the Wirtschaftsgut, no Lohnzettel.
        using var privat = await NewPrivatAsync();
        var kauf = await AusgabeAsync(privat, "Digitale Arbeitsmittel", "2025-09-08", 1_349.00m, text: "Notebook Probe");
        var gut = await WirtschaftsgutAsync(privat, kauf, 20m, "DigitaleArbeitsmittel");

        // Act
        var view = await GetAsync(privat, 2025);
        var register = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/wirtschaftsgueter?jahr=2025");

        // Assert: only the depreciation of the year counts, 80 % of it; the Anlagenverzeichnis keeps the whole depreciation.
        Assert.AreEqual(20m, Dec(gut.GetProperty("data"), "privatanteilProzent"));
        Assert.AreEqual("DigitaleArbeitsmittel", gut.GetProperty("data").GetProperty("veranlagungZeile").GetString());
        var zeile = ZeileOf(view, "DigitaleArbeitsmittel");
        Assert.IsEmpty(Schritte(zeile, "Position"), "The purchase is not counted beside its depreciation.");
        var abschreibung = Schritte(zeile, "Abschreibung").Single();
        var plan = abschreibung.GetProperty("abschreibung");
        Assert.AreEqual(1_349.00m, Dec(plan, "anschaffungskosten"));
        Assert.IsTrue(plan.GetProperty("halbesJahr").GetBoolean());
        var imJahr = Dec(plan, "abschreibungImJahr");
        Assert.AreEqual(Dec(register.GetProperty("summen"), "abschreibung"), imJahr);
        Assert.AreEqual(Math.Round(imJahr * 0.8m, 2, MidpointRounding.AwayFromZero), Dec(abschreibung, "betrag"));
        Assert.AreEqual("Wirtschaftsgut", abschreibung.GetProperty("referenz").GetProperty("art").GetString());
        Assert.AreEqual(Id(gut), abschreibung.GetProperty("referenz").GetProperty("id").GetGuid());
        Assert.AreEqual(0, view.GetProperty("ohneZeile").GetProperty("anzahl").GetInt32());
        Assert.DoesNotContain("PositionUeberGwgGrenze", Hinweise(view));
    }

    [TestMethod]
    public async Task PurchaseInTheKategorieWithoutLine_CountsNeitherAsPositionNorAsWithoutLine()
    {
        using var privat = await NewPrivatAsync();
        var kauf = await AusgabeAsync(privat, "Anschaffung Arbeitsmittel (über der Grenze)", "2025-09-08", 1_349.00m);
        await WirtschaftsgutAsync(privat, kauf, 20m, "Arbeitsmittel");

        var view = await GetAsync(privat, 2025);

        Assert.AreEqual(0, view.GetProperty("ohneZeile").GetProperty("anzahl").GetInt32());
        var zeile = ZeileOf(view, "Arbeitsmittel");
        Assert.IsEmpty(Schritte(zeile, "Position"));
        Assert.HasCount(1, Schritte(zeile, "Abschreibung"));
    }

    [TestMethod]
    public async Task WorkEquipment_WithAPrivateShareButNoLine_OrInALineForSomethingElse_IsRefused()
    {
        using var privat = await NewPrivatAsync();

        using var ohneZeile = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung = "Notebook Probe",
            anschaffungsdatum = "2025-09-08",
            inbetriebnahme = "2025-09-08",
            anschaffungskosten = 1_349.00m,
            nutzungsdauerJahre = 3,
            privatanteilProzent = 20m,
        });
        using var fremdeZeile = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung = "Notebook Probe",
            anschaffungsdatum = "2025-09-08",
            inbetriebnahme = "2025-09-08",
            anschaffungskosten = 1_349.00m,
            nutzungsdauerJahre = 3,
            veranlagungZeile = "Fachliteratur",
        });

        Assert.IsTrue((await ErrorsAsync(ohneZeile)).ContainsKey("privatanteilProzent"));
        Assert.IsTrue((await ErrorsAsync(fremdeZeile)).ContainsKey("veranlagungZeile"));
    }

    [TestMethod]
    public async Task WorkEquipmentOfABusiness_WithoutTheNewFields_KeepsItsDepreciationWhole()
    {
        using var privat = await NewPrivatAsync();
        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung = "Wechselrichter Probe",
            anschaffungsdatum = "2025-03-20",
            inbetriebnahme = "2025-04-01",
            anschaffungskosten = 12_000.00m,
            nutzungsdauerJahre = 10,
        });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

        var register = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/wirtschaftsgueter?jahr=2025");
        var view = await GetAsync(privat, 2025);

        Assert.AreEqual(0m, Dec(data, "privatanteilProzent"));
        Assert.AreEqual(JsonValueKind.Null, data.GetProperty("veranlagungZeile").ValueKind);
        Assert.AreEqual(1_200.00m, Dec(register.GetProperty("summen"), "abschreibung"), "A whole year of 12.000,00 € over ten years.");
        Assert.IsTrue(view.GetProperty("zeilen").EnumerateArray().All(zeile => Schritte(zeile, "Abschreibung").Length == 0), "A Wirtschaftsgut without line is no work equipment.");
    }

    [TestMethod]
    public async Task Refund_LowersItsLine_AndSideIncome_CountsWithItsExpenses()
    {
        using var privat = await NewPrivatAsync();
        await AusgabeAsync(privat, "Fortbildung", "2025-05-20", 390.00m, text: "Kurs Probe");
        await EinnahmeAsync(privat, "Erstattung Fortbildung", "2025-06-10", 200.00m, text: "Kostenersatz Probe");
        await EinnahmeAsync(privat, "Nebeneinkünfte", "2025-07-15", 450.00m, text: "Honorar Probe");
        await AusgabeAsync(privat, "Ausgaben zu Nebeneinkünften", "2025-07-20", 50.00m, text: "Porto Probe");

        var view = await GetAsync(privat, 2025);

        var fortbildung = ZeileOf(view, "Fortbildung");
        Assert.AreEqual(190.00m, Dec(fortbildung, "summe"));
        CollectionAssert.AreEquivalent(new[] { 390.00m, -200.00m }, Schritte(fortbildung, "Position").Select(schritt => Dec(schritt, "betrag")).ToArray());
        var neben = ZeileOf(view, "Nebeneinkuenfte");
        CollectionAssert.AreEquivalent(new[] { 450.00m, -50.00m }, Schritte(neben, "Position").Select(schritt => Dec(schritt, "betrag")).ToArray());
        Assert.IsTrue(Schritte(neben, "Position").All(schritt => schritt.GetProperty("privatanteilProzent").ValueKind == JsonValueKind.Null));
        var nebeneinkuenfte = view.GetProperty("nebeneinkuenfte");
        Assert.AreEqual(400.00m, Dec(nebeneinkuenfte, "summe"));
        Assert.AreEqual(0m, Dec(nebeneinkuenfte, "steuerpflichtig"));
        Assert.Contains("NebeneinkuenfteSteuerfrei", Hinweise(view));
        Assert.IsFalse(view.GetProperty("pflichtveranlagung").GetProperty("pflicht").GetBoolean());
    }

    [TestMethod]
    public async Task BuchungenWithoutLine_AreCounted_AndOnesWithoutBeleg_AreNamed()
    {
        using var privat = await NewPrivatAsync();
        using var kategorie = await privat.Client.PostAsJsonAsync($"{privat.Path}/kategorien", new { name = "Haushalt", kind = "Ausgabe", isActive = true });
        privat.Kategorien["Haushalt"] = (await kategorie.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await AusgabeAsync(privat, "Haushalt", "2025-03-01", 30.00m);
        await AusgabeAsync(privat, "Haushalt", "2025-04-01", 12.50m);
        await AusgabeAsync(privat, "Haushalt", "2026-01-15", 99.00m);
        await AusgabeAsync(privat, "Spenden", "2025-12-12", 100.00m, text: "Spende Probe");

        var view = await GetAsync(privat, 2025);

        Assert.AreEqual(2, view.GetProperty("ohneZeile").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(42.50m, Dec(view.GetProperty("ohneZeile"), "summe"));
        var ohneBeleg = view.GetProperty("hinweise").EnumerateArray().Single(hinweis => hinweis.GetProperty("code").GetString() == "OhneBeleg");
        StringAssert.Contains(ohneBeleg.GetProperty("text").GetString(), "„Spende Probe“ hat keinen Beleg");
        Assert.AreEqual("Buchung", ohneBeleg.GetProperty("verweis").GetProperty("art").GetString());
        Assert.AreEqual(0m, Dec(ZeileOf(view, "Spenden"), "einzutragen"), "Donations are transmitted by the recipient.");
    }

    [TestMethod]
    public async Task YearWithoutRules_NamesTheYearsWithRules_AndCannotBeSubmittedOrPrinted()
    {
        using var privat = await NewPrivatAsync();

        var view = await GetAsync(privat, 2023);
        using var einreichung = await EinreichenAsync(privat, 2023, "2024-03-01");
        using var pdf = await privat.Client.GetAsync($"{privat.Path}/export/pdf/veranlagung?jahr=2023");

        Assert.IsFalse(view.GetProperty("regelnVorhanden").GetBoolean());
        CollectionAssert.IsSubsetOf(new[] { 2024, 2025, 2026 }, view.GetProperty("jahreMitRegeln").EnumerateArray().Select(jahr => jahr.GetInt32()).ToArray());
        Assert.AreEqual(0, view.GetProperty("zeilen").GetArrayLength());
        Assert.AreEqual(JsonValueKind.Null, view.GetProperty("pflichtveranlagung").ValueKind);
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, einreichung.StatusCode);
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, pdf.StatusCode);
    }

    [TestMethod]
    public async Task Get_WithoutOrOutsideAYear_IsRefused()
    {
        using var privat = await NewPrivatAsync(standardkategorien: false);

        using var ohne = await privat.Client.GetAsync(privat.Veranlagung);
        using var ausserhalb = await privat.Client.GetAsync($"{privat.Veranlagung}?jahr=1999");

        Assert.IsTrue((await ErrorsAsync(ohne)).ContainsKey("jahr"));
        Assert.IsTrue((await ErrorsAsync(ausserhalb)).ContainsKey("jahr"));
    }

    [TestMethod]
    public async Task Settings_AreStoredOnTheVersionRead_AndTheStartValueIsUsed()
    {
        using var privat = await NewPrivatAsync();
        var pfad = $"{privat.Veranlagung}/einstellungen?jahr=2026";

        using var erste = await privat.Client.PutAsJsonAsync(pfad, new { mobiliarVortragStart = 50.00m, telearbeitVereinbart = false, notiz = "Vortrag laut Bescheid 2025", version = 0 });
        using var veraltet = await privat.Client.PutAsJsonAsync(pfad, new { mobiliarVortragStart = 60.00m, version = 0 });
        using var ohneVersion = await privat.Client.PutAsJsonAsync(pfad, new { mobiliarVortragStart = 60.00m });
        using var negativ = await privat.Client.PutAsJsonAsync(pfad, new { mobiliarVortragStart = -1.00m, version = 1 });
        var view = await GetAsync(privat, 2026);

        Assert.AreEqual(HttpStatusCode.OK, erste.StatusCode, await erste.Content.ReadAsStringAsync());
        Assert.AreEqual(1, (await erste.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32());
        Assert.AreEqual(HttpStatusCode.Conflict, veraltet.StatusCode);
        Assert.IsTrue((await ErrorsAsync(ohneVersion)).ContainsKey("version"));
        Assert.IsTrue((await ErrorsAsync(negativ)).ContainsKey("mobiliarVortragStart"));
        var einstellungen = view.GetProperty("einstellungen");
        Assert.AreEqual(50.00m, Dec(einstellungen, "mobiliarVortragStart"));
        Assert.AreEqual("Vortrag laut Bescheid 2025", einstellungen.GetProperty("notiz").GetString());
        Assert.AreEqual("Eingegeben", view.GetProperty("mobiliar").GetProperty("vortragQuelle").GetString());
        Assert.AreEqual(50.00m, Dec(view.GetProperty("mobiliar"), "vortragAusVorjahren"));

        using var zweite = await privat.Client.PutAsJsonAsync(pfad, new { mobiliarVortragStart = (decimal?)null, telearbeitVereinbart = true, version = 1 });
        Assert.AreEqual(HttpStatusCode.OK, zweite.StatusCode, await zweite.Content.ReadAsStringAsync());
        Assert.AreEqual(2, (await zweite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32());
        Assert.AreEqual(0, (await GetAsync(privat, 2025)).GetProperty("einstellungen").GetProperty("version").GetInt32(), "Another year has none stored.");
    }

    [TestMethod]
    public async Task Einreichung_KeepsItsFigures_ShowsWhatChangedSince_AndCarriesTheFurnitureIntoTheNextYear()
    {
        // Arrange
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025, tage: 42);
        await LohnzettelAsync(privat, 2026, tage: 30);
        await AusgabeAsync(privat, "Ergonomisches Mobiliar", "2025-04-03", 489.00m);

        // Act: submitted, then a book and another chair of 2025 turn up.
        var einreichung = await EinreichenOkAsync(privat, 2025, "2026-03-20");
        await AusgabeAsync(privat, "Fachliteratur", "2025-03-14", 49.90m);
        await AusgabeAsync(privat, "Ergonomisches Mobiliar", "2025-10-01", 100.00m);
        var jahr2025 = await GetAsync(privat, 2025);
        var jahr2026 = await GetAsync(privat, 2026);

        // Assert
        Assert.IsTrue(einreichung.GetProperty("gueltig").GetBoolean());
        Assert.AreEqual("2026-03-20", einreichung.GetProperty("eingereichtAm").GetString());
        Assert.AreEqual(189.00m, Dec(einreichung, "mobiliarVortragInsFolgejahr"));
        Assert.AreEqual(489.00m, Dec(einreichung.GetProperty("zeilen").EnumerateArray().Single(zeile => zeile.GetProperty("code").GetString() == "ErgonomischesMobiliar"), "einzutragen"));
        Assert.IsFalse(string.IsNullOrEmpty(einreichung.GetProperty("eingetragenVon").GetString()));

        var eingereicht = jahr2025.GetProperty("eingereicht");
        Assert.AreEqual(Id(einreichung), Id(eingereicht.GetProperty("einreichung")));
        var abweichungen = eingereicht.GetProperty("abweichungen").EnumerateArray()
            .Select(abweichung => (abweichung.GetProperty("art").GetString(), abweichung.GetProperty("zeile").ValueKind == JsonValueKind.Null ? null : abweichung.GetProperty("zeile").GetString(), Dec(abweichung, "eingereicht"), Dec(abweichung, "jetzt")))
            .ToArray();
        CollectionAssert.Contains(abweichungen, ("Zeile", "Fachliteratur", 0m, 49.90m));
        CollectionAssert.Contains(abweichungen, ("Zeile", "ErgonomischesMobiliar", 489.00m, 589.00m));
        CollectionAssert.Contains(abweichungen, ("MobiliarVortrag", (string?)null, 189.00m, 289.00m));
        Assert.AreEqual(1, jahr2025.GetProperty("einreichungen").GetArrayLength());

        var vortrag = jahr2026.GetProperty("mobiliar");
        Assert.AreEqual(189.00m, Dec(vortrag, "vortragAusVorjahren"), "The next year goes on from what was submitted.");
        Assert.IsTrue(vortrag.GetProperty("vortragAusEinreichung").GetBoolean());
        Assert.AreEqual(2025, vortrag.GetProperty("vortragAusJahr").GetInt32());
    }

    [TestMethod]
    public async Task Einreichung_ASecondOne_IsACorrection_AndOnlyTheValidOneIsTakenBack()
    {
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025);
        var erste = await EinreichenOkAsync(privat, 2025, "2026-03-20");

        using var zweite = await EinreichenAsync(privat, 2025, "2026-04-02");
        var berichtigung = await EinreichenOkAsync(privat, 2025, "2026-04-02", Id(erste));
        using var ersteZurueck = await ZuruecknehmenAsync(privat, Id(erste), "Versehentlich markiert.");
        using var ohneGrund = await ZuruecknehmenAsync(privat, Id(berichtigung), "  ");
        var vorher = await GetAsync(privat, 2025);
        using var zurueck = await ZuruecknehmenAsync(privat, Id(berichtigung), "Berichtigung nicht abgeschickt.");
        using var nochmal = await ZuruecknehmenAsync(privat, Id(berichtigung), "Noch einmal.");
        var nachher = await GetAsync(privat, 2025);

        Assert.AreEqual(HttpStatusCode.Conflict, zweite.StatusCode, "A second one must name the one it corrects.");
        Assert.AreEqual(Id(erste), berichtigung.GetProperty("berichtigtEinreichungId").GetGuid());
        Assert.AreEqual(HttpStatusCode.Conflict, ersteZurueck.StatusCode, "Only the valid one is taken back.");
        Assert.IsTrue((await ErrorsAsync(ohneGrund)).ContainsKey("grund"));
        Assert.AreEqual(Id(berichtigung), Id(vorher.GetProperty("eingereicht").GetProperty("einreichung")));
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        var zurueckgenommen = await zurueck.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual("Berichtigung nicht abgeschickt.", zurueckgenommen.GetProperty("zuruecknahmeGrund").GetString());
        Assert.IsFalse(zurueckgenommen.GetProperty("gueltig").GetBoolean());
        Assert.AreEqual(HttpStatusCode.Conflict, nochmal.StatusCode);
        Assert.AreEqual(Id(erste), Id(nachher.GetProperty("eingereicht").GetProperty("einreichung")), "The first one counts again.");
        Assert.AreEqual(2, nachher.GetProperty("einreichungen").GetArrayLength(), "Nothing is deleted.");
    }

    [TestMethod]
    public async Task Einreichung_WithAWrongDayOrUnknownId_IsRefused()
    {
        using var privat = await NewPrivatAsync(standardkategorien: false);

        using var imJahr = await EinreichenAsync(privat, 2025, "2025-12-31");
        using var morgen = await EinreichenAsync(privat, 2025, "2026-12-04");
        using var ohneJahr = await privat.Client.PostAsJsonAsync($"{privat.Veranlagung}/einreichungen", new { datum = "2026-03-20" });
        using var unbekannt = await ZuruecknehmenAsync(privat, Guid.CreateVersion7(), "Versehentlich markiert.");

        Assert.IsTrue((await ErrorsAsync(imJahr)).ContainsKey("datum"));
        Assert.IsTrue((await ErrorsAsync(morgen)).ContainsKey("datum"));
        Assert.IsTrue((await ErrorsAsync(ohneJahr)).ContainsKey("jahr"));
        Assert.AreEqual(HttpStatusCode.NotFound, unbekannt.StatusCode);
    }

    [TestMethod]
    public async Task Standardkategorien_AreCreatedOnce_AndAnExistingOneWithTheSameLineIsKept()
    {
        using var privat = await NewPrivatAsync(standardkategorien: false);
        using var eigene = await privat.Client.PostAsJsonAsync($"{privat.Path}/kategorien", new { name = "Bücher", kind = "Ausgabe", isActive = true, veranlagungZeile = "Fachliteratur" });
        Assert.AreEqual(HttpStatusCode.OK, eigene.StatusCode, await eigene.Content.ReadAsStringAsync());
        var buecher = await eigene.Content.ReadFromJsonAsync<JsonElement>();
        using var falsch = await privat.Client.PostAsJsonAsync($"{privat.Path}/kategorien", new { name = "Falsch", kind = "Ausgabe", isActive = true, veranlagungZeile = "720" });

        using var ersteAntwort = await privat.Client.PostAsync($"{privat.Veranlagung}/standardkategorien", null);
        var erste = await ersteAntwort.Content.ReadFromJsonAsync<JsonElement>();
        using var zweiteAntwort = await privat.Client.PostAsync($"{privat.Veranlagung}/standardkategorien", null);
        var zweite = await zweiteAntwort.Content.ReadFromJsonAsync<JsonElement>();
        var alle = await privat.Client.GetFromJsonAsync<JsonElement[]>($"{privat.Path}/kategorien");

        Assert.AreEqual("Fachliteratur", buecher.GetProperty("data").GetProperty("veranlagungZeile").GetString());
        Assert.IsTrue((await ErrorsAsync(falsch)).ContainsKey("veranlagungZeile"));
        var angelegt = erste.GetProperty("angelegt").EnumerateArray().Select(kategorie => kategorie.GetProperty("name").GetString()).ToArray();
        CollectionAssert.DoesNotContain(angelegt, "Fachliteratur");
        CollectionAssert.Contains(angelegt, "Kirchenbeitrag");
        CollectionAssert.Contains(angelegt, "Anschaffung Arbeitsmittel (über der Grenze)");
        Assert.AreEqual(Id(buecher), Id(erste.GetProperty("vorhanden").EnumerateArray().Single()));
        Assert.AreEqual(0, zweite.GetProperty("angelegt").GetArrayLength());
        Assert.AreEqual(angelegt.Length + 1, zweite.GetProperty("vorhanden").GetArrayLength());
        Assert.HasCount(angelegt.Length + 1, alle!);
    }

    [TestMethod]
    public async Task Pdf_IsTheAusfuellhilfeOfTheYear()
    {
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025, tage: 42);
        await AusgabeAsync(privat, "Fachliteratur", "2025-03-14", 49.90m, text: "Fachbuch Probe");

        using var response = await privat.Client.GetAsync($"{privat.Path}/export/pdf/veranlagung?jahr=2025");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("application/pdf", response.Content.Headers.ContentType!.MediaType);
        StringAssert.Contains(response.Content.Headers.ContentDisposition!.FileNameStar, "Arbeitnehmerveranlagung");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.IsGreaterThan(2_000, bytes.Length);
        Assert.AreEqual("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [TestMethod]
    public async Task StartPage_NamesTheMissingLohnzettel_ThenTheOpenVeranlagung_UntilItIsSubmitted()
    {
        using var privat = await NewPrivatAsync();
        var leer = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2026");
        await AusgabeAsync(privat, "Fachliteratur", "2025-03-14", 49.90m);
        var ohneLohnzettel = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2026");
        await LohnzettelAsync(privat, 2025);
        var offen = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2026");
        await EinreichenOkAsync(privat, 2025, "2026-03-20");
        var erledigt = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2026");

        Assert.AreEqual(JsonValueKind.Null, leer.GetProperty("veranlagung").ValueKind, "Nothing of 2025 entered: nothing to say.");
        Assert.AreEqual("LohnzettelFehlt", ohneLohnzettel.GetProperty("veranlagung").GetProperty("art").GetString());
        Assert.AreEqual("Lohnzettel 2025 fehlt", ohneLohnzettel.GetProperty("veranlagung").GetProperty("titel").GetString());
        var punkt = offen.GetProperty("veranlagung");
        Assert.AreEqual("Offen", punkt.GetProperty("art").GetString());
        Assert.AreEqual("Veranlagung 2025 offen", punkt.GetProperty("titel").GetString());
        Assert.AreEqual("2030-12-31", punkt.GetProperty("faelligAm").GetString(), "No compulsory case: the application is possible for five years.");
        Assert.AreEqual(new DateOnly(2030, 12, 31).DayNumber - new DateOnly(2026, 12, 3).DayNumber, punkt.GetProperty("tageBis").GetInt32());
        Assert.AreEqual("Veranlagung", offen.GetProperty("naechsterSchritt").GetString());
        Assert.AreEqual(JsonValueKind.Null, erledigt.GetProperty("veranlagung").ValueKind);
    }

    [TestMethod]
    public async Task StartPage_BeforeMarch_DoesNotAskForTheLohnzettel()
    {
        await using var factory = Factory(new DateTimeOffset(2026, 2, 20, 10, 0, 0, TimeSpan.Zero));
        await factory.InitializeAsync();
        using var privat = await NewPrivatAsync(factory: factory);
        await AusgabeAsync(privat, "Fachliteratur", "2025-03-14", 49.90m);

        var punkte = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/offene-punkte?jahr=2026");

        Assert.AreEqual("Offen", punkte.GetProperty("veranlagung").GetProperty("art").GetString(), "Expenses are there; the Lohnzettel come by the end of February.");
    }

    [TestMethod]
    public async Task StartPage_OfABusiness_HasNoVeranlagung()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using (client)
            {
                using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Probe Vermittlung", type = "Einzelunternehmen" });
                Assert.AreEqual(HttpStatusCode.OK, create.StatusCode, await create.Content.ReadAsStringAsync());
                var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
                using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
                using var lohnzettel = await client.PostAsJsonAsync($"/api/mandanten/{mandantId}/lohnzettel", LohnzettelTests.Arbeitgeber(2025));

                var punkte = await client.GetFromJsonAsync<JsonElement>($"/api/mandanten/{mandantId}/offene-punkte?jahr=2026");

                Assert.AreEqual(JsonValueKind.Null, punkte.GetProperty("veranlagung").ValueKind);
            }
        }
    }

    [TestMethod]
    public async Task Veranlagung_OfAnotherMandant_IsNotFound_OnEveryEndpoint()
    {
        using var privat = await NewPrivatAsync();
        using var fremd = await NewPrivatAsync("Bernd Probe privat");
        await LohnzettelAsync(fremd, 2025);
        var fremdeEinreichung = await EinreichenOkAsync(fremd, 2025, "2026-03-20");
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;

        // The other person's client and an administrator without access, at the other Mandant's addresses.
        foreach (var client in new[] { privat.Client, admin })
        {
            using var get = await client.GetAsync($"{fremd.Veranlagung}?jahr=2025");
            using var einstellungen = await client.PutAsJsonAsync($"{fremd.Veranlagung}/einstellungen?jahr=2025", new { mobiliarVortragStart = 10m, version = 0 });
            using var einreichen = await client.PostAsJsonAsync($"{fremd.Veranlagung}/einreichungen", new { jahr = 2025, datum = "2026-03-21", berichtigtEinreichungId = Id(fremdeEinreichung) });
            using var zuruecknehmen = await client.PostAsJsonAsync($"{fremd.Veranlagung}/einreichungen/{Id(fremdeEinreichung)}/zuruecknahme", new { grund = "Fremd." });
            using var standard = await client.PostAsync($"{fremd.Veranlagung}/standardkategorien", null);
            using var pdf = await client.GetAsync($"{fremd.Path}/export/pdf/veranlagung?jahr=2025");

            foreach (var response in new[] { get, einstellungen, einreichen, zuruecknehmen, standard, pdf })
            {
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage!.RequestUri!.ToString());
            }
        }

        // The own Mandant's address with the other Mandant's Einreichung.
        using var eigenerPfad = await ZuruecknehmenAsync(privat, Id(fremdeEinreichung), "Fremd.");
        Assert.AreEqual(HttpStatusCode.NotFound, eigenerPfad.StatusCode);

        var fremdJetzt = await GetAsync(fremd, 2025);
        Assert.AreEqual(Id(fremdeEinreichung), Id(fremdJetzt.GetProperty("eingereicht").GetProperty("einreichung")), "Nothing of the other Mandant changed.");
        Assert.AreEqual(0, fremdJetzt.GetProperty("einstellungen").GetProperty("version").GetInt32());
        Assert.AreEqual(1, fremdJetzt.GetProperty("einreichungen").GetArrayLength());
    }

    [TestMethod]
    public async Task Veranlagung_IsClosedToPasswordOnlySessions_AndWithoutSession_AndChangesNeedTheClientHeader()
    {
        using var privat = await NewPrivatAsync(standardkategorien: false);
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        using var withoutSecondFactor = await passwordOnly.GetAsync($"{privat.Veranlagung}?jahr=2025");
        using var withoutSession = await anonymous.GetAsync($"{privat.Veranlagung}?jahr=2025");
        privat.Client.DefaultRequestHeaders.Remove(ApiFactory.ClientHeader);
        using var withoutHeader = await privat.Client.PostAsync($"{privat.Veranlagung}/standardkategorien", null);

        Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
        Assert.AreEqual("Anfrage abgelehnt", (await ProblemAsync(withoutHeader, HttpStatusCode.BadRequest)).Title);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsSettingsAndEinreichungen()
    {
        using var privat = await NewPrivatAsync();
        await LohnzettelAsync(privat, 2025);
        using (var einstellungen = await privat.Client.PutAsJsonAsync($"{privat.Veranlagung}/einstellungen?jahr=2025", new { mobiliarVortragStart = 80.00m, version = 0 }))
        {
            Assert.AreEqual(HttpStatusCode.OK, einstellungen.StatusCode);
        }

        var einreichung = await EinreichenOkAsync(privat, 2025, "2026-03-20");
        using (var zurueck = await ZuruecknehmenAsync(privat, Id(einreichung), "Versehentlich markiert."))
        {
            Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode);
        }

        var log = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/audit?take=200");

        var entries = log.GetProperty("entries").EnumerateArray()
            .Where(entry => entry.GetProperty("entityType").GetString() is "VeranlagungJahr" or "VeranlagungEinreichung")
            .Select(entry => (entry.GetProperty("entityLabel").GetString(), entry.GetProperty("action").GetString()))
            .ToList();
        CollectionAssert.AreEquivalent(
            new[]
            {
                ("Veranlagung 2025, Einstellungen", "Created"),
                ("Arbeitnehmerveranlagung 2025", "Created"),
                ("Arbeitnehmerveranlagung 2025", "Changed"),
            },
            entries);
        Assert.IsTrue(log.GetProperty("entries").EnumerateArray().Any(entry => entry.GetProperty("entityType").GetString() == "Kategorie"), "The standard Kategorien are logged like any other.");
    }

    /// <summary>A confirmed Buchung with one position and no day of payment; its body, to change it later.</summary>
    private static async Task<(Guid Id, int Version, Dictionary<string, object?> Body)> UnbezahltAsync(Privat privat, string art, string kategorie, string tag, decimal brutto, string schluessel = "VSt0")
    {
        var body = new Dictionary<string, object?>
        {
            ["art"] = art,
            ["geschaeftspartnerId"] = privat.Partner,
            ["belegnummer"] = $"U-{Guid.NewGuid():N}"[..14],
            ["belegdatum"] = tag,
            ["zahlungsweg"] = "Bank",
            ["positionen"] = new[] { new { kategorieId = privat.Kategorien[kategorie], steuerschluessel = schluessel, netto = brutto, umsatzsteuer = 0m, brutto } },
        };
        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/buchungen", body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (Id(created), created.GetProperty("version").GetInt32(), body);
    }

    [TestMethod]
    public async Task UnpaidBuchungen_AreNamedApart_AndCountOncePaid()
    {
        // Arrange: a book and a refund not paid yet, an unpaid purchase of work equipment, and one without line.
        using var privat = await NewPrivatAsync();
        using var kategorie = await privat.Client.PostAsJsonAsync($"{privat.Path}/kategorien", new { name = "Haushalt", kind = "Ausgabe", isActive = true });
        privat.Kategorien["Haushalt"] = (await kategorie.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var buch = await UnbezahltAsync(privat, "Ausgabe", "Fachliteratur", "2025-03-14", 49.90m);
        await UnbezahltAsync(privat, "Einnahme", "Erstattung Fortbildung", "2025-06-10", 20.00m, "USt20");
        await UnbezahltAsync(privat, "Ausgabe", "Haushalt", "2025-04-01", 30.00m);
        var notebook = await UnbezahltAsync(privat, "Ausgabe", "Digitale Arbeitsmittel", "2025-09-08", 1_349.00m);
        await WirtschaftsgutAsync(privat, notebook.Id, 0m, "DigitaleArbeitsmittel");

        // Act
        var vorher = await GetAsync(privat, 2025);
        var ohneRegeln = await GetAsync(privat, 2023);
        buch.Body["zahlungsdatum"] = "2025-03-20";
        buch.Body["version"] = buch.Version;
        using (var bezahlt = await privat.Client.PutAsJsonAsync($"{privat.Path}/buchungen/{buch.Id}", buch.Body))
        {
            Assert.AreEqual(HttpStatusCode.OK, bezahlt.StatusCode, await bezahlt.Content.ReadAsStringAsync());
        }

        var nachher = await GetAsync(privat, 2025);

        // Assert: 49,90 € less the refund of 20,00 €; the purchase and the Kategorie without line are not among them.
        Assert.AreEqual(2, vorher.GetProperty("nichtBezahlt").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(29.90m, Dec(vorher.GetProperty("nichtBezahlt"), "summe"));
        Assert.IsNull(Zeile(vorher, "Fachliteratur"), "Not paid: not counted.");
        Assert.AreEqual(1, Schritte(ZeileOf(vorher, "DigitaleArbeitsmittel"), "Abschreibung").Length, "The equipment counts by its Inbetriebnahme.");
        Assert.AreEqual(0, ohneRegeln.GetProperty("nichtBezahlt").GetProperty("anzahl").GetInt32(), "Also in a year without rules; nothing can be booked there.");

        Assert.AreEqual(1, nachher.GetProperty("nichtBezahlt").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(-20.00m, Dec(nachher.GetProperty("nichtBezahlt"), "summe"));
        Assert.AreEqual(49.90m, Dec(ZeileOf(nachher, "Fachliteratur"), "summe"));
    }

    private static async Task<JsonElement> ArbeitsmittelAsync(Privat privat, string bezeichnung, string zeile, decimal kosten, int nutzungsdauer, string inbetriebnahme = "2025-05-12", object? uebernahme = null)
    {
        using var response = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung,
            anschaffungsdatum = inbetriebnahme,
            inbetriebnahme,
            anschaffungskosten = kosten,
            nutzungsdauerJahre = nutzungsdauer,
            uebernahme,
            veranlagungZeile = zeile,
        });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> BehandlungAsync(Privat privat, Guid id)
    {
        var detail = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/wirtschaftsgueter/{id}?jahr=2025");
        var behandlung = detail.GetProperty("plan").GetProperty("veranlagungBehandlung");
        return behandlung.ValueKind == JsonValueKind.Null ? null : behandlung.GetString();
    }

    [TestMethod]
    public async Task WorkEquipment_ShowsHowTheVeranlagungTreatsIt_InTheListAndThePlan()
    {
        // Arrange
        using var privat = await NewPrivatAsync();
        var notebook = await ArbeitsmittelAsync(privat, "Notebook Probe", "DigitaleArbeitsmittel", 1_349.00m, 3);
        var drucker = await ArbeitsmittelAsync(privat, "Drucker Probe", "Arbeitsmittel", 899.00m, 4);
        var kurzlebig = await ArbeitsmittelAsync(privat, "Tablet Probe", "DigitaleArbeitsmittel", 1_200.00m, 1);
        var sessel = await ArbeitsmittelAsync(privat, "Bürostuhl Probe", "ErgonomischesMobiliar", 489.00m, 5);
        using var betrieb = await privat.Client.PostAsJsonAsync($"{privat.Path}/wirtschaftsgueter", new
        {
            bezeichnung = "Wechselrichter Probe",
            anschaffungsdatum = "2025-03-20",
            inbetriebnahme = "2025-04-01",
            anschaffungskosten = 12_000.00m,
            nutzungsdauerJahre = 10,
        });
        var anlage = await betrieb.Content.ReadFromJsonAsync<JsonElement>();

        // Act
        var liste = await privat.Client.GetFromJsonAsync<JsonElement>($"{privat.Path}/wirtschaftsgueter?jahr=2025");
        var view = await GetAsync(privat, 2025);

        // Assert: the plan stays the plan of the Anlagen; the field says what the Veranlagung does instead.
        var nachId = liste.GetProperty("zeilen").EnumerateArray().ToDictionary(Id, zeile => zeile.GetProperty("veranlagungBehandlung"));
        Assert.AreEqual("Abschreibung", nachId[Id(notebook)].GetString());
        Assert.AreEqual("Sofortabzug", nachId[Id(drucker)].GetString());
        Assert.AreEqual("Sofortabzug", nachId[Id(kurzlebig)].GetString(), "A useful life of one year.");
        Assert.AreEqual("Mobiliar", nachId[Id(sessel)].GetString());
        Assert.AreEqual(JsonValueKind.Null, nachId[Id(anlage)].ValueKind, "A Wirtschaftsgut of a business is unchanged.");
        Assert.AreEqual("Abschreibung", await BehandlungAsync(privat, Id(notebook)));
        Assert.AreEqual("Sofortabzug", await BehandlungAsync(privat, Id(drucker)));
        Assert.AreEqual("Mobiliar", await BehandlungAsync(privat, Id(sessel)));
        Assert.IsNull(await BehandlungAsync(privat, Id(anlage)));

        var schritte = view.GetProperty("zeilen").EnumerateArray()
            .SelectMany(zeile => zeile.GetProperty("herleitung").EnumerateArray())
            .Where(schritt => schritt.GetProperty("referenz").ValueKind == JsonValueKind.Object)
            .ToDictionary(schritt => schritt.GetProperty("referenz").GetProperty("id").GetGuid(), schritt => schritt.GetProperty("art").GetString());
        Assert.AreEqual("Abschreibung", schritte[Id(notebook)], "The Veranlagung does what the field says.");
        Assert.AreEqual("Sofortabzug", schritte[Id(drucker)]);
        Assert.AreEqual("Sofortabzug", schritte[Id(kurzlebig)]);
        Assert.AreEqual("Mobiliar", schritte[Id(sessel)]);
    }

    [TestMethod]
    public async Task WorkEquipment_PutIntoUseInAYearWithoutRules_HasNoTreatment()
    {
        using var privat = await NewPrivatAsync(standardkategorien: false);
        var alt = await ArbeitsmittelAsync(privat, "Notebook alt", "DigitaleArbeitsmittel", 2_000.00m, 20, "2010-03-01", new { stichtag = "2024-12-31", buchwert = 600.00m });

        Assert.IsNull(await BehandlungAsync(privat, Id(alt)));
    }

    [TestMethod]
    public async Task DemoMode_AnnaMusterPrivat_HasAnOpenYear2025WithEveryCase()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandanten = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!;
        var anna = mandanten.Single(mandant => mandant.GetProperty("name").GetString() == "Anna Muster privat").GetProperty("id").GetGuid();

        var view = await demo.GetFromJsonAsync<JsonElement>($"/api/mandanten/{anna}/veranlagung?jahr=2025");
        var jahr2026 = await demo.GetFromJsonAsync<JsonElement>($"/api/mandanten/{anna}/veranlagung?jahr=2026");

        Assert.AreEqual(JsonValueKind.Null, view.GetProperty("eingereicht").ValueKind, "2025 stays open.");
        Assert.IsGreaterThan(0, view.GetProperty("lohnzettel").GetProperty("anzahl").GetInt32());
        Assert.AreEqual(1, Schritte(ZeileOf(view, "DigitaleArbeitsmittel"), "Abschreibung").Length, "The laptop is depreciated.");
        Assert.AreEqual(1, Schritte(ZeileOf(view, "DigitaleArbeitsmittel"), "Position").Length, "Only the monitor is a position; the laptop's purchase is not.");
        Assert.AreEqual(489.00m, Dec(ZeileOf(view, "ErgonomischesMobiliar"), "einzutragen"));
        Assert.Contains("OhneBeleg", Hinweise(view));
        Assert.AreEqual(450.00m, Dec(view.GetProperty("nebeneinkuenfte"), "summe"));
        Assert.AreEqual(0, view.GetProperty("ohneZeile").GetProperty("anzahl").GetInt32());
        Assert.IsGreaterThan(0m, Dec(jahr2026.GetProperty("mobiliar"), "vortragAusVorjahren"), "The chair is carried into 2026.");
        Assert.AreEqual(280.00m, Dec(ZeileOf(jahr2026, "Fortbildung"), "summe"), "480,00 € less the refund of 200,00 €.");
    }
}
