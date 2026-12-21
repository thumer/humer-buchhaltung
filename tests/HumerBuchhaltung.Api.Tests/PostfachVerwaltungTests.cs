using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The administrator's part of the Postfachimport through the API: connecting mailboxes, disconnecting them, and which
/// folder belongs to which Mandant. The mailboxes, the sign-in and the secret store are the fakes of
/// <see cref="PostfachFakes"/>; the sign-in is wrapped so a test can let the secret store fail.
/// </summary>
/// <remarks>
/// The tests share one application and its two invented accounts, so they run one after the other; each brings its own
/// Mandanten and folders and connects what it needs itself.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class PostfachVerwaltungTests
{
    private const string Basis = "/api/admin/postfach";
    private const string Abschluss = Basis + "/verbindungen/abschluss";
    private const string MicrosoftKonto = "belege@example.invalid";

    private static readonly CapturingLoggerProvider s_logs = new();
    private static readonly PostfachFakes s_fakes = new();
    private static readonly SchaltbaresModell s_modell = new();
    private static StoerbareAnmeldung s_anmeldung = null!;
    private static ApiFactory s_factory = null!;

    private sealed record AnbieterRow(string Anbieter, string Name, bool Eingerichtet);

    private sealed record VerbindungRow(
        Guid Id,
        string Anbieter,
        string AnbieterName,
        string Konto,
        string Stand,
        string StandText,
        string? Hinweis,
        DateTimeOffset VerbundenAm,
        DateTimeOffset? GetrenntAm,
        DateTimeOffset? LetzterErfolgAm,
        int Ordner);

    private sealed record OrdnerRow(Guid Id, Guid VerbindungId, string Konto, string Pfad, DateOnly AbholenAb, DateTimeOffset? LetzterAbrufAm, string? Hinweis);

    private sealed record MandantRow(Guid MandantId, string Name, OrdnerRow[] Ordner);

    private sealed record SammelordnerMandantRow(Guid MandantId, string Name);

    private sealed record SammelordnerRow(
        Guid Id,
        Guid VerbindungId,
        string OrdnerKennung,
        string Konto,
        string Pfad,
        DateOnly AbholenAb,
        DateTimeOffset? LetzterAbrufAm,
        string? Hinweis,
        SammelordnerMandantRow[] Mandanten,
        int Wartend);

    private sealed record UebersichtBody(
        bool Verfuegbar,
        string? Hinweis,
        int AbholenAlleMinuten,
        bool Gestoert,
        AnbieterRow[] Anbieter,
        VerbindungRow[] Verbindungen,
        MandantRow[] Mandanten,
        SammelordnerRow[] Sammelordner,
        bool SammelordnerMoeglich,
        string? SammelordnerHinweis);

    private sealed record WahlRow(string Kennung, string Pfad, Guid? MandantId, string? MandantName, bool Gemeinsam);

    private sealed record BeginnBody(string Adresse);

    private sealed record CreatedMandant(Guid Id, string Name);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(string ActorKind, string ActorName, string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries, long? Next);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        // As talkative as the framework can be: whatever it writes must not name an account, a folder, a state or a code.
        // No fetch in the background: these tests look at the administration only.
        s_factory = new ApiFactory(("Logging:LogLevel:Microsoft.AspNetCore", "Trace"), ("Postfach:AbholenAlleMinuten", "0"))
        {
            ConfigureTestServices = services =>
            {
                s_fakes.Register(services);
                s_anmeldung = new StoerbareAnmeldung(s_fakes.Anmeldung);
                services.RemoveAll<IPostfachAnmeldung>();
                services.AddSingleton<IPostfachAnmeldung>(s_anmeldung);
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, s_modell);
                services.AddLogging(logging => logging
                    .AddProvider(s_logs)
                    .SetMinimumLevel(LogLevel.Trace)
                    .AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestCleanup]
    public void Reset()
    {
        s_anmeldung.SpeicherFaelltBeimUebernehmen = false;
        s_anmeldung.SpeicherFaelltBeimVergessen = false;
        s_modell.IsAvailable = true;
    }

    private static async Task<HttpClient> AdminAsync() => (await s_factory.SignInNewUserAsync(isAdmin: true)).Client;

    private static async Task<CreatedMandant> MandantAsync(HttpClient admin, string name)
    {
        using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = $"{name} {Guid.NewGuid():N}"[..40], type = "Einzelunternehmen" });
        Assert.AreEqual(HttpStatusCode.OK, create.StatusCode);
        return (await create.Content.ReadFromJsonAsync<CreatedMandant>())!;
    }

    /// <summary>A new folder in the Microsoft mailbox, with a path no other test uses.</summary>
    private static (string Kennung, string Pfad) NeuerOrdner(string name = "Belege")
    {
        var kennung = $"AAMk-{Guid.NewGuid():N}";
        var pfad = $"Posteingang/{name}-{Guid.NewGuid():N}"[..40];
        s_fakes.Microsoft.Ordner(kennung, pfad);
        return (kennung, pfad);
    }

    private static async Task<string> BeginnenAsync(HttpClient admin, string anbieter = "Microsoft")
    {
        using var antwort = await admin.PostAsJsonAsync($"{Basis}/verbindungen", new { anbieter });
        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
        var adresse = (await antwort.Content.ReadFromJsonAsync<BeginnBody>())!.Adresse;
        const string marke = "state=";
        return adresse[(adresse.IndexOf(marke, StringComparison.Ordinal) + marke.Length)..];
    }

    private static async Task<VerbindungRow> VerbindenAsync(HttpClient admin, string anbieter = "Microsoft")
    {
        var state = await BeginnenAsync(admin, anbieter);
        using var antwort = await admin.PostAsJsonAsync(Abschluss, new { state, code = FakePostfachAnmeldung.GueltigerCode });
        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode, await antwort.Content.ReadAsStringAsync());
        return (await antwort.Content.ReadFromJsonAsync<VerbindungRow>())!;
    }

    private static async Task<UebersichtBody> UebersichtAsync(HttpClient admin) => (await admin.GetFromJsonAsync<UebersichtBody>(Basis))!;

    private static Task<HttpResponseMessage> ZuordnenAsync(HttpClient admin, Guid mandantId, Guid verbindungId, string? ordnerKennung, DateOnly? abholenAb = null) =>
        admin.PutAsJsonAsync($"{Basis}/mandanten/{mandantId}/ordner", new { verbindungId, ordnerKennung, abholenAb });

    private static async Task<OrdnerRow> ZugeordnetAsync(HttpClient admin, Guid mandantId, Guid verbindungId, string ordnerKennung, DateOnly? abholenAb = null)
    {
        using var antwort = await ZuordnenAsync(admin, mandantId, verbindungId, ordnerKennung, abholenAb);
        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode, await antwort.Content.ReadAsStringAsync());
        return (await antwort.Content.ReadFromJsonAsync<OrdnerRow>())!;
    }

    /// <summary>The status code and the reason (<c>grund</c>) of a refusal.</summary>
    private static async Task<(HttpStatusCode Status, string? Grund, string? Detail)> AbgelehntAsync(HttpResponseMessage antwort)
    {
        var body = await antwort.Content.ReadFromJsonAsync<JsonElement>();
        return (
            antwort.StatusCode,
            body.TryGetProperty("grund", out var grund) ? grund.GetString() : null,
            body.TryGetProperty("detail", out var detail) ? detail.GetString() : null);
    }

    private static async Task<(HttpStatusCode Status, string? Grund)> StatusUndGrundAsync(HttpResponseMessage antwort)
    {
        var (status, grund, _) = await AbgelehntAsync(antwort);
        return (status, grund);
    }

    private static DateOnly HeuteInWien() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna")).DateTime);

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> AlleRouten()
    {
        var id = Guid.NewGuid();
        yield return (HttpMethod.Get, Basis, null);
        yield return (HttpMethod.Post, $"{Basis}/verbindungen", new { anbieter = "Microsoft" });
        yield return (HttpMethod.Post, Abschluss, new { state = "irgendwas", code = "irgendwas" });
        yield return (HttpMethod.Delete, $"{Basis}/verbindungen/{id}", null);
        yield return (HttpMethod.Get, $"{Basis}/verbindungen/{id}/ordner", null);
        yield return (HttpMethod.Put, $"{Basis}/mandanten/{id}/ordner", new { verbindungId = id, ordnerKennung = "ordner" });
        yield return (HttpMethod.Delete, $"{Basis}/mandanten/{id}/ordner/{id}", null);
        yield return (HttpMethod.Put, $"{Basis}/sammelordner", new { verbindungId = id, ordnerKennung = "ordner", mandantIds = new[] { id } });
        yield return (HttpMethod.Delete, $"{Basis}/sammelordner/{id}", null);
    }

    private static async Task<HttpStatusCode> SendenAsync(HttpClient client, (HttpMethod Method, string Path, object? Body) route)
    {
        using var request = new HttpRequestMessage(route.Method, route.Path) { Content = route.Body is null ? null : JsonContent.Create(route.Body) };
        using var antwort = await client.SendAsync(request);
        return antwort.StatusCode;
    }

    [TestMethod]
    public async Task EveryRoute_RefusesSomeoneWhoIsNoAdministrator_AndSomeoneSignedOut()
    {
        var (person, _) = await s_factory.SignInNewUserAsync();
        using var angemeldet = person;
        using var abgemeldet = s_factory.CreateWebClient();
        var tokens = s_fakes.Geheimnisse.Werte.Count;

        foreach (var route in AlleRouten())
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, await SendenAsync(angemeldet, route), $"{route.Method} {route.Path} as a person without the administrator right");
            Assert.AreEqual(HttpStatusCode.Unauthorized, await SendenAsync(abgemeldet, route), $"{route.Method} {route.Path} signed out");
        }

        Assert.AreEqual(tokens, s_fakes.Geheimnisse.Werte.Count, "A refused request reached the secret store.");
    }

    [TestMethod]
    public async Task Uebersicht_ShowsSetupConnectionsAndEveryMandant_ButNoMail()
    {
        using var admin = await AdminAsync();
        var ohneOrdner = await MandantAsync(admin, "Muster ohne Ordner");
        var mitOrdner = await MandantAsync(admin, "Muster mit Ordner");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner();
        var betreff = $"Rechnung Beispiel {Guid.NewGuid():N}";
        s_fakes.Microsoft.Legen(kennung, new FakeNachricht($"mail-{Guid.NewGuid():N}", DateTimeOffset.UtcNow, "lieferant@example.invalid", betreff, []));
        await ZugeordnetAsync(admin, mitOrdner.Id, verbindung.Id, kennung);

        using var antwort = await admin.GetAsync(Basis);
        var text = await antwort.Content.ReadAsStringAsync();
        var uebersicht = (await antwort.Content.ReadFromJsonAsync<UebersichtBody>())!;

        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
        Assert.IsTrue(uebersicht.Verfuegbar);
        Assert.IsNull(uebersicht.Hinweis);
        Assert.AreEqual(0, uebersicht.AbholenAlleMinuten, "The overview does not show the configured interval (switched off for these tests).");
        CollectionAssert.AreEqual(new[] { "Microsoft", "Google" }, uebersicht.Anbieter.Select(anbieter => anbieter.Name).ToArray());
        Assert.IsTrue(uebersicht.Anbieter.All(anbieter => anbieter.Eingerichtet));
        var gezeigt = uebersicht.Verbindungen.Single(candidate => candidate.Id == verbindung.Id);
        Assert.AreEqual("Verbunden", gezeigt.Stand);
        Assert.AreEqual("Verbunden", gezeigt.StandText);
        Assert.AreEqual(MicrosoftKonto, gezeigt.Konto);
        Assert.IsGreaterThanOrEqualTo(1, gezeigt.Ordner);
        Assert.IsEmpty(uebersicht.Mandanten.Single(mandant => mandant.MandantId == ohneOrdner.Id).Ordner, "A Mandant without a folder is listed too.");
        var ordner = uebersicht.Mandanten.Single(mandant => mandant.MandantId == mitOrdner.Id).Ordner.Single();
        Assert.AreEqual(pfad, ordner.Pfad);
        Assert.AreEqual(MicrosoftKonto, ordner.Konto);
        Assert.DoesNotContain(betreff, text, "The administration shows a subject.");
        Assert.DoesNotContain("lieferant@example.invalid", text, "The administration shows a sender.");
        Assert.DoesNotContain("betreff", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("absender", text, StringComparison.OrdinalIgnoreCase);
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Any(aufruf => aufruf.StartsWith("Nachricht", StringComparison.Ordinal)), "The administration read mails.");
    }

    [TestMethod]
    public async Task Verbinden_StoresTheToken_AndCreatesTheConnection()
    {
        using var admin = await AdminAsync();

        var verbindung = await VerbindenAsync(admin);

        Assert.AreEqual("Microsoft", verbindung.Anbieter);
        Assert.AreEqual(MicrosoftKonto, verbindung.Konto);
        Assert.AreEqual("Verbunden", verbindung.Stand);
        Assert.IsNull(verbindung.Hinweis);
        Assert.IsTrue(s_fakes.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(verbindung.Id)), "The token is not in the secret store.");
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var gespeichert = await context.Set<PostfachVerbindung>().SingleAsync(candidate => candidate.Id == verbindung.Id);
        Assert.AreEqual("konto-1", gespeichert.KontoKennung);
        Assert.AreEqual(PostfachStand.Verbunden, gespeichert.Stand);
    }

    [TestMethod]
    public async Task Verbinden_SameAccountAgain_ContinuesTheConnectionWithItsFolders()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster erneut");
        var erste = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();
        var ordner = await ZugeordnetAsync(admin, mandant.Id, erste.Id, kennung);

        var zweite = await VerbindenAsync(admin);

        Assert.AreEqual(erste.Id, zweite.Id, "Connecting the same account again made a second connection.");
        var uebersicht = await UebersichtAsync(admin);
        Assert.ContainsSingle(uebersicht.Verbindungen.Where(verbindung => verbindung.Konto == MicrosoftKonto));
        Assert.AreEqual(ordner.Id, uebersicht.Mandanten.Single(candidate => candidate.MandantId == mandant.Id).Ordner.Single().Id);
    }

    [TestMethod]
    public async Task Abschluss_RefusesAForeignAnUnknownAnIncompleteSignIn_AndAWrongCode()
    {
        using var admin = await AdminAsync();
        using var anderer = await AdminAsync();
        var state = await BeginnenAsync(admin);

        using var fremd = await anderer.PostAsJsonAsync(Abschluss, new { state, code = FakePostfachAnmeldung.GueltigerCode });
        using var unbekannt = await admin.PostAsJsonAsync(Abschluss, new { state = Guid.NewGuid().ToString("N"), code = FakePostfachAnmeldung.GueltigerCode });
        using var ohneCode = await admin.PostAsJsonAsync(Abschluss, new { state });
        using var falsch = await admin.PostAsJsonAsync(Abschluss, new { state, code = "falscher-code" });
        using var danach = await admin.PostAsJsonAsync(Abschluss, new { state, code = FakePostfachAnmeldung.GueltigerCode });

        Assert.AreEqual((HttpStatusCode.Conflict, "AnmeldungAbgelaufen"), await StatusUndGrundAsync(fremd));
        Assert.AreEqual((HttpStatusCode.Conflict, "AnmeldungAbgelaufen"), await StatusUndGrundAsync(unbekannt));
        Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), await StatusUndGrundAsync(ohneCode));
        var abgelehnt = await AbgelehntAsync(falsch);
        Assert.AreEqual((HttpStatusCode.Conflict, "AnmeldungAbgelehnt"), (abgelehnt.Status, abgelehnt.Grund));
        Assert.Contains("noch einmal", abgelehnt.Detail!);
        Assert.AreEqual((HttpStatusCode.Conflict, "AnmeldungAbgelaufen"), await StatusUndGrundAsync(danach), "A sign-in is used once, also when its code was wrong.");
    }

    [TestMethod]
    public async Task Beginnen_WithAProviderThatIsNotSetUp_IsRefused()
    {
        using var admin = await AdminAsync();
        s_fakes.Anmeldung.Eingerichtet = [PostfachAnbieter.Microsoft];
        try
        {
            using var google = await admin.PostAsJsonAsync($"{Basis}/verbindungen", new { anbieter = "Google" });
            using var ohne = await admin.PostAsJsonAsync($"{Basis}/verbindungen", new { });
            var uebersicht = await UebersichtAsync(admin);

            Assert.AreEqual((HttpStatusCode.Conflict, "NichtEingerichtet"), await StatusUndGrundAsync(google));
            Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), await StatusUndGrundAsync(ohne));
            Assert.IsFalse(uebersicht.Anbieter.Single(anbieter => anbieter.Anbieter == "Google").Eingerichtet);
            Assert.IsTrue(uebersicht.Verfuegbar);
        }
        finally
        {
            s_fakes.Anmeldung.Eingerichtet = [PostfachAnbieter.Microsoft, PostfachAnbieter.Google];
        }
    }

    [TestMethod]
    public async Task Verbinden_WhenTheTokenCannotBeStored_LeavesNothingConnected()
    {
        using var admin = await AdminAsync();
        await TrennenFallsVerbundenAsync(admin, "Google");
        var vorher = (await UebersichtAsync(admin)).Verbindungen.Where(verbindung => verbindung.Anbieter == "Google").ToList();
        var state = await BeginnenAsync(admin, "Google");
        s_anmeldung.SpeicherFaelltBeimUebernehmen = true;

        using var antwort = await admin.PostAsJsonAsync(Abschluss, new { state, code = FakePostfachAnmeldung.GueltigerCode });

        Assert.AreEqual((HttpStatusCode.ServiceUnavailable, "NichtErreichbar"), await StatusUndGrundAsync(antwort));
        var nachher = (await UebersichtAsync(admin)).Verbindungen.Where(verbindung => verbindung.Anbieter == "Google").ToList();
        Assert.AreEqual(vorher.Count, nachher.Count, "A connection was created although its token was not stored.");
        Assert.IsFalse(nachher.Any(verbindung => verbindung.Stand == "Verbunden"), "A connection claims to be connected without a token.");
    }

    [TestMethod]
    public async Task Trennen_RemovesTheToken_KeepsTheFolders_AndNothingIsConnectedAnyMore()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Trennen");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();
        var ordner = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);

        using var antwort = await admin.DeleteAsync($"{Basis}/verbindungen/{verbindung.Id}");
        var getrennt = (await antwort.Content.ReadFromJsonAsync<VerbindungRow>())!;
        var uebersicht = await UebersichtAsync(admin);
        using var liste = await admin.GetAsync($"{Basis}/verbindungen/{verbindung.Id}/ordner");
        using var zuordnen = await ZuordnenAsync(admin, mandant.Id, verbindung.Id, kennung);

        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
        Assert.AreEqual("Getrennt", getrennt.Stand);
        Assert.IsNotNull(getrennt.GetrenntAm);
        Assert.IsFalse(s_fakes.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(verbindung.Id)), "The token is still in the secret store.");
        Assert.IsFalse(uebersicht.Verbindungen.Any(candidate => candidate.Id == verbindung.Id && candidate.Stand == "Verbunden"));
        Assert.AreEqual(ordner.Id, uebersicht.Mandanten.Single(candidate => candidate.MandantId == mandant.Id).Ordner.Single().Id, "Disconnecting released the folder.");
        Assert.AreEqual((HttpStatusCode.Conflict, "NichtVerbunden"), await StatusUndGrundAsync(liste));
        Assert.AreEqual((HttpStatusCode.Conflict, "NichtVerbunden"), await StatusUndGrundAsync(zuordnen));

        var wieder = await VerbindenAsync(admin);
        Assert.AreEqual(verbindung.Id, wieder.Id, "Connecting the account again does not continue its connection.");
        Assert.AreEqual("Verbunden", wieder.Stand);
        Assert.IsNull(wieder.GetrenntAm);
    }

    [TestMethod]
    public async Task Trennen_WhenTheSecretStoreFails_KeepsTheConnectionAndItsToken()
    {
        using var admin = await AdminAsync();
        var verbindung = await VerbindenAsync(admin);
        s_anmeldung.SpeicherFaelltBeimVergessen = true;

        using var antwort = await admin.DeleteAsync($"{Basis}/verbindungen/{verbindung.Id}");

        Assert.AreEqual((HttpStatusCode.ServiceUnavailable, "NichtErreichbar"), await StatusUndGrundAsync(antwort));
        Assert.AreEqual("Verbunden", (await UebersichtAsync(admin)).Verbindungen.Single(candidate => candidate.Id == verbindung.Id).Stand);
        Assert.IsTrue(s_fakes.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(verbindung.Id)));
    }

    [TestMethod]
    public async Task Trennen_UnknownConnection_IsNotFound()
    {
        using var admin = await AdminAsync();

        using var antwort = await admin.DeleteAsync($"{Basis}/verbindungen/{Guid.NewGuid()}");

        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(antwort));
    }

    [TestMethod]
    public async Task OrdnerListe_NamesTheMandantThatHasAFolder()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Liste");
        var verbindung = await VerbindenAsync(admin);
        var (vergeben, vergebenPfad) = NeuerOrdner();
        var (frei, freiPfad) = NeuerOrdner();
        await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, vergeben);

        var liste = (await admin.GetFromJsonAsync<WahlRow[]>($"{Basis}/verbindungen/{verbindung.Id}/ordner"))!;

        var eins = liste.Single(eintrag => eintrag.Kennung == vergeben);
        Assert.AreEqual(vergebenPfad, eins.Pfad);
        Assert.AreEqual(mandant.Id, eins.MandantId);
        Assert.AreEqual(mandant.Name, eins.MandantName);
        Assert.AreEqual(new WahlRow(frei, freiPfad, null, null, false), liste.Single(eintrag => eintrag.Kennung == frei));
    }

    [TestMethod]
    public async Task OrdnerListe_WhenTheConsentNoLongerHolds_MarksTheConnectionDisturbed_UntilItIsConnectedAgain()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Gestoert");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();
        var ordner = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);
        s_fakes.Anmeldung.Ungueltig[verbindung.Id] = true;

        using var liste = await admin.GetAsync($"{Basis}/verbindungen/{verbindung.Id}/ordner");
        var gestoert = await UebersichtAsync(admin);
        var wieder = await VerbindenAsync(admin);
        var danach = await UebersichtAsync(admin);

        Assert.AreEqual((HttpStatusCode.Conflict, "NichtVerbunden"), await StatusUndGrundAsync(liste));
        var zeile = gestoert.Verbindungen.Single(candidate => candidate.Id == verbindung.Id);
        Assert.AreEqual("Gestoert", zeile.Stand);
        Assert.AreEqual("Gestört", zeile.StandText);
        Assert.Contains("neu verbinden", zeile.Hinweis!);
        Assert.IsTrue(gestoert.Gestoert, "A disturbed connection with a folder raises no alarm.");
        Assert.AreEqual(verbindung.Id, wieder.Id);
        Assert.AreEqual("Verbunden", wieder.Stand);
        Assert.IsFalse(danach.Gestoert);
        Assert.AreEqual(ordner.Id, danach.Mandanten.Single(candidate => candidate.MandantId == mandant.Id).Ordner.Single().Id);
    }

    [TestMethod]
    public async Task Zuordnen_TakesThePathFromTheMailbox_ChangesTheDay_ReleasesAndContinuesTheRow()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Zuordnen");
        var anderer = await MandantAsync(admin, "Muster Anderer");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner();
        var frueher = HeuteInWien().AddDays(-30);

        var zugeordnet = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);
        var geaendert = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung, frueher);
        using var loesen = await admin.DeleteAsync($"{Basis}/mandanten/{mandant.Id}/ordner/{zugeordnet.Id}");
        var geloest = (await UebersichtAsync(admin)).Mandanten.Single(candidate => candidate.MandantId == mandant.Id);
        var wieder = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung, frueher);
        using var nochmalLoesen = await admin.DeleteAsync($"{Basis}/mandanten/{mandant.Id}/ordner/{wieder.Id}");
        var beimAnderen = await ZugeordnetAsync(admin, anderer.Id, verbindung.Id, kennung);

        Assert.AreEqual(pfad, zugeordnet.Pfad, "The path does not come from the mailbox.");
        Assert.AreEqual(verbindung.Id, zugeordnet.VerbindungId);
        Assert.AreEqual(MicrosoftKonto, zugeordnet.Konto);
        Assert.AreEqual(HeuteInWien(), zugeordnet.AbholenAb, "Without a day, mails are fetched from today on.");
        Assert.AreEqual(zugeordnet.Id, geaendert.Id, "Changing the day made a second row.");
        Assert.AreEqual(frueher, geaendert.AbholenAb);
        Assert.AreEqual(HttpStatusCode.OK, loesen.StatusCode);
        Assert.IsEmpty(geloest.Ordner);
        Assert.AreEqual(zugeordnet.Id, wieder.Id, "Assigning a released folder again to the same Mandant made a second row.");
        Assert.AreEqual(HttpStatusCode.OK, nochmalLoesen.StatusCode);
        Assert.AreNotEqual(zugeordnet.Id, beimAnderen.Id, "Another Mandant took over the row of the first one.");
        Assert.AreEqual(pfad, beimAnderen.Pfad);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var zeilen = await context.Set<PostfachOrdner>().IgnoreQueryFilters().Where(ordner => ordner.OrdnerKennung == kennung).ToListAsync();
        Assert.HasCount(2, zeilen);
        Assert.AreEqual(anderer.Id, zeilen.Single(ordner => ordner.GeloestAm == null).MandantId);
    }

    [TestMethod]
    public async Task Zuordnen_AFolderOfAnotherMandant_IsRefused()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Erster");
        var zweiter = await MandantAsync(admin, "Muster Zweiter");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();
        await ZugeordnetAsync(admin, erster.Id, verbindung.Id, kennung);

        using var antwort = await ZuordnenAsync(admin, zweiter.Id, verbindung.Id, kennung);

        var abgelehnt = await AbgelehntAsync(antwort);
        Assert.AreEqual((HttpStatusCode.Conflict, "OrdnerVergeben"), (abgelehnt.Status, abgelehnt.Grund));
        Assert.Contains("anderen Mandanten", abgelehnt.Detail!);
        Assert.IsEmpty((await UebersichtAsync(admin)).Mandanten.Single(candidate => candidate.MandantId == zweiter.Id).Ordner);
    }

    [TestMethod]
    public async Task Zuordnen_AtTheSameMoment_GivesTheFolderToOneMandantOnly()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Wettlauf A");
        var zweiter = await MandantAsync(admin, "Muster Wettlauf B");
        var verbindung = await VerbindenAsync(admin);

        for (var runde = 0; runde < 5; runde++)
        {
            var (kennung, _) = NeuerOrdner();

            var antworten = await Task.WhenAll(
                ZuordnenAsync(admin, erster.Id, verbindung.Id, kennung),
                ZuordnenAsync(admin, zweiter.Id, verbindung.Id, kennung));

            var codes = antworten.Select(antwort => antwort.StatusCode).OrderBy(code => code).ToArray();
            CollectionAssert.AreEqual(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, codes, $"Round {runde}");
            Assert.AreEqual("OrdnerVergeben", (await AbgelehntAsync(antworten.Single(antwort => antwort.StatusCode == HttpStatusCode.Conflict))).Grund);
            foreach (var antwort in antworten)
            {
                antwort.Dispose();
            }

            await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            Assert.AreEqual(1, await context.Set<PostfachOrdner>().IgnoreQueryFilters().CountAsync(ordner => ordner.OrdnerKennung == kennung && ordner.GeloestAm == null));
        }
    }

    [TestMethod]
    public async Task Zuordnen_RefusesAFutureDay_AnUnknownFolder_AndAnUnknownMandantOrConnection()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Pruefung");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();

        using var zukunft = await ZuordnenAsync(admin, mandant.Id, verbindung.Id, kennung, HeuteInWien().AddDays(2));
        using var leer = await ZuordnenAsync(admin, mandant.Id, verbindung.Id, " ");
        using var unbekannterOrdner = await ZuordnenAsync(admin, mandant.Id, verbindung.Id, $"AAMk-{Guid.NewGuid():N}");
        using var unbekannterMandant = await ZuordnenAsync(admin, Guid.NewGuid(), verbindung.Id, kennung);
        using var unbekannteVerbindung = await ZuordnenAsync(admin, mandant.Id, Guid.NewGuid(), kennung);

        Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), await StatusUndGrundAsync(zukunft));
        Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), await StatusUndGrundAsync(leer));
        Assert.AreEqual((HttpStatusCode.Conflict, "OrdnerNichtGefunden"), await StatusUndGrundAsync(unbekannterOrdner));
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekannterMandant));
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekannteVerbindung));
        Assert.IsEmpty((await UebersichtAsync(admin)).Mandanten.Single(candidate => candidate.MandantId == mandant.Id).Ordner);
    }

    [TestMethod]
    public async Task Loesen_AFolderOfAnotherMandantOrAnUnknownOne_IsNotFound()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Loesen");
        var anderer = await MandantAsync(admin, "Muster Fremd");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner();
        var ordner = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);

        using var fremd = await admin.DeleteAsync($"{Basis}/mandanten/{anderer.Id}/ordner/{ordner.Id}");
        using var unbekannt = await admin.DeleteAsync($"{Basis}/mandanten/{mandant.Id}/ordner/{Guid.NewGuid()}");

        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(fremd));
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekannt));
        Assert.AreEqual(ordner.Id, (await UebersichtAsync(admin)).Mandanten.Single(candidate => candidate.MandantId == mandant.Id).Ordner.Single().Id);
    }

    [TestMethod]
    public async Task ChangeLog_RecordsConnectingAndAssigning_AsAdministrativeEntries()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Protokoll");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner();
        var ordner = await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);
        using var loesen = await admin.DeleteAsync($"{Basis}/mandanten/{mandant.Id}/ordner/{ordner.Id}");

        var protokoll = (await admin.GetFromJsonAsync<AuditPageBody>("/api/admin/audit?take=200"))!.Entries;

        Assert.IsTrue(protokoll.Any(entry => entry.EntityType == "PostfachVerbindung" && entry.EntityLabel == MicrosoftKonto && entry.ActorKind == "User"), "Connecting is not recorded.");
        var eintraege = protokoll.Where(entry => entry.EntityType == "PostfachOrdner" && entry.EntityLabel == pfad).ToList();
        Assert.IsTrue(eintraege.Any(entry => entry.Action == "Created" && entry.Changes.Any(change => change.Field == "AbholenAb")), "Assigning is not recorded.");
        Assert.IsTrue(eintraege.Any(entry => entry.Action == "Changed" && entry.Changes.Any(change => change.Field == "GeloestAm")), "Releasing is not recorded.");
        Assert.IsTrue(eintraege.All(entry => entry.ActorName == "Testperson"));
        Assert.IsFalse(protokoll.Any(entry => entry.Changes.Any(change => change.After?.Contains("refresh-", StringComparison.Ordinal) == true)), "A token reached the change log.");
    }

    [TestMethod]
    public async Task Logs_NameNeitherStateNorCodeNorAccountNorFolder()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Protokollzeilen");
        var falscherCode = $"falscher-code-{Guid.NewGuid():N}";
        var verworfen = await BeginnenAsync(admin);
        using (await admin.PostAsJsonAsync(Abschluss, new { state = verworfen, code = falscherCode }))
        {
        }

        var state = await BeginnenAsync(admin);
        using var abschluss = await admin.PostAsJsonAsync(Abschluss, new { state, code = FakePostfachAnmeldung.GueltigerCode });
        var verbindung = (await abschluss.Content.ReadFromJsonAsync<VerbindungRow>())!;
        var (kennung, pfad) = NeuerOrdner("Protokoll");
        using (await admin.GetAsync($"{Basis}/verbindungen/{verbindung.Id}/ordner"))
        {
        }

        await ZugeordnetAsync(admin, mandant.Id, verbindung.Id, kennung);
        var (gemeinsamKennung, gemeinsamPfad) = NeuerOrdner("Gemeinsam");
        var gemeinsam = await EingerichtetAsync(admin, verbindung.Id, gemeinsamKennung, [mandant.Id]);
        using (await admin.DeleteAsync($"{Basis}/sammelordner/{gemeinsam.Id}"))
        {
        }

        var zeilen = s_logs.Lines.ToArray();

        Assert.IsNotEmpty(zeilen);
        Assert.IsTrue(zeilen.Any(zeile => zeile.Contains(verbindung.Id.ToString(), StringComparison.Ordinal)), "Connecting is not logged by its identifier.");
        Assert.IsTrue(zeilen.Any(zeile => zeile.Contains(gemeinsam.Id.ToString(), StringComparison.Ordinal)), "Setting up a shared folder is not logged by its identifier.");
        string[] geheim = [verworfen, state, falscherCode, FakePostfachAnmeldung.GueltigerCode, MicrosoftKonto, kennung, pfad, gemeinsamKennung, gemeinsamPfad, mandant.Name, $"refresh-{verbindung.Id:N}"];
        foreach (var wert in geheim)
        {
            Assert.IsNull(zeilen.FirstOrDefault(zeile => zeile.Contains(wert, StringComparison.Ordinal)), $"A log line contains a value it must not name.");
        }
    }

    private static Task<HttpResponseMessage> EinrichtenAsync(HttpClient admin, Guid verbindungId, string? ordnerKennung, Guid[] mandantIds, DateOnly? abholenAb = null) =>
        admin.PutAsJsonAsync($"{Basis}/sammelordner", new { verbindungId, ordnerKennung, abholenAb, mandantIds });

    private static async Task<SammelordnerRow> EingerichtetAsync(HttpClient admin, Guid verbindungId, string ordnerKennung, Guid[] mandantIds, DateOnly? abholenAb = null)
    {
        using var antwort = await EinrichtenAsync(admin, verbindungId, ordnerKennung, mandantIds, abholenAb);
        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode, await antwort.Content.ReadAsStringAsync());
        return (await antwort.Content.ReadFromJsonAsync<SammelordnerRow>())!;
    }

    private static async Task<SammelordnerRow?> GezeigterSammelordnerAsync(HttpClient admin, Guid id) =>
        (await UebersichtAsync(admin)).Sammelordner.SingleOrDefault(ordner => ordner.Id == id);

    private static async Task PersonenZuordnenAsync(HttpClient admin, Guid mandantId, params Guid[] userIds)
    {
        using var antwort = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds });
        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
    }

    [TestMethod]
    public async Task Sammelordner_IsSetUpWithItsMandantenInOrder_ChangedReleasedAndContinued()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Gemeinsam Eins");
        var zweiter = await MandantAsync(admin, "Muster Gemeinsam Zwei");
        var dritter = await MandantAsync(admin, "Muster Gemeinsam Drei");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner("Posteingang");
        var frueher = HeuteInWien().AddDays(-10);

        var eingerichtet = await EingerichtetAsync(admin, verbindung.Id, kennung, [zweiter.Id, erster.Id]);
        var gezeigt = await GezeigterSammelordnerAsync(admin, eingerichtet.Id);
        var liste = (await admin.GetFromJsonAsync<WahlRow[]>($"{Basis}/verbindungen/{verbindung.Id}/ordner"))!;
        var geaendert = await EingerichtetAsync(admin, verbindung.Id, kennung, [dritter.Id, zweiter.Id], frueher);
        using var loesen = await admin.DeleteAsync($"{Basis}/sammelordner/{eingerichtet.Id}");
        var geloest = (await loesen.Content.ReadFromJsonAsync<SammelordnerRow>())!;
        var nachLoesen = await GezeigterSammelordnerAsync(admin, eingerichtet.Id);
        var wieder = await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id]);

        Assert.AreEqual(pfad, eingerichtet.Pfad, "The path does not come from the mailbox.");
        Assert.AreEqual(MicrosoftKonto, eingerichtet.Konto);
        Assert.AreEqual(HeuteInWien(), eingerichtet.AbholenAb, "Without a day, mails are looked at from today on.");
        CollectionAssert.AreEqual(new[] { zweiter.Id, erster.Id }, eingerichtet.Mandanten.Select(mandant => mandant.MandantId).ToArray(), "The order of the Mandanten is not kept.");
        CollectionAssert.AreEqual(new[] { zweiter.Name, erster.Name }, eingerichtet.Mandanten.Select(mandant => mandant.Name).ToArray());
        Assert.AreEqual(0, eingerichtet.Wartend);
        Assert.IsNotNull(gezeigt, "The overview does not show the shared folder.");
        Assert.AreEqual((verbindung.Id, pfad, eingerichtet.AbholenAb), (gezeigt.VerbindungId, gezeigt.Pfad, gezeigt.AbholenAb));
        CollectionAssert.AreEqual(eingerichtet.Mandanten, gezeigt.Mandanten, "The overview shows other Mandanten than were set up.");
        var wahl = liste.Single(eintrag => eintrag.Kennung == kennung);
        Assert.IsTrue(wahl.Gemeinsam);
        Assert.IsNull(wahl.MandantId);
        Assert.IsNull(wahl.MandantName);
        Assert.AreEqual(eingerichtet.Id, geaendert.Id, "Changing the Mandanten made a second shared folder.");
        Assert.AreEqual(frueher, geaendert.AbholenAb);
        CollectionAssert.AreEqual(new[] { dritter.Id, zweiter.Id }, geaendert.Mandanten.Select(mandant => mandant.MandantId).ToArray());
        Assert.AreEqual(HttpStatusCode.OK, loesen.StatusCode);
        Assert.AreEqual(eingerichtet.Id, geloest.Id);
        Assert.IsNull(nachLoesen, "A released shared folder is still shown.");
        Assert.AreEqual(eingerichtet.Id, wieder.Id, "Setting a released shared folder up again made a second row.");
        CollectionAssert.AreEqual(new[] { erster.Id }, wieder.Mandanten.Select(mandant => mandant.MandantId).ToArray());
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.AreEqual(1, await context.Set<PostfachSammelordner>().CountAsync(ordner => ordner.OrdnerKennung == kennung));
        Assert.AreEqual(1, await context.Set<PostfachSammelordnerMandant>().CountAsync(mandant => mandant.SammelordnerId == eingerichtet.Id));
    }

    [TestMethod]
    public async Task Sammelordner_IsRefused_WithoutLanguageModel_MandantFolderDayOrConnection()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Gemeinsam Pruefung");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner("Pruefung");

        s_modell.IsAvailable = false;
        var ohneModellUebersicht = await UebersichtAsync(admin);
        using var ohneModell = await EinrichtenAsync(admin, verbindung.Id, kennung, [mandant.Id]);
        s_modell.IsAvailable = true;
        var mitModellUebersicht = await UebersichtAsync(admin);
        using var ohneMandant = await EinrichtenAsync(admin, verbindung.Id, kennung, []);
        using var unbekannterMandant = await EinrichtenAsync(admin, verbindung.Id, kennung, [mandant.Id, Guid.NewGuid()]);
        using var zukunft = await EinrichtenAsync(admin, verbindung.Id, kennung, [mandant.Id], HeuteInWien().AddDays(2));
        using var unbekannterOrdner = await EinrichtenAsync(admin, verbindung.Id, $"AAMk-{Guid.NewGuid():N}", [mandant.Id]);
        using var unbekannteVerbindung = await EinrichtenAsync(admin, Guid.NewGuid(), kennung, [mandant.Id]);
        using var unbekanntLoesen = await admin.DeleteAsync($"{Basis}/sammelordner/{Guid.NewGuid()}");

        Assert.IsFalse(ohneModellUebersicht.SammelordnerMoeglich);
        Assert.Contains("Sprachmodell", ohneModellUebersicht.SammelordnerHinweis!);
        var abgelehnt = await AbgelehntAsync(ohneModell);
        Assert.AreEqual((HttpStatusCode.Conflict, "SprachmodellFehlt"), (abgelehnt.Status, abgelehnt.Grund));
        Assert.Contains("Sprachmodell", abgelehnt.Detail!);
        Assert.IsTrue(mitModellUebersicht.SammelordnerMoeglich);
        Assert.IsNull(mitModellUebersicht.SammelordnerHinweis);
        var ohneMandantAbgelehnt = await AbgelehntAsync(ohneMandant);
        Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), (ohneMandantAbgelehnt.Status, ohneMandantAbgelehnt.Grund));
        Assert.Contains("Mandanten", ohneMandantAbgelehnt.Detail!);
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekannterMandant));
        Assert.AreEqual((HttpStatusCode.BadRequest, "Ungueltig"), await StatusUndGrundAsync(zukunft));
        Assert.AreEqual((HttpStatusCode.Conflict, "OrdnerNichtGefunden"), await StatusUndGrundAsync(unbekannterOrdner));
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekannteVerbindung));
        Assert.AreEqual((HttpStatusCode.NotFound, "NotFound"), await StatusUndGrundAsync(unbekanntLoesen));
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.IsFalse(await context.Set<PostfachSammelordner>().AnyAsync(ordner => ordner.OrdnerKennung == kennung), "A refused shared folder was stored.");
    }

    [TestMethod]
    public async Task Sammelordner_InUse_ChangesWhileTheConnectionIsDisturbed_KeepingItsPath()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Gestoert Eins");
        var zweiter = await MandantAsync(admin, "Muster Gestoert Zwei");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner("Gestoert");
        var (neuer, _) = NeuerOrdner("Gestoert Neu");
        var ordner = await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id]);
        var frueher = HeuteInWien().AddDays(-3);

        try
        {
            s_fakes.Anmeldung.Ungueltig[verbindung.Id] = true;
            using (await admin.GetAsync($"{Basis}/verbindungen/{verbindung.Id}/ordner"))
            {
            }

            var stand = (await UebersichtAsync(admin)).Verbindungen.Single(candidate => candidate.Id == verbindung.Id).Stand;
            var geaendert = await EingerichtetAsync(admin, ordner.VerbindungId, ordner.OrdnerKennung, [zweiter.Id, erster.Id], frueher);
            using var neu = await EinrichtenAsync(admin, verbindung.Id, neuer, [erster.Id]);

            Assert.AreEqual("Gestoert", stand);
            Assert.AreEqual(kennung, ordner.OrdnerKennung, "The view does not carry the folder's identifier.");
            Assert.AreEqual(ordner.Id, geaendert.Id);
            Assert.AreEqual(pfad, geaendert.Pfad, "A change of a shared folder in use lost its path.");
            Assert.AreEqual(frueher, geaendert.AbholenAb);
            CollectionAssert.AreEqual(new[] { zweiter.Id, erster.Id }, geaendert.Mandanten.Select(mandant => mandant.MandantId).ToArray());
            Assert.AreEqual((HttpStatusCode.Conflict, "NichtVerbunden"), await StatusUndGrundAsync(neu), "A new shared folder was set up without the mailbox.");
        }
        finally
        {
            await VerbindenAsync(admin);
        }
    }

    [TestMethod]
    public async Task Sammelordner_OfADisconnectedMailbox_IsRefused()
    {
        using var admin = await AdminAsync();
        var mandant = await MandantAsync(admin, "Muster Gemeinsam Getrennt");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner("Getrennt");
        using (await admin.DeleteAsync($"{Basis}/verbindungen/{verbindung.Id}"))
        {
        }

        try
        {
            using var antwort = await EinrichtenAsync(admin, verbindung.Id, kennung, [mandant.Id]);

            Assert.AreEqual((HttpStatusCode.Conflict, "NichtVerbunden"), await StatusUndGrundAsync(antwort));
        }
        finally
        {
            await VerbindenAsync(admin);
        }
    }

    [TestMethod]
    public async Task AFolder_IsEitherOneMandantsOrShared_NeverBoth()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Entweder Eins");
        var zweiter = await MandantAsync(admin, "Muster Entweder Zwei");
        var verbindung = await VerbindenAsync(admin);
        var (eigener, _) = NeuerOrdner("Eigener");
        var (gemeinsamer, _) = NeuerOrdner("Gemeinsamer");
        await ZugeordnetAsync(admin, erster.Id, verbindung.Id, eigener);
        await EingerichtetAsync(admin, verbindung.Id, gemeinsamer, [erster.Id, zweiter.Id]);

        using var alsGemeinsam = await EinrichtenAsync(admin, verbindung.Id, eigener, [erster.Id, zweiter.Id]);
        using var alsEigener = await ZuordnenAsync(admin, erster.Id, verbindung.Id, gemeinsamer);

        Assert.AreEqual((HttpStatusCode.Conflict, "OrdnerVergeben"), await StatusUndGrundAsync(alsGemeinsam));
        Assert.AreEqual((HttpStatusCode.Conflict, "OrdnerVergeben"), await StatusUndGrundAsync(alsEigener));
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.IsFalse(await context.Set<PostfachSammelordner>().AnyAsync(ordner => ordner.OrdnerKennung == eigener));
        Assert.IsFalse(await context.Set<PostfachOrdner>().IgnoreQueryFilters().AnyAsync(ordner => ordner.OrdnerKennung == gemeinsamer));
    }

    [TestMethod]
    public async Task AFolder_AssignedAndSharedAtTheSameMoment_GoesOneWayOnly()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Wettlauf Eigen");
        var zweiter = await MandantAsync(admin, "Muster Wettlauf Geteilt");
        var verbindung = await VerbindenAsync(admin);

        for (var runde = 0; runde < 6; runde++)
        {
            var (kennung, _) = NeuerOrdner("Wettlauf");

            var antworten = await Task.WhenAll(
                ZuordnenAsync(admin, erster.Id, verbindung.Id, kennung),
                EinrichtenAsync(admin, verbindung.Id, kennung, [erster.Id, zweiter.Id]));

            var codes = antworten.Select(antwort => antwort.StatusCode).OrderBy(code => code).ToArray();
            CollectionAssert.AreEqual(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, codes, $"Round {runde}");
            Assert.AreEqual("OrdnerVergeben", (await AbgelehntAsync(antworten.Single(antwort => antwort.StatusCode == HttpStatusCode.Conflict))).Grund);
            foreach (var antwort in antworten)
            {
                antwort.Dispose();
            }

            await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            var eigen = await context.Set<PostfachOrdner>().IgnoreQueryFilters().CountAsync(ordner => ordner.OrdnerKennung == kennung && ordner.GeloestAm == null);
            var geteilt = await context.Set<PostfachSammelordner>().CountAsync(ordner => ordner.OrdnerKennung == kennung && ordner.GeloestAm == null);
            Assert.AreEqual(1, eigen + geteilt, $"Round {runde}: the folder went both ways.");
        }
    }

    [TestMethod]
    public async Task Wartend_CountsOpenAttachmentsOnly_AndTheOverviewShowsNothingOfThem()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Wartend Eins");
        var zweiter = await MandantAsync(admin, "Muster Wartend Zwei");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner("Wartend");
        var ordner = await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id, zweiter.Id]);
        var absender = $"lieferant-{Guid.NewGuid():N}@example.invalid";
        var betreff = $"Rechnung Beispiel {Guid.NewGuid():N}";
        var dateiname = $"rechnung-{Guid.NewGuid():N}.pdf";
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            PostfachZuordnung Neu() => PostfachZuordnung.Create(
                Guid.CreateVersion7(), ordner.Id, $"mail-{Guid.NewGuid():N}", "anhang-1", DateTimeOffset.UtcNow, absender, betreff, dateiname, 1234, PostfachBelegArt.Rechnung, erster.Id, DateTimeOffset.UtcNow);
            var entschieden = Neu();
            entschieden.Zuordnen(erster.Id, DateTimeOffset.UtcNow, Guid.NewGuid());
            var verworfen = Neu();
            verworfen.Verwerfen(DateTimeOffset.UtcNow, Guid.NewGuid());
            context.AddRange(Neu(), Neu(), entschieden, verworfen);
            await context.SaveChangesAsync();
        }

        // Taking a Mandant away keeps what waits waiting for the others.
        var weniger = await EingerichtetAsync(admin, verbindung.Id, kennung, [zweiter.Id]);
        var text = await admin.GetStringAsync(Basis);
        var gezeigt = await GezeigterSammelordnerAsync(admin, ordner.Id);

        Assert.AreEqual(2, weniger.Wartend);
        Assert.AreEqual(2, gezeigt!.Wartend, "Only open attachments count as waiting.");
        Assert.DoesNotContain(absender, text, "The administration shows a sender.");
        Assert.DoesNotContain(betreff, text, "The administration shows a subject.");
        Assert.DoesNotContain(dateiname, text, "The administration shows a file name.");
    }

    [TestMethod]
    public async Task Hinweis_SaysWhenNobodyIsAssignedToEveryMandant_UntilSomeoneIs()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Hinweis Eins");
        var zweiter = await MandantAsync(admin, "Muster Hinweis Zwei");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, _) = NeuerOrdner("Hinweis");
        var person = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var andere = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        var ordner = await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id, zweiter.Id]);

        await PersonenZuordnenAsync(admin, erster.Id, person.Id);
        await PersonenZuordnenAsync(admin, zweiter.Id, andere.Id);
        var getrennt = await GezeigterSammelordnerAsync(admin, ordner.Id);
        await PersonenZuordnenAsync(admin, zweiter.Id, andere.Id, person.Id);
        var gemeinsam = await GezeigterSammelordnerAsync(admin, ordner.Id);

        Assert.Contains("Niemand ist allen Firmen", ordner.Hinweis!, "Nobody is assigned at all, and the hint is missing.");
        Assert.Contains("Niemand ist allen Firmen", getrennt!.Hinweis!, "Two people with one Mandant each cannot decide.");
        Assert.IsNull(gemeinsam!.Hinweis, "Someone is assigned to every Mandant, and the hint stays.");
    }

    [TestMethod]
    public async Task ChangeLog_RecordsSettingUpChangingAndReleasingASharedFolder()
    {
        using var admin = await AdminAsync();
        var erster = await MandantAsync(admin, "Muster Protokoll Eins");
        var zweiter = await MandantAsync(admin, "Muster Protokoll Zwei");
        var verbindung = await VerbindenAsync(admin);
        var (kennung, pfad) = NeuerOrdner("Protokoll");
        var ordner = await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id, zweiter.Id]);
        await EingerichtetAsync(admin, verbindung.Id, kennung, [erster.Id]);
        using (await admin.DeleteAsync($"{Basis}/sammelordner/{ordner.Id}"))
        {
        }

        var protokoll = (await admin.GetFromJsonAsync<AuditPageBody>("/api/admin/audit?take=200"))!.Entries;

        var eintraege = protokoll.Where(entry => entry.EntityType == "PostfachSammelordner" && entry.EntityLabel == pfad).ToList();
        Assert.IsTrue(eintraege.Any(entry => entry.Action == "Created"), "Setting up is not recorded.");
        Assert.IsTrue(eintraege.Any(entry => entry.Action == "Changed" && entry.Changes.Any(change => change.Field == "GeloestAm")), "Releasing is not recorded.");
        Assert.IsTrue(protokoll.Any(entry => entry.EntityType == "PostfachSammelordnerMandant" && entry.EntityLabel == zweiter.Name && entry.Action == "Created"), "Adding a Mandant is not recorded.");
        Assert.IsTrue(protokoll.Any(entry => entry.EntityType == "PostfachSammelordnerMandant" && entry.EntityLabel == zweiter.Name && entry.Action == "Deleted"), "Taking a Mandant away is not recorded.");
        Assert.IsTrue(eintraege.All(entry => entry.ActorName == "Testperson"));
    }

    /// <summary>Disconnects the connection of a provider if one is connected, so a test starts without it.</summary>
    private static async Task TrennenFallsVerbundenAsync(HttpClient admin, string anbieter)
    {
        foreach (var verbindung in (await UebersichtAsync(admin)).Verbindungen.Where(candidate => candidate.Anbieter == anbieter && candidate.Stand != "Getrennt"))
        {
            using var antwort = await admin.DeleteAsync($"{Basis}/verbindungen/{verbindung.Id}");
            Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
        }
    }

    /// <summary>The sign-in of <see cref="PostfachFakes"/>, with a secret store that can fail when the token is stored or removed.</summary>
    private sealed class StoerbareAnmeldung(IPostfachAnmeldung anmeldung) : IPostfachAnmeldung
    {
        public bool SpeicherFaelltBeimUebernehmen { get; set; }

        public bool SpeicherFaelltBeimVergessen { get; set; }

        public IReadOnlyList<PostfachAnbieter> Eingerichtet => anmeldung.Eingerichtet;

        public Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken) =>
            anmeldung.BeginnenAsync(anbieter, administratorId, cancellationToken);

        public Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken) =>
            anmeldung.AbschliessenAsync(state, code, administratorId, cancellationToken);

        public Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken) =>
            SpeicherFaelltBeimUebernehmen ? throw new GeheimnisspeicherException("fake_unavailable") : anmeldung.UebernehmenAsync(anmeldungId, verbindungId, cancellationToken);

        public Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
            anmeldung.ZugriffAsync(verbindungId, anbieter, cancellationToken);

        public Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
            SpeicherFaelltBeimVergessen ? throw new GeheimnisspeicherException("fake_unavailable") : anmeldung.VergessenAsync(verbindungId, anbieter, cancellationToken);
    }

    /// <summary>A language model that is set up or not; the administration only asks whether it is, and never calls it.</summary>
    private sealed class SchaltbaresModell : IAssistentModell
    {
        public bool IsAvailable { get; set; } = true;

        public string Quelle => "Test";

        public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken) =>
            Task.FromResult(ModellAntwort.Failed(ModellProblem.NichtEingerichtet));

        public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken) =>
            Task.FromResult(new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.NichtEingerichtet));

        public Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken) =>
            Task.FromResult(EinbettungsAntwort.Failed(ModellProblem.NichtEingerichtet));
    }
}
