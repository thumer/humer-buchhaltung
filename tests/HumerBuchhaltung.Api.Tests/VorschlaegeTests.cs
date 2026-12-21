using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Eingang: Vorschläge handed in by an importer, confirmed or rejected by a person, with undo, and
/// who may do it. „Keine Buchung ohne menschliche Bestätigung.“ All values fictitious.
/// </summary>
[TestClass]
public sealed class VorschlaegeTests
{
    private const string Uebernahme = "Übernahme Testtabelle 2026";

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id, JsonElement Data);

    /// <summary>A Mandant with a Steuerprofil (quarterly, ist-taxed) and what a Buchung refers to, and a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Guid Partner, Guid Ausgabe, Guid Einnahme) : IDisposable
    {
        public string Vorschlaege => $"{Path}/vorschlaege";

        public string Buchungen => $"{Path}/buchungen";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Books> NewBooksAsync(AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Sonnenstrom Muster", type = "Personengemeinschaft" });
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

    /// <summary>An invoice of October, paid in October (fourth quarter), 280,00 net and 56,00 tax.</summary>
    private static BuchungData Rechnung(Books books, string belegnummer = "RE-2026-0262", DateOnly? zahlung = null, Guid? kategorie = null) =>
        new(
            BuchungArt.Ausgabe,
            books.Partner,
            belegnummer,
            new DateOnly(2026, 10, 14),
            null,
            zahlung ?? new DateOnly(2026, 10, 20),
            Zahlungsweg.Bank,
            null,
            null,
            [new BuchungPositionData("Fehlersuche Stringausfall", kategorie ?? books.Ausgabe, "VSt20", 280.00m, 56.00m, 336.00m, null)]);

    /// <summary>A feed-in credit note of October, paid in November.</summary>
    private static BuchungData Gutschrift(Books books, string belegnummer, decimal netto) =>
        new(
            BuchungArt.Einnahme,
            books.Partner,
            belegnummer,
            new DateOnly(2026, 11, 4),
            new DateOnly(2026, 10, 31),
            new DateOnly(2026, 11, 12),
            Zahlungsweg.Bank,
            null,
            null,
            [new BuchungPositionData("Einspeisung Oktober 2026", books.Einnahme, "RC", netto, 0m, netto, null)]);

    /// <summary>Hands Vorschläge in as an importer does: through the service, in the open Mandant.</summary>
    private static async Task<VorschlaegeEingereicht> ProposeAsync(Books books, params VorschlagEingabe[] vorschlaege) =>
        await ProposeAsync(books.MandantId, Herkunft.Uebernahme, vorschlaege);

    private static async Task<VorschlaegeEingereicht> ProposeAsync(Guid mandantId, Herkunft herkunft, params VorschlagEingabe[] vorschlaege)
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        return await scope.ServiceProvider.GetRequiredService<IVorschlagService>()
            .ProposeAsync(new VorschlaegeEinreichen(herkunft, Uebernahme, vorschlaege), CancellationToken.None);
    }

    private static async Task<Guid> ProposeOneAsync(Books books, BuchungData data, IReadOnlyList<Guid>? belegIds = null)
    {
        var result = await ProposeAsync(books, new VorschlagEingabe(data, belegIds));
        Assert.IsTrue(result.Succeeded, string.Join(", ", result.Fehler.Select(fehler => fehler.Result.Failure)));
        return result.Ids[0];
    }

    private static async Task<JsonElement[]> ListAsync(Books books) => (await books.Client.GetFromJsonAsync<JsonElement[]>(books.Vorschlaege))!;

    private static JsonElement Find(JsonElement[] list, Guid id) => list.Single(entry => entry.GetProperty("buchung").GetProperty("id").GetGuid() == id);

    private static int Version(JsonElement[] list, Guid id) => Find(list, id).GetProperty("buchung").GetProperty("version").GetInt32();

    private static async Task<HttpResponseMessage> ConfirmAsync(Books books, params object[] vorschlaege) =>
        await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/confirm", new { vorschlaege });

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static async Task<(HttpStatusCode Status, ProblemDetails Problem, Dictionary<string, string[]> Errors)> ProblemAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var problem = new ProblemDetails
            {
                Title = body.TryGetProperty("title", out var title) ? title.GetString() : null,
                Detail = body.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
            };
            var errors = body.TryGetProperty("errors", out var list)
                ? list.EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.EnumerateArray().Select(message => message.GetString()!).ToArray())
                : [];
            return (response.StatusCode, problem, errors);
        }
    }

    private static IEnumerable<string> Belegnummern(JsonElement jahr) =>
        jahr.GetProperty("buchungen").EnumerateArray().Select(buchung => buchung.GetProperty("belegnummer").GetString()!);

    /// <summary>Marks a quarter as reported, with every confirmed and paid Buchung in it, as the UVA does.</summary>
    private static async Task ReportAsync(Books books, int quartal)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var meldung = UvaMeldung.Create(
            Guid.CreateVersion7(), books.MandantId, 2026, MeldezeitraumArt.Quartal, quartal, new DateOnly(2026, quartal * 3, 1).AddMonths(1).AddDays(9),
            [new("000", 0m), new("095", 0m)], 0m, "Regelwerk 2026", new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
        context.Add(meldung);
        await context.SaveChangesAsync();
    }

    [TestMethod]
    public async Task Vorschlag_CountsNowhere_UntilAPersonConfirmsIt_ThenEverywhere()
    {
        using var books = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Gutschrift(books, "GS-2026-10-0077", 312.31m));

        var eingang = await ListAsync(books);
        var jahrVorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}?jahr=2026");
        var uvaVorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        var earVorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var confirmed = await OkAsync(await ConfirmAsync(books, new { id, version = Version(eingang, id) }));
        var jahrNachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Buchungen}?jahr=2026");
        var uvaNachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        var earNachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");

        var vorschlag = Find(eingang, id);
        Assert.AreEqual("Vorschlag", vorschlag.GetProperty("buchung").GetProperty("status").GetString());
        Assert.AreEqual("Uebernahme", vorschlag.GetProperty("buchung").GetProperty("herkunft").GetString());
        Assert.AreEqual(Uebernahme, vorschlag.GetProperty("bezeichnung").GetString());
        Assert.AreEqual("4. Quartal 2026", vorschlag.GetProperty("zeitraum").GetString());
        Assert.AreEqual("Elektro Probe", vorschlag.GetProperty("buchung").GetProperty("partnerName").GetString());
        Assert.IsEmpty(vorschlag.GetProperty("regelverstoesse").EnumerateArray().ToList());
        Assert.IsEmpty(Belegnummern(jahrVorher), "The Buchungsliste leaves Vorschläge to the Eingang.");
        Assert.AreEqual(1, uvaVorher.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
        Assert.IsTrue(uvaVorher.GetProperty("kennzahlen").EnumerateArray().All(kennzahl => kennzahl.GetProperty("posten").GetArrayLength() == 0), "A Vorschlag is in no Kennzahl.");
        Assert.AreEqual(0m, earVorher.GetProperty("summeEinnahmen").GetDecimal(), "A Vorschlag is no Einnahme.");
        Assert.AreEqual(1, earVorher.GetProperty("vorschlaege").GetArrayLength(), "Named as left out, not counted.");

        Assert.AreEqual(1, confirmed.GetArrayLength());
        Assert.AreEqual("Geprueft", confirmed[0].GetProperty("status").GetString());
        Assert.AreEqual(JsonValueKind.String, confirmed[0].GetProperty("confirmedAt").ValueKind);
        Assert.IsEmpty(await ListAsync(books));
        CollectionAssert.AreEqual(new[] { "GS-2026-10-0077" }, Belegnummern(jahrNachher).ToArray());
        Assert.AreEqual(0, uvaNachher.GetProperty("nochOffen").GetProperty("vorschlaege").GetInt32());
        Assert.IsTrue(uvaNachher.GetProperty("kennzahlen").EnumerateArray().Any(kennzahl => kennzahl.GetProperty("posten").GetArrayLength() > 0));
        Assert.AreEqual(0, earNachher.GetProperty("vorschlaege").GetArrayLength());
    }

    [TestMethod]
    public async Task Propose_StoresAllOrNone_AndOnlyWhatTheBooksCanHold()
    {
        using var books = await NewBooksAsync();
        var unknownPartner = Rechnung(books, "RE-1") with { GeschaeftspartnerId = Guid.CreateVersion7() };
        var notAddingUp = Rechnung(books, "RE-2") with { Positionen = [new BuchungPositionData(null, books.Ausgabe, "VSt20", 100m, 20m, 121m, null)] };

        var mixed = await ProposeAsync(books, new VorschlagEingabe(Rechnung(books, "RE-0")), new VorschlagEingabe(unknownPartner), new VorschlagEingabe(notAddingUp));
        var manuell = await ProposeAsync(books.MandantId, Herkunft.Manuell, new VorschlagEingabe(Rechnung(books)));
        var unknownBeleg = await ProposeAsync(books, new VorschlagEingabe(Rechnung(books), [Guid.CreateVersion7()]));

        Assert.IsFalse(mixed.Succeeded);
        CollectionAssert.AreEqual(new[] { 1, 2 }, mixed.Fehler.Select(fehler => fehler.Index).ToArray());
        Assert.AreEqual(FieldErrorCode.UnknownReference, mixed.Fehler[0].Result.Errors.Single().Code);
        Assert.AreEqual(FieldErrorCode.AmountsDoNotAddUp, mixed.Fehler[1].Result.Errors.Single().Code);
        Assert.IsTrue(manuell.Errors.Any(error => error.Field == "herkunft"), "What a person types is a Buchung, not a Vorschlag.");
        Assert.AreEqual(BuchungRule.BelegUnbekannt, unknownBeleg.Fehler.Single().Result.RuleErrors.Single().Rule);
        Assert.IsEmpty(await ListAsync(books), "Nothing of a refused hand-in is stored.");
    }

    [TestMethod]
    public async Task Confirm_ChecksLikeABuchungEnteredByHand_AndTakesTheCorrectionAlong()
    {
        using var books = await NewBooksAsync();
        // Stored although the Kategorie is for Einnahmen: the rules are for the confirmation.
        var id = await ProposeOneAsync(books, Rechnung(books, kategorie: books.Einnahme));
        var eingang = await ListAsync(books);

        var (status, problem, errors) = await ProblemAsync(await ConfirmAsync(books, new { id, version = Version(eingang, id) }));
        var corrected = Rechnung(books) with { Belegnummer = "RE-2026-0262a" };
        var confirmed = await OkAsync(await ConfirmAsync(books, new
        {
            id,
            version = Version(eingang, id),
            buchung = new
            {
                art = "Ausgabe",
                geschaeftspartnerId = books.Partner,
                belegnummer = corrected.Belegnummer,
                belegdatum = "2026-10-14",
                zahlungsdatum = "2026-10-20",
                zahlungsweg = "Bank",
                positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 280.00m, umsatzsteuer = 56.00m, brutto = 336.00m } },
            },
        }));

        var hinweis = Find(eingang, id).GetProperty("regelverstoesse").EnumerateArray().Single().GetString();
        StringAssert.Contains(hinweis, "passt nicht zur Art der Buchung");
        Assert.AreEqual(HttpStatusCode.BadRequest, status);
        Assert.AreEqual("Die Eingabe wurde nicht übernommen.", problem.Title);
        CollectionAssert.AreEqual(new[] { hinweis }, errors["positionen.0.kategorieId"], "The same sentence as for a Buchung entered by hand.");
        Assert.IsTrue(errors.ContainsKey($"vorschlaege.{id}"));
        Assert.AreEqual("RE-2026-0262a", confirmed[0].GetProperty("belegnummer").GetString());
        Assert.AreEqual("Instandhaltung", confirmed[0].GetProperty("positionen")[0].GetProperty("kategorieName").GetString());
        Assert.AreEqual("Uebernahme", confirmed[0].GetProperty("herkunft").GetString(), "Where it came from stays.");
    }

    [TestMethod]
    public async Task Confirm_Several_IsAllOrNothing_AndNamesEveryOneThatRefusedIt()
    {
        using var books = await NewBooksAsync();
        var result = await ProposeAsync(
            books,
            new VorschlagEingabe(Gutschrift(books, "GS-1", 312.31m)),
            new VorschlagEingabe(Gutschrift(books, "GS-2", 77.22m)),
            new VorschlagEingabe(Rechnung(books, "RE-3", kategorie: books.Einnahme)),
            new VorschlagEingabe(Rechnung(books, "RE-4", kategorie: books.Einnahme)));
        var eingang = await ListAsync(books);
        var all = result.Ids.Select(id => new { id, version = Version(eingang, id) }).ToArray<object>();

        var (status, _, errors) = await ProblemAsync(await ConfirmAsync(books, all));
        var afterRefusal = await ListAsync(books);
        var good = await OkAsync(await ConfirmAsync(books, all[0], all[1]));

        Assert.AreEqual(HttpStatusCode.BadRequest, status);
        CollectionAssert.AreEquivalent(
            new[] { $"vorschlaege.{result.Ids[2]}", $"vorschlaege.{result.Ids[3]}" },
            errors.Keys.ToArray(),
            "With several refused, each is named by its ID and no field of one is mixed up with another.");
        Assert.HasCount(4, afterRefusal, "Nothing was confirmed.");
        Assert.AreEqual(2, good.GetArrayLength());
        Assert.HasCount(2, await ListAsync(books));
    }

    [TestMethod]
    public async Task Confirm_AnAusgabeOfAReportedQuarter_CountsInIt_AsADifferenceToTheReport()
    {
        using var books = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Rechnung(books, "EP-2026-118") with { Belegdatum = new DateOnly(2026, 8, 14), Zahlungsdatum = new DateOnly(2026, 8, 20) });
        await ReportAsync(books, 2);
        await ReportAsync(books, 3);
        var eingang = await ListAsync(books);

        using var response = await ConfirmAsync(books, new { id, version = Version(eingang, id) });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var confirmed = (await response.Content.ReadFromJsonAsync<JsonElement>())[0];
        Assert.AreEqual((JsonValueKind.Null, "3. Quartal 2026"), (confirmed.GetProperty("nachgeholtIn").ValueKind, confirmed.GetProperty("gemeldetIn").GetString()), "As when entered by hand: in the period its dates say, nothing caught up.");
        Assert.AreEqual(("Geprueft", "2026-08-20"), (confirmed.GetProperty("status").GetString(), confirmed.GetProperty("stichtag").GetString()));
        Assert.IsFalse(confirmed.GetProperty("gesperrt").GetBoolean());
    }

    [TestMethod]
    public async Task Confirm_AnEinnahmeIntoAReportedQuarter_IsBookedThere_AndTheEingangSaysSoBeforehand()
    {
        using var books = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Gutschrift(books, "GS-2026-0801", 98.40m) with { Belegdatum = new DateOnly(2026, 8, 5), Leistungsdatum = new DateOnly(2026, 7, 31), Zahlungsdatum = new DateOnly(2026, 8, 20) });
        await ReportAsync(books, 3);
        var eingang = await ListAsync(books);

        var confirmed = (await OkAsync(await ConfirmAsync(books, new { id, version = Version(eingang, id) })))[0];

        var buchung = Find(eingang, id).GetProperty("buchung");
        Assert.IsFalse(buchung.GetProperty("gesperrt").GetBoolean(), "A reported period locks nothing until the year is closed.");
        Assert.AreEqual("3. Quartal 2026", buchung.GetProperty("gemeldetIn").GetString(), "The Eingang shows beforehand that its period is reported.");
        Assert.AreEqual(("Geprueft", "3. Quartal 2026"), (confirmed.GetProperty("status").GetString(), confirmed.GetProperty("gemeldetIn").GetString()));
        Assert.IsEmpty(await ListAsync(books));
    }

    [TestMethod]
    public async Task Confirm_TheSameDocumentTwice_IsRefusedUnlessConfirmedAnyway()
    {
        using var books = await NewBooksAsync();
        using (var created = await books.Client.PostAsJsonAsync(books.Buchungen, new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Partner,
            belegnummer = "RE-2026-0262",
            belegdatum = "2026-10-14",
            zahlungsdatum = "2026-10-20",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 280.00m, umsatzsteuer = 56.00m, brutto = 336.00m } },
        }))
        {
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode);
        }

        var doppelt = await ProposeOneAsync(books, Rechnung(books));
        var paar = await ProposeAsync(books, new VorschlagEingabe(Rechnung(books, "RE-9")), new VorschlagEingabe(Rechnung(books, "re-9")));
        var eingang = await ListAsync(books);

        var (status, problem, _) = await ProblemAsync(await ConfirmAsync(books, new { id = doppelt, version = Version(eingang, doppelt) }));
        var (paarStatus, _, paarErrors) = await ProblemAsync(await ConfirmAsync(
            books,
            paar.Ids.Select(id => new { id, version = Version(eingang, id) }).ToArray<object>()));
        var anyway = await OkAsync(await ConfirmAsync(books, new { id = doppelt, version = Version(eingang, doppelt), trotzdemSpeichern = true }));

        var hinweis = Find(eingang, doppelt).GetProperty("dubletten").EnumerateArray().Single(entry => entry.GetProperty("status").GetString() == "Geprueft");
        CollectionAssert.AreEquivalent(
            new[] { "SamePartnerAndBelegnummer", "SameAmountAndDate" },
            hinweis.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()).ToArray());
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.AreEqual("Beleg schon gebucht", problem.Title);
        Assert.AreEqual(HttpStatusCode.Conflict, paarStatus);
        CollectionAssert.AreEqual(new[] { $"vorschlaege.{paar.Ids[1]}" }, paarErrors.Keys.Where(key => key.StartsWith("vorschlaege.", StringComparison.Ordinal)).ToArray(), "The second of the same document in one step.");
        Assert.AreEqual("Geprueft", anyway[0].GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task ChangeAndConfirm_FollowTheVersionRead()
    {
        using var books = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Rechnung(books));
        var version = Version(await ListAsync(books), id);
        var aenderung = new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Partner,
            belegnummer = "RE-2026-0262",
            belegdatum = "2026-10-15",
            zahlungsdatum = "2026-10-20",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 280.00m, umsatzsteuer = 56.00m, brutto = 336.00m } },
            version,
        };

        var changed = await OkAsync(await books.Client.PutAsJsonAsync($"{books.Vorschlaege}/{id}", aenderung));
        var (staleChange, _, _) = await ProblemAsync(await books.Client.PutAsJsonAsync($"{books.Vorschlaege}/{id}", aenderung));
        var (staleConfirm, problem, _) = await ProblemAsync(await ConfirmAsync(books, new { id, version }));
        var (withoutVersion, _, errors) = await ProblemAsync(await ConfirmAsync(books, new { id }));

        Assert.AreEqual("Vorschlag", changed.GetProperty("buchung").GetProperty("status").GetString(), "A change does not confirm.");
        Assert.AreEqual("2026-10-15", changed.GetProperty("buchung").GetProperty("belegdatum").GetString());
        Assert.AreEqual(HttpStatusCode.Conflict, staleChange);
        Assert.AreEqual(HttpStatusCode.Conflict, staleConfirm);
        Assert.AreEqual("Inzwischen geändert", problem.Title);
        Assert.AreEqual(HttpStatusCode.BadRequest, withoutVersion);
        Assert.IsTrue(errors.ContainsKey("version"));
    }

    [TestMethod]
    public async Task Unconfirm_TakesTheConfirmationBack_OnlyForThePersonWhoConfirmed_AndOnlyFromTheEingang()
    {
        var (otherClient, other) = await s_factory.SignInNewUserAsync();
        using var otherPerson = otherClient;
        using var books = await NewBooksAsync(alsoFor: other);
        var ids = (await ProposeAsync(books, new VorschlagEingabe(Rechnung(books, "RE-1")), new VorschlagEingabe(Rechnung(books, "RE-2")))).Ids;
        var eingang = await ListAsync(books);
        var confirmed = await OkAsync(await ConfirmAsync(books, ids.Select(id => new { id, version = Version(eingang, id) }).ToArray<object>()));
        var versions = confirmed.EnumerateArray().ToDictionary(buchung => buchung.GetProperty("id").GetGuid(), buchung => buchung.GetProperty("version").GetInt32());
        using var manual = await books.Client.PostAsJsonAsync(books.Buchungen, new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Partner,
            belegnummer = "RE-HAND",
            belegdatum = "2026-10-14",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ausgabe, steuerschluessel = "VSt20", netto = 10m, umsatzsteuer = 2m, brutto = 12m } },
        });
        var manuell = await manual.Content.ReadFromJsonAsync<JsonElement>();

        var (byOther, _, _) = await ProblemAsync(await otherPerson.PostAsJsonAsync($"{books.Vorschlaege}/unconfirm", new { vorschlaege = new[] { new { id = ids[0], version = versions[ids[0]] } } }));
        var (ofManual, _, _) = await ProblemAsync(await books.Client.PostAsJsonAsync(
            $"{books.Vorschlaege}/unconfirm",
            new { vorschlaege = new[] { new { id = manuell.GetProperty("id").GetGuid(), version = manuell.GetProperty("version").GetInt32() } } }));
        var undone = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/unconfirm", new { vorschlaege = new[] { new { id = ids[0], version = versions[ids[0]] } } }));

        // Long ago: the window for undo is over, the Buchung is changed or deleted in the Buchungen now.
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            await context.Database.ExecuteSqlAsync($"UPDATE core.Buchungen SET ConfirmedAt = {DateTimeOffset.UtcNow.AddDays(-1)} WHERE Id = {ids[1]}");
        }

        var (late, lateProblem, _) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/unconfirm", new { vorschlaege = new[] { new { id = ids[1], version = versions[ids[1]] } } }));

        Assert.AreEqual(HttpStatusCode.Conflict, byOther, "Another person's confirmation is not undone by somebody else.");
        Assert.AreEqual(HttpStatusCode.Conflict, ofManual, "A Buchung typed by hand never becomes a Vorschlag.");
        Assert.AreEqual("Vorschlag", undone[0].GetProperty("buchung").GetProperty("status").GetString());
        Assert.AreEqual(JsonValueKind.Null, undone[0].GetProperty("buchung").GetProperty("confirmedAt").ValueKind);
        Assert.AreEqual(Uebernahme, undone[0].GetProperty("bezeichnung").GetString());
        CollectionAssert.AreEqual(new[] { ids[0] }, (await ListAsync(books)).Select(entry => entry.GetProperty("buchung").GetProperty("id").GetGuid()).ToArray());
        Assert.AreEqual(HttpStatusCode.Conflict, late);
        StringAssert.Contains(lateProblem.Detail, "in der Buchungsliste geändert oder gelöscht");
    }

    [TestMethod]
    public async Task Reject_DeletesTheVorschlag_ItsBelegReturnsToTheBelegpruefung_AndUndoBringsItBackAsAVorschlag()
    {
        var (otherClient, other) = await s_factory.SignInNewUserAsync();
        using var otherPerson = otherClient;
        using var books = await NewBooksAsync(alsoFor: other);
        var belegId = await UploadAsync(books, TestFiles.Pdf("Wartung Wechselrichter"), "Wartung.pdf");
        var id = await ProposeOneAsync(books, Rechnung(books), [belegId]);
        var eingang = await ListAsync(books);
        var belegVorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{belegId}");

        var rejected = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/reject", new { vorschlaege = new[] { new { id, version = Version(eingang, id) } } }));
        var belegNachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{belegId}");
        var zurueck = rejected[0].GetProperty("buchung");

        // The client hands the Vorschlag back as it got it; origin and label it may not choose.
        var wiederherstellen = new
        {
            vorschlaege = new[]
            {
                new
                {
                    id,
                    buchung = new
                    {
                        art = zurueck.GetProperty("art").GetString(),
                        geschaeftspartnerId = zurueck.GetProperty("geschaeftspartnerId").GetGuid(),
                        belegnummer = zurueck.GetProperty("belegnummer").GetString(),
                        belegdatum = zurueck.GetProperty("belegdatum").GetString(),
                        zahlungsdatum = zurueck.GetProperty("zahlungsdatum").GetString(),
                        zahlungsweg = zurueck.GetProperty("zahlungsweg").GetString(),
                        herkunft = "Manuell",
                        positionen = zurueck.GetProperty("positionen"),
                    },
                    belegIds = zurueck.GetProperty("belegIds"),
                },
            },
        };
        var (byOther, _, _) = await ProblemAsync(await otherPerson.PostAsJsonAsync($"{books.Vorschlaege}/restore", wiederherstellen));
        var (neverRejected, _, _) = await ProblemAsync(await books.Client.PostAsJsonAsync(
            $"{books.Vorschlaege}/restore",
            new { vorschlaege = new[] { new { id = Guid.CreateVersion7(), wiederherstellen.vorschlaege[0].buchung, belegIds = Array.Empty<Guid>() } } }));
        var restored = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/restore", wiederherstellen));
        var (twice, _, _) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/restore", wiederherstellen));
        var belegWieder = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{belegId}");

        Assert.AreEqual("Zugeordnet", belegVorher.GetProperty("zustand").GetString(), "A Beleg that came with a Vorschlag waits in the Eingang, not in the Belegprüfung.");
        Assert.AreEqual(id, zurueck.GetProperty("id").GetGuid());
        CollectionAssert.AreEqual(new[] { belegId }, zurueck.GetProperty("belegIds").EnumerateArray().Select(entry => entry.GetGuid()).ToArray());
        Assert.AreEqual("Offen", belegNachher.GetProperty("zustand").GetString(), "The document is not lost with the Vorschlag.");
        Assert.AreEqual(HttpStatusCode.Conflict, byOther, "Only the person who rejected it undoes it.");
        Assert.AreEqual(HttpStatusCode.Conflict, neverRejected, "Restore makes no Vorschlag out of nothing.");
        var wieder = restored[0];
        Assert.AreEqual(id, wieder.GetProperty("buchung").GetProperty("id").GetGuid());
        Assert.AreEqual("Vorschlag", wieder.GetProperty("buchung").GetProperty("status").GetString(), "What comes back is a Vorschlag, never a Buchung.");
        Assert.AreEqual("Uebernahme", wieder.GetProperty("buchung").GetProperty("herkunft").GetString(), "Origin from the change log, not from the client.");
        Assert.AreEqual(Uebernahme, wieder.GetProperty("bezeichnung").GetString());
        Assert.AreEqual(Find(eingang, id).GetProperty("eingegangenAm").GetDateTimeOffset(), wieder.GetProperty("eingegangenAm").GetDateTimeOffset());
        Assert.AreEqual(HttpStatusCode.Conflict, twice);
        Assert.AreEqual(id, belegWieder.GetProperty("buchungId").GetGuid());
    }

    [TestMethod]
    public async Task ChangeLog_NamesWhoConfirmedRejectedAndRestored()
    {
        using var books = await NewBooksAsync();
        var ids = (await ProposeAsync(books, new VorschlagEingabe(Rechnung(books, "RE-1")), new VorschlagEingabe(Rechnung(books, "RE-2")))).Ids;
        var eingang = await ListAsync(books);
        await OkAsync(await ConfirmAsync(books, new { id = ids[0], version = Version(eingang, ids[0]) }));
        await OkAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/reject", new { vorschlaege = new[] { new { id = ids[1], version = Version(eingang, ids[1]) } } }));

        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var keys = ids.Select(id => id.ToString()).ToList();
        var entries = await context.AuditEntries.AsNoTracking().Where(entry => entry.EntityType == nameof(Buchung) && keys.Contains(entry.EntityId)).OrderBy(entry => entry.Id).ToListAsync();

        var created = entries.Where(entry => entry.Action == AuditAction.Created).ToList();
        var confirmation = entries.Single(entry => entry.EntityId == keys[0] && entry.Action == AuditAction.Changed);
        var rejection = entries.Single(entry => entry.EntityId == keys[1] && entry.Action == AuditAction.Deleted);
        Assert.HasCount(2, created);
        Assert.IsTrue(created.All(entry => entry.ActorKind == AuditActorKind.System), "The importer handed them in, no person.");
        Assert.AreEqual(books.User.Id, confirmation.ActorId);
        Assert.IsTrue(confirmation.Changes.Any(change => change is { Field: "Status", Before: "Vorschlag", After: "Geprueft" }));
        Assert.IsTrue(confirmation.Changes.Any(change => change.Field == "ConfirmedBy" && change.After == books.User.Id.ToString()));
        Assert.AreEqual(books.User.Id, rejection.ActorId);
        Assert.IsTrue(rejection.Changes.Any(change => change is { Field: "Urheber", Before: Uebernahme }), "The change log keeps the rejected Vorschlag.");
    }

    [TestMethod]
    public async Task Eingang_IsClosedToOtherMandanten_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Rechnung(books));
        var version = Version(await ListAsync(books), id);
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using (await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword))
        {
        }

        var auswahl = new { vorschlaege = new[] { new { id, version } } };
        var steps = new (HttpMethod Method, string Route, object? Body)[]
        {
            (HttpMethod.Get, "vorschlaege", null),
            (HttpMethod.Get, $"vorschlaege/{id}", null),
            (HttpMethod.Put, $"vorschlaege/{id}", new { art = "Ausgabe", version }),
            (HttpMethod.Post, "vorschlaege/confirm", auswahl),
            (HttpMethod.Post, "vorschlaege/reject", auswahl),
            (HttpMethod.Post, "vorschlaege/unconfirm", auswahl),
            (HttpMethod.Post, "vorschlaege/restore", new { vorschlaege = new[] { new { id } } }),
        };

        foreach (var (method, route, body) in steps)
        {
            foreach (var (caller, path, expected, who) in new[]
            {
                (admin, books.Path, HttpStatusCode.NotFound, "an administrator without access"),
                (fremd.Client, books.Path, HttpStatusCode.NotFound, "a person of another Mandant"),
                (passwordOnly, books.Path, HttpStatusCode.Forbidden, "a session without second factor"),
                (anonymous, books.Path, HttpStatusCode.Unauthorized, "no session"),
            })
            {
                using var request = new HttpRequestMessage(method, $"{path}/{route}") { Content = body is null ? null : JsonContent.Create(body) };
                using var response = await caller.SendAsync(request);
                Assert.AreEqual(expected, response.StatusCode, $"{method} {route} by {who}");
            }

            // The other Mandant's own address does not find it either.
            if (route.Contains(id.ToString(), StringComparison.Ordinal) && method == HttpMethod.Get)
            {
                using var own = await fremd.Client.GetAsync($"{fremd.Path}/{route}");
                Assert.AreEqual(HttpStatusCode.NotFound, own.StatusCode);
            }
        }

        using var confirmInOwn = await fremd.Client.PostAsJsonAsync($"{fremd.Vorschlaege}/confirm", auswahl);
        Assert.AreEqual(HttpStatusCode.NotFound, confirmInOwn.StatusCode, "Another Mandant's Vorschlag is not found through one's own Mandant.");
        Assert.HasCount(1, await ListAsync(books), "Nothing changed.");
        Assert.AreEqual("Vorschlag", Find(await ListAsync(books), id).GetProperty("buchung").GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Selection_MustNameEachOnceAndNotTooMany()
    {
        using var books = await NewBooksAsync();
        var id = await ProposeOneAsync(books, Rechnung(books));

        var (empty, _, emptyErrors) = await ProblemAsync(await books.Client.PostAsJsonAsync($"{books.Vorschlaege}/confirm", new { vorschlaege = Array.Empty<object>() }));
        var (twice, _, _) = await ProblemAsync(await ConfirmAsync(books, new { id, version = 0 }, new { id, version = 0 }));
        var (tooMany, _, _) = await ProblemAsync(await ConfirmAsync(books, Enumerable.Range(0, IVorschlagService.MaxJeSchritt + 1).Select(_ => (object)new { id = Guid.CreateVersion7(), version = 0 }).ToArray()));

        Assert.AreEqual(HttpStatusCode.BadRequest, empty);
        Assert.IsTrue(emptyErrors.ContainsKey("vorschlaege"));
        Assert.AreEqual(HttpStatusCode.BadRequest, twice);
        Assert.AreEqual(HttpStatusCode.BadRequest, tooMany);
    }

    [TestMethod]
    public async Task DemoMode_ShowsTheVorschlaegeOfThePrototype_InTheEingangOfSonnenstrom()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var own = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");

        var alle = (await demo.GetFromJsonAsync<JsonElement[]>($"/api/mandanten/{sonnenstrom.Id}/vorschlaege"))!;
        var eingang = alle.Where(entry => entry.GetProperty("buchung").GetProperty("herkunft").GetString() == "Uebernahme").ToList();
        JsonElement Mit(string belegnummer) => eingang.Single(entry => entry.GetProperty("buchung").GetProperty("belegnummer").GetString() == belegnummer);

        // Six of the prototype, and the grid bill of November that shows the Prüflauf an amount in cent typed as euro;
        // besides them only what the recognition read from the Belege the demo fetched from its mailbox.
        Assert.HasCount(7, eingang);
        Assert.IsTrue(alle.Except(eingang).All(entry => entry.GetProperty("buchung").GetProperty("herkunft").GetString() == "Erkennung"));
        Assert.HasCount(1, Mit("GS-2026-10-0077").GetProperty("buchung").GetProperty("belegIds").EnumerateArray().ToList(), "The credit note with its document.");
        Assert.IsEmpty(Mit("GS-2026-10-0078").GetProperty("dubletten").EnumerateArray().ToList());
        Assert.IsNotEmpty(Mit("RE-2026-0262").GetProperty("dubletten").EnumerateArray().ToList(), "Booked already in October.");
        var spaet = Mit("EP-2026-117");
        Assert.IsFalse(spaet.GetProperty("buchung").GetProperty("gesperrt").GetBoolean(), "An Ausgabe of the reported third quarter is not locked: it counts there, as a difference to the report.");
        Assert.AreEqual("3. Quartal 2026", spaet.GetProperty("zeitraum").GetString());
        Assert.AreEqual("3. Quartal 2026", spaet.GetProperty("buchung").GetProperty("gemeldetIn").GetString());
        Assert.AreEqual(JsonValueKind.Null, spaet.GetProperty("buchung").GetProperty("nachgeholtIn").ValueKind);
        Assert.IsFalse(Mit("NB-2026-30418").GetProperty("buchung").GetProperty("gesperrt").GetBoolean());
    }

    private static async Task<Guid> UploadAsync(Books books, byte[] content, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        using var response = await books.Client.PostAsync($"{books.Path}/belege", form);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("beleg").GetProperty("id").GetGuid();
    }
}
