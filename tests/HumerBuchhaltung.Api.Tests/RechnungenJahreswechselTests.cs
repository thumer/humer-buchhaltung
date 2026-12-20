using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Invoices written in January for December: they take the number range of their date's year. A fixed clock in January 2027.</summary>
[TestClass]
public sealed class RechnungenJahreswechselTests
{
    private static readonly DateTimeOffset Heute = new(2027, 1, 12, 9, 0, 0, TimeSpan.Zero);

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
    public async Task BackDatedIntoTheOldYear_TakesItsRange_AndKeepsTheDaysInOrder()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());

        var erste = await books.IssueAsync(await books.DraftAsync(300m, leistungBis: "2026-12-30"), "2026-12-30");
        var zweite = await books.IssueAsync(await books.DraftAsync(200m, leistungBis: "2026-12-31"), "2026-12-31");
        var frueher = await books.DraftAsync(100m, leistungBis: "2026-12-20");
        using var abgelehnt = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(frueher)}/ausstellen", new { rechnungsdatum = "2026-12-20", version = RechnungenDurchsichtTests.Version(frueher) });

        Assert.AreEqual(("2026-001", "2026-002"), (erste.GetProperty("nummer").GetString(), zweite.GetProperty("nummer").GetString()));
        Assert.AreEqual(HttpStatusCode.BadRequest, abgelehnt.StatusCode);
        StringAssert.Contains(await abgelehnt.Content.ReadAsStringAsync(), "rechnungsdatum");
        Assert.AreEqual("2026-003", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2026")).GetProperty("nummer").GetString());
        Assert.AreEqual("2027-001", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2027")).GetProperty("nummer").GetString(), "Every year starts at 1.");
    }

    [TestMethod]
    public async Task ZahlungUebertragen_AcrossTheTurnOfTheYear_CountsTheIncomeOnceInItsYear_AndNetsToZeroInTheNext()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var original = await books.IssueAsync(await books.DraftAsync(500m, leistungBis: "2026-12-10"), "2026-12-15");
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(original)}/zahlung", new { bezahltAm = "2026-12-20", version = RechnungenDurchsichtTests.Version(original) });
        var storno = await books.PostOkAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(original)}/storno", new { datum = "2027-01-10", korrektur = true, version = RechnungenDurchsichtTests.Version(bezahlt) });
        var korrektur = storno.GetProperty("korrektur");

        var neu = await books.PostOkAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(korrektur)}/ausstellen", new { rechnungsdatum = "2027-01-10", zahlungUebertragen = true, version = RechnungenDurchsichtTests.Version(korrektur) });
        var stornorechnung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{storno.GetProperty("stornorechnung").GetProperty("id").GetGuid()}");
        var ea2026 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var ea2027 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2027");

        Assert.AreEqual((500m, 0m), (ea2026.GetProperty("summeEinnahmen").GetDecimal(), ea2027.GetProperty("summeEinnahmen").GetDecimal()), "The money came in 2026; in 2027 Storno and correction cancel out.");
        Assert.AreEqual(("Bezahlt", "2027-01-10", "2027-002"), (stornorechnung.GetProperty("status").GetString(), stornorechnung.GetProperty("bezahltAm").GetString(), stornorechnung.GetProperty("zahlungUebertragenAuf").GetProperty("nummer").GetString()));
        Assert.IsFalse(stornorechnung.GetProperty("rueckzahlungMoeglich").GetBoolean(), "No money went back.");
        Assert.AreEqual(("Bezahlt", "2027-01-10", "2026-001"), (neu.GetProperty("status").GetString(), neu.GetProperty("bezahltAm").GetString(), neu.GetProperty("zahlungUebertragenVon").GetProperty("nummer").GetString()));
        Assert.AreEqual("Moeglich", neu.GetProperty("zahlungRuecknahme").GetString());
        Assert.AreEqual(JsonValueKind.Null, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(original)}")).GetProperty("zahlungUebertragenAuf").ValueKind);
    }

    [TestMethod]
    public async Task January2027_IsIssuedAndPaid_WithTheRuleSetOf2027()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var dezember = await books.IssueAsync(await books.DraftAsync(300m, leistungBis: "2026-12-30"), "2026-12-30");
        await books.PutOkAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(dezember)}/zahlung", new { bezahltAm = "2027-01-08", version = RechnungenDurchsichtTests.Version(dezember) });

        var januar = await books.IssueAsync(await books.DraftAsync(450m, leistungBis: "2027-01-09"), "2027-01-11");
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{RechnungenDurchsichtTests.Id(januar)}/zahlung", new { bezahltAm = "2027-01-12", version = RechnungenDurchsichtTests.Version(januar) });
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{bezahlt.GetProperty("buchungId").GetGuid()}");
        var zaehler = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/kleinunternehmer?jahr=2027");

        Assert.AreEqual(("2027-001", "Bezahlt", "Kleinunternehmer"), (januar.GetProperty("nummer").GetString(), bezahlt.GetProperty("status").GetString(), januar.GetProperty("umsatzsteuer").GetString()));
        Assert.AreEqual(("KU", "2027-01-12"), (buchung.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString(), buchung.GetProperty("zahlungsdatum").GetString()));
        Assert.Contains("Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994", string.Join(' ', januar.GetProperty("befreiungshinweis").GetString()));
        Assert.AreEqual((450m, 300m), (zaehler.GetProperty("umsatz").GetDecimal(), zaehler.GetProperty("umsatzVorjahr").GetDecimal()), "December counts for 2026 by its service, though paid in January.");
    }
}
