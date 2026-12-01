using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Vorlagen through the API: entered like master data, the missing Buchungen of a year, and a Buchung
/// prepared from a Vorlage. A fictitious PV business; the Buchungen are written into its database directly,
/// because the Buchungen of the books are not this API's business.
/// </summary>
[TestClass]
public sealed class VorlagenTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    private sealed record FehlendRow(Guid VorlageId, string Bezeichnung, string Art, Guid GeschaeftspartnerId, string Rhythmus, string Zeitraum, DateOnly Von, DateOnly Bis, decimal ErwartetBrutto, DateOnly Leistungsdatum);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant with a buyer, a Kategorie for income and an Anlage, and a client of a user who works in it.</summary>
    private sealed record Setup(HttpClient Client, Guid MandantId, string Path, Guid Partner, Guid Einspeisung, Guid Anlage) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    /// <summary>A Buchung from a Vorlage is dated today, and its amounts follow the rule set of that year: today is fixed in 2026.</summary>
    private static readonly DateTimeOffset Today = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new OffenePunkteTests.FixedTime(Today));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Setup> NewMandantAsync(string name = "Sonnenstrom Muster")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            var path = $"/api/mandanten/{mandant.Id}";
            var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Stromabnehmer Muster AG", isCustomer = true, defaultSteuerschluessel = "RC" });
            var category = await CreateAsync(client, $"{path}/kategorien", new { name = "Einspeisung", kind = "Einnahme", isActive = true });
            var site = await CreateAsync(client, $"{path}/standorte", new { name = "Musterwiese" });
            var plant = await CreateAsync(client, $"{path}/anlagen", new { standortId = site.Id, name = "PV Tracker", kind = "Photovoltaik", einspeisung = "Volleinspeisung" });
            return new Setup(client, mandant.Id, path, partner.Id, category.Id, plant.Id);
        }
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static object Gutschrift(Setup setup, string erwartetAb = "2025-01-01", bool isActive = true) => new
    {
        bezeichnung = "Gutschrift Einspeisung Musterwiese",
        art = "Einnahme",
        geschaeftspartnerId = setup.Partner,
        kategorieId = setup.Einspeisung,
        steuerschluessel = "RC",
        rhythmus = "Monatlich",
        erwartetBrutto = 180.00m,
        zahlungsweg = "Bank",
        technischeAnlageId = setup.Anlage,
        erwartetAb,
        isActive,
    };

    /// <summary>Writes a confirmed Buchung with one Position of the Kategorie straight into the database.</summary>
    private static async Task<Buchung> AddBuchungAsync(Setup setup, string belegnummer, DateOnly belegdatum, DateOnly? leistungsdatum, Guid? anlage = null)
    {
        var data = new BuchungData(
            BuchungArt.Einnahme,
            setup.Partner,
            belegnummer,
            belegdatum,
            leistungsdatum,
            belegdatum.AddDays(10),
            Zahlungsweg.Bank,
            anlage ?? setup.Anlage,
            null,
            [new BuchungPositionData("Einspeisung", setup.Einspeisung, "RC", 180.00m, 0m, 180.00m, null)]);
        var buchung = Buchung.Record(Guid.CreateVersion7(), setup.MandantId, data, Herkunft.Manuell, BuchhaltungSamples.ByTester);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        context.Add(buchung);
        await context.SaveChangesAsync();
        return buchung;
    }

    private static async Task<string[]> FehlendAsync(Setup setup, int jahr) =>
        [.. (await setup.Client.GetFromJsonAsync<FehlendRow[]>($"{setup.Path}/vorlagen/fehlend/{jahr}"))!.Select(row => row.Zeitraum)];

    [TestMethod]
    public async Task Vorlage_CanBeCreatedListedChangedAndDeleted_LikeOtherStammdaten()
    {
        using var setup = await NewMandantAsync();

        var created = await CreateAsync(setup.Client, $"{setup.Path}/vorlagen", Gutschrift(setup));
        using var change = await setup.Client.PutAsJsonAsync($"{setup.Path}/vorlagen/{created.Id}", new { erwartetBrutto = 195.50m });
        var listed = await setup.Client.GetFromJsonAsync<Stored[]>($"{setup.Path}/vorlagen");
        using var delete = await setup.Client.DeleteAsync($"{setup.Path}/vorlagen/{created.Id}");
        var afterDelete = await setup.Client.GetFromJsonAsync<Stored[]>($"{setup.Path}/vorlagen");

        Assert.AreEqual(HttpStatusCode.OK, change.StatusCode, await change.Content.ReadAsStringAsync());
        var stored = listed!.Single().Data;
        Assert.AreEqual(195.50m, stored.GetProperty("erwartetBrutto").GetDecimal());
        Assert.AreEqual("RC", stored.GetProperty("steuerschluessel").GetString(), "Fields the update did not name stay as they were.");
        Assert.AreEqual(setup.Anlage, stored.GetProperty("technischeAnlageId").GetGuid());
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.IsEmpty(afterDelete!);
    }

    [TestMethod]
    public async Task Vorlage_WithAKeyOfTheWrongSide_IsRefused_InGerman()
    {
        using var setup = await NewMandantAsync();

        using var response = await setup.Client.PostAsJsonAsync($"{setup.Path}/vorlagen", new { bezeichnung = "Falsch", art = "Einnahme", geschaeftspartnerId = setup.Partner, kategorieId = setup.Einspeisung, steuerschluessel = "VSt20", rhythmus = "Monatlich", erwartetBrutto = 10m, zahlungsweg = "Bank", erwartetAb = "2026-01-01", isActive = true });
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Regelwerk", problem!.Errors["steuerschluessel"][0]);
    }

    [TestMethod]
    public async Task Fehlend_ListsTheMonthsWithoutACreditNote_IgnoringCancelledOnes()
    {
        using var setup = await NewMandantAsync();
        await CreateAsync(setup.Client, $"{setup.Path}/vorlagen", Gutschrift(setup, erwartetAb: "2025-09-01"));

        // September by Leistungsdatum (issued in October); October by Belegdatum; November cancelled; December of the other Anlage.
        await AddBuchungAsync(setup, "GS-2025-09", new DateOnly(2025, 10, 6), new DateOnly(2025, 9, 30));
        await AddBuchungAsync(setup, "GS-2025-10", new DateOnly(2025, 10, 31), null);
        var november = await AddBuchungAsync(setup, "GS-2025-11", new DateOnly(2025, 11, 30), new DateOnly(2025, 11, 30));
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            context.Add(Buchung.Storno(Guid.CreateVersion7(), november, new DateOnly(2025, 12, 3), null, "Doppelt", BuchhaltungSamples.ByTester));
            await context.SaveChangesAsync();
        }

        var other = await CreateAsync(setup.Client, $"{setup.Path}/anlagen", new { standortId = (await setup.Client.GetFromJsonAsync<Stored[]>($"{setup.Path}/standorte"))![0].Id, name = "PV Dach", kind = "Photovoltaik", einspeisung = "Ueberschuss" });
        await AddBuchungAsync(setup, "GS-2025-12", new DateOnly(2025, 12, 31), new DateOnly(2025, 12, 31), anlage: other.Id);

        var rows = await setup.Client.GetFromJsonAsync<FehlendRow[]>($"{setup.Path}/vorlagen/fehlend/2025");

        CollectionAssert.AreEqual(new[] { "November 2025", "Dezember 2025" }, rows!.Select(row => row.Zeitraum).ToArray());
        var dezember = rows![1];
        Assert.AreEqual(("Gutschrift Einspeisung Musterwiese", "Einnahme", "Monatlich", 180.00m), (dezember.Bezeichnung, dezember.Art, dezember.Rhythmus, dezember.ErwartetBrutto));
        Assert.AreEqual((new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 31), new DateOnly(2025, 12, 31)), (dezember.Von, dezember.Bis, dezember.Leistungsdatum));
        Assert.AreEqual(setup.Partner, dezember.GeschaeftspartnerId);
    }

    [TestMethod]
    public async Task Fehlend_InactiveVorlage_ExpectsNothing_AndAnImpossibleYearIsNotFound()
    {
        using var setup = await NewMandantAsync();
        await CreateAsync(setup.Client, $"{setup.Path}/vorlagen", Gutschrift(setup, isActive: false));

        var inactive = await FehlendAsync(setup, 2025);
        using var impossible = await setup.Client.GetAsync($"{setup.Path}/vorlagen/fehlend/1999");

        Assert.IsEmpty(inactive);
        Assert.AreEqual(HttpStatusCode.NotFound, impossible.StatusCode);
    }

    [TestMethod]
    public async Task Buchung_FromAVorlage_IsPreparedWithTheAmountsSplitByTheRuleSet()
    {
        using var setup = await NewMandantAsync();
        var mobilfunk = await CreateAsync(setup.Client, $"{setup.Path}/vorlagen", new { bezeichnung = "Mobilfunk", art = "Ausgabe", geschaeftspartnerId = setup.Partner, kategorieId = setup.Einspeisung, steuerschluessel = "VSt20", rhythmus = "Quartal", erwartetBrutto = 71.82m, zahlungsweg = "Bank", privatanteilProzent = 40, erwartetAb = "2026-01-01", isActive = true });

        var prepared = await setup.Client.GetFromJsonAsync<Stored>($"{setup.Path}/vorlagen/{mobilfunk.Id}/buchung?leistungsdatum=2026-09-30");
        var otherAmount = await setup.Client.GetFromJsonAsync<Stored>($"{setup.Path}/vorlagen/{mobilfunk.Id}/buchung?brutto=120.00");
        using var wrongDate = await setup.Client.GetAsync($"{setup.Path}/vorlagen/{mobilfunk.Id}/buchung?leistungsdatum=1999-12-31");
        using var wrongAmount = await setup.Client.GetAsync($"{setup.Path}/vorlagen/{mobilfunk.Id}/buchung?brutto=1.005");

        var data = prepared!.Data;
        var buchung = data.GetProperty("buchung");
        var position = buchung.GetProperty("positionen")[0];
        Assert.AreEqual(mobilfunk.Id, prepared.Id);
        Assert.AreEqual("Mobilfunk", data.GetProperty("bezeichnung").GetString());
        Assert.IsTrue(data.GetProperty("steuerschluesselBekannt").GetBoolean());
        Assert.AreEqual(2026, data.GetProperty("jahr").GetInt32());
        Assert.AreEqual("2026-09-30", buchung.GetProperty("leistungsdatum").GetString());
        Assert.AreEqual(JsonValueKind.Null, buchung.GetProperty("belegnummer").ValueKind);
        Assert.AreEqual("Ausgabe", buchung.GetProperty("art").GetString());
        Assert.AreEqual((59.85m, 11.97m, 71.82m, 40m), (position.GetProperty("netto").GetDecimal(), position.GetProperty("umsatzsteuer").GetDecimal(), position.GetProperty("brutto").GetDecimal(), position.GetProperty("privatanteilProzent").GetDecimal()));
        Assert.AreEqual(100.00m, otherAmount!.Data.GetProperty("buchung").GetProperty("positionen")[0].GetProperty("netto").GetDecimal());
        Assert.AreEqual(HttpStatusCode.BadRequest, wrongDate.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, wrongAmount.StatusCode);
    }

    [TestMethod]
    public async Task Vorlagen_OfAnotherMandant_CanNeitherBeSeenNorUsed()
    {
        using var first = await NewMandantAsync("Mandant mit Vorlage");
        using var second = await NewMandantAsync("Mandant ohne Vorlage");
        var vorlage = await CreateAsync(first.Client, $"{first.Path}/vorlagen", Gutschrift(first));
        using var anonymous = s_factory.CreateWebClient();

        using var foreignList = await second.Client.GetAsync($"{first.Path}/vorlagen");
        using var foreignMissing = await second.Client.GetAsync($"{first.Path}/vorlagen/fehlend/2025");
        using var foreignPrepared = await second.Client.GetAsync($"{first.Path}/vorlagen/{vorlage.Id}/buchung");
        using var throughOwnMandant = await second.Client.GetAsync($"{second.Path}/vorlagen/{vorlage.Id}/buchung");
        using var throughOwnUpdate = await second.Client.PutAsJsonAsync($"{second.Path}/vorlagen/{vorlage.Id}", new { erwartetBrutto = 1m });
        using var withoutSession = await anonymous.GetAsync($"{first.Path}/vorlagen/fehlend/2025");
        var ownMissing = await FehlendAsync(second, 2025);
        var unchanged = await first.Client.GetFromJsonAsync<Stored[]>($"{first.Path}/vorlagen");

        Assert.AreEqual(HttpStatusCode.NotFound, foreignList.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignMissing.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreignPrepared.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, throughOwnMandant.StatusCode, "A Vorlage is found only within its own Mandant.");
        Assert.AreEqual(HttpStatusCode.NotFound, throughOwnUpdate.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
        Assert.IsEmpty(ownMissing, "The other Mandant's Vorlage expects nothing here.");
        Assert.AreEqual(180.00m, unchanged!.Single().Data.GetProperty("erwartetBrutto").GetDecimal());
    }

    [TestMethod]
    public async Task Vorlage_CannotReferToAPartnerOfAnotherMandant()
    {
        using var first = await NewMandantAsync("Erster Mandant");
        using var second = await NewMandantAsync("Zweiter Mandant");

        using var response = await first.Client.PostAsJsonAsync($"{first.Path}/vorlagen", Gutschrift(first with { Partner = second.Partner }));
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("existiert in diesem Mandanten nicht", problem!.Errors["geschaeftspartnerId"][0]);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsVorlagen_WithNamesInsteadOfIds()
    {
        using var setup = await NewMandantAsync();
        var vorlage = await CreateAsync(setup.Client, $"{setup.Path}/vorlagen", Gutschrift(setup));
        using var change = await setup.Client.PutAsJsonAsync($"{setup.Path}/vorlagen/{vorlage.Id}", new { rhythmus = "Quartal" });

        var log = await setup.Client.GetFromJsonAsync<AuditPageBody>($"{setup.Path}/audit");

        var created = log!.Entries.Single(entry => entry.EntityType == "Vorlage" && entry.Action == "Created");
        var changed = log.Entries.Single(entry => entry.EntityType == "Vorlage" && entry.Action == "Changed");
        Assert.AreEqual("Gutschrift Einspeisung Musterwiese", created.EntityLabel);
        CollectionAssert.Contains(created.Changes, new ChangeRow("Geschaeftspartner", null, "Stromabnehmer Muster AG"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("Kategorie", null, "Einspeisung"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("TechnischeAnlage", null, "PV Tracker"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("ErwartetBrutto", null, "180.00"));
        CollectionAssert.AreEqual(new[] { new ChangeRow("Rhythmus", "Monatlich", "Quartal") }, changed.Changes);
    }
}
