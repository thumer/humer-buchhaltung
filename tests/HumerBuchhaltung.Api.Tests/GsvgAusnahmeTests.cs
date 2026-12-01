using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Regelwerk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static HumerBuchhaltung.Api.Tests.RechnungenDurchsichtTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG): its periods in the Stammdaten, the counter
/// beside the Kleinunternehmer counter in its three levels, the start page, a Mandant without it, and forbidden access. A
/// fixed clock (15 December 2026); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class GsvgAusnahmeTests
{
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

    [TestMethod]
    public async Task WithoutTheExemption_TheCounterShowsNothing_AndTheStartPageNeither()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        await EinnahmeAsync(books, "E-1", 9_000m);

        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/gsvg-ausnahmen/stand?jahr=2026");
        var punkte = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");

        Assert.IsFalse(stand.GetProperty("ausgenommen").GetBoolean());
        Assert.AreEqual((JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.Null), (stand.GetProperty("einkuenfte").ValueKind, stand.GetProperty("stufe").ValueKind, stand.GetProperty("hinweis").ValueKind));
        Assert.AreEqual(JsonValueKind.Null, punkte.GetProperty("gsvg").ValueKind);
        Assert.AreNotEqual("Sozialversicherung", punkte.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task TheThreeLevels_FollowTheIncomeOfTheYear_AndTheStartPageSaysToReport()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        await books.PostOkAsync($"{books.Path}/gsvg-ausnahmen", new { von = "2026-09-01" });

        await EinnahmeAsync(books, "E-1", 3_000m);
        var imRahmen = await StandAsync(books);
        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var zaehler = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/kleinunternehmer?jahr=2026");

        Assert.AreEqual(("ImRahmen", "2026-09-01"), (imRahmen.GetProperty("stufe").GetString(), imRahmen.GetProperty("ausgenommenAb").GetString()));
        Assert.AreEqual(ea.GetProperty("ergebnisNachGrundfreibetrag").GetDecimal(), imRahmen.GetProperty("einkuenfte").GetProperty("betrag").GetDecimal(), "The figure of the Einnahmen-Ausgaben-Rechnung.");
        Assert.AreEqual(zaehler.GetProperty("umsatz").GetDecimal(), imRahmen.GetProperty("umsatz").GetProperty("betrag").GetDecimal(), "The turnover of the Kleinunternehmer counter.");
        Assert.AreEqual((6_613.20m, 5_290.56m, 55_000m), (imRahmen.GetProperty("einkuenfte").GetProperty("grenze").GetDecimal(), imRahmen.GetProperty("einkuenfte").GetProperty("warngrenze").GetDecimal(), imRahmen.GetProperty("umsatz").GetProperty("grenze").GetDecimal()));
        StringAssert.Contains(imRahmen.GetProperty("umfang").GetString(), "nur die Einkünfte und Umsätze dieses Mandanten");

        // 6.400 €: from 80 % on, whether or not the Grundfreibetrag is deducted.
        await EinnahmeAsync(books, "E-2", 3_400m);
        var nahe = await StandAsync(books);
        var punkteNahe = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        Assert.AreEqual(("NaehertSich", "NaehertSich", "ImRahmen"), (nahe.GetProperty("stufe").GetString(), nahe.GetProperty("einkuenfte").GetProperty("stufe").GetString(), nahe.GetProperty("umsatz").GetProperty("stufe").GetString()));
        StringAssert.Contains(nahe.GetProperty("hinweis").GetString(), "nahe an der Grenze");
        Assert.AreEqual(("Sozialversicherung", "NaehertSich"), (punkteNahe.GetProperty("naechsterSchritt").GetString(), punkteNahe.GetProperty("gsvg").GetProperty("stufe").GetString()));

        await EinnahmeAsync(books, "E-3", 1_600m);
        var ueber = await StandAsync(books);
        var punkteUeber = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");
        Assert.AreEqual("Ueberschritten", ueber.GetProperty("stufe").GetString());
        StringAssert.Contains(ueber.GetProperty("hinweis").GetString(), "Die Einkünfte von");
        StringAssert.Contains(ueber.GetProperty("hinweis").GetString(), "innerhalb eines Monats melden (§ 18 GSVG)");
        Assert.AreEqual("Sozialversicherung", punkteUeber.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task Periods_AreChecked_2027IsProvisional_AndAYearWithoutRuleSetHasNoLimits()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        using var verkehrt = await books.Client.PostAsJsonAsync($"{books.Path}/gsvg-ausnahmen", new { von = "2026-09-01", bis = "2026-08-31" });
        using var ohneBeginn = await books.Client.PostAsJsonAsync($"{books.Path}/gsvg-ausnahmen", new { bis = "2026-12-31" });
        await books.PostOkAsync($"{books.Path}/gsvg-ausnahmen", new { von = "2026-09-01", bis = "2026-12-31" });
        var liste = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/gsvg-ausnahmen");

        var jahr2027 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/gsvg-ausnahmen/stand?jahr=2027");
        using var ohneRegelwerk = await books.Client.GetAsync($"{books.Path}/gsvg-ausnahmen/stand?jahr={Regelwerke.ErstesJahrOhne}");
        using var ohneJahr = await books.Client.GetAsync($"{books.Path}/gsvg-ausnahmen/stand");

        Assert.AreEqual(HttpStatusCode.BadRequest, verkehrt.StatusCode);
        StringAssert.Contains(await verkehrt.Content.ReadAsStringAsync(), "bis");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneBeginn.StatusCode);
        Assert.HasCount(1, liste!);
        Assert.IsFalse(jahr2027.GetProperty("ausgenommen").GetBoolean(), "The period ended with 2026.");
        StringAssert.Contains(jahr2027.GetProperty("vorlaeufig")[0].GetString(), "2027 vorläufig");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, ohneRegelwerk.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
    }

    [TestMethod]
    public async Task EveryRoute_RefusesNoSession_AnUnassignedAdmin_AndAForeignMandant()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var ausnahme = await books.PostOkAsync($"{books.Path}/gsvg-ausnahmen", new { von = "2026-09-01" });
        var id = ausnahme.GetProperty("id").GetGuid();
        using var fremd = await RechnungsBooks.NewAsync(s_factory, Profil.Ku(), "Fremde Vermittlung");
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var anonymous = s_factory.CreateWebClient();
        (HttpMethod Method, string Path)[] routen =
        [
            (HttpMethod.Get, $"{books.Path}/gsvg-ausnahmen/stand?jahr=2026"), (HttpMethod.Get, $"{books.Path}/gsvg-ausnahmen"),
            (HttpMethod.Post, $"{books.Path}/gsvg-ausnahmen"),
            (HttpMethod.Put, $"{books.Path}/gsvg-ausnahmen/{id}"), (HttpMethod.Delete, $"{books.Path}/gsvg-ausnahmen/{id}"),
        ];

        using (admin)
        {
            foreach (var (method, path) in routen)
            {
                Assert.AreEqual(HttpStatusCode.Unauthorized, await StatusAsync(anonymous, method, path), $"no session: {method} {path}");
                Assert.AreEqual(HttpStatusCode.NotFound, await StatusAsync(admin, method, path), $"admin without assignment: {method} {path}");
                Assert.AreEqual(HttpStatusCode.NotFound, await StatusAsync(fremd.Client, method, path), $"other Mandant: {method} {path}");
            }
        }

        Assert.HasCount(1, (await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/gsvg-ausnahmen"))!, "Nothing changed.");
    }

    private static async Task<JsonElement> StandAsync(RechnungsBooks books)
    {
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/gsvg-ausnahmen/stand?jahr=2026");
        Assert.IsTrue(stand.GetProperty("ausgenommen").GetBoolean());
        return stand;
    }

    private static Task<JsonElement> EinnahmeAsync(RechnungsBooks books, string belegnummer, decimal betrag) =>
        books.PostOkAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer,
            belegdatum = "2026-11-10",
            leistungsdatum = "2026-11-10",
            zahlungsdatum = "2026-11-20",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = betrag, umsatzsteuer = 0m, brutto = betrag } },
        });

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method != HttpMethod.Get && method != HttpMethod.Delete)
        {
            request.Content = JsonContent.Create(new { von = "2026-10-01", version = 1 });
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
