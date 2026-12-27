using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// A folder shared by several Mandanten, and the hint at a Beleg that looks like one of another Mandant: a Beleg whose
/// Mandant its own text confirms goes there at once, one whose Mandant is not certain waits for a person who works in every
/// Mandant of the folder (and does not exist for anyone else), what is no Beleg leaves nothing but the identifier of its mail,
/// and without a judgement nothing is taken. All names, addresses and amounts are invented.
/// </summary>
[TestClass]
public sealed class PostfachSammelordnerTests
{
    private static ApiFactory s_factory = null!;
    private static readonly PostfachFakes s_fakes = new();
    private static readonly FakeVorpruefung s_urteil = new();
    private static readonly FakePostfachErkennung s_erkennung = new();
    private static readonly CapturingLoggerProvider s_log = new();

    /// <summary>
    /// Two Mandanten sharing a folder; <see cref="Beide"/> works in both, <see cref="NurA"/> only in the first. Neither has a
    /// folder of its own.
    /// </summary>
    private sealed record Familie(
        HttpClient Beide,
        HttpClient NurA,
        Guid A,
        Guid B,
        string NameA,
        string NameB,
        Guid VerbindungId,
        Guid SammelordnerId,
        string OrdnerKennung) : IDisposable
    {
        public string PostfachA => $"/api/mandanten/{A}/postfach";

        public string PostfachB => $"/api/mandanten/{B}/postfach";

        public void Dispose()
        {
            Beide.Dispose();
            NurA.Dispose();
        }
    }

    private sealed record AbholBody(int Nachrichten, int Belege, int NichtUebernommen, bool Weitere, string Text, string? Hinweis, int Zuzuordnen);

    private sealed record OrdnerBody(Guid Id, string Konto, string Pfad, DateOnly AbholenAb, DateTimeOffset? LetzterAbrufAm, string? Hinweis, bool Gemeinsam);

    private sealed record WahlBody(Guid MandantId, string Name);

    private sealed record ZuordnungBody(Guid Id, DateTimeOffset EmpfangenAm, string? Absender, string? Betreff, string? Dateiname, long Groesse, string Text, Guid? VorschlagMandantId, WahlBody[] Mandanten);

    private sealed record NachrichtBody(Guid Id, string? Betreff);

    private sealed record UebersichtBody(bool Eingerichtet, OrdnerBody[] Ordner, NachrichtBody[] ZuletztAbgeholt, string? Hinweis, ZuordnungBody[] Zuordnen, int ZuordnenVerborgen);

    private sealed record PostfachBody(string? Absender, string? Betreff, DateTimeOffset EmpfangenAm, string Zuordnung, string? Hinweis, Guid? HinweisMandantId);

    private sealed record BelegBody(Guid Id, string Sha256, string Herkunft, int Version, PostfachBody? Postfach);

    private sealed record ZugeordnetBody(Guid MandantId, Guid BelegId);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("Postfach:AbholenAlleMinuten", "0"))
        {
            ConfigureTestServices = services =>
            {
                s_fakes.Register(services);
                services.RemoveAll<IPostfachImportVorpruefung>();
                services.AddSingleton<IPostfachImportVorpruefung>(s_urteil);
                services.RemoveAll<IBelegErkennung>();
                services.AddSingleton<IBelegErkennung>(s_erkennung);
                services.AddLogging(logging => logging
                    .AddProvider(s_log)
                    .SetMinimumLevel(LogLevel.Trace)
                    .AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<Familie> FamilieAsync(string? nameA = null, string? nameB = null, string pfad = "Posteingang", string konto = "familie@example.invalid")
    {
        nameA ??= "Sonnenstrom Muster";
        nameB ??= "Vermittlung Beispiel";
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (beide, beideUser) = await s_factory.SignInNewUserAsync();
            var (nurA, nurAUser) = await s_factory.SignInNewUserAsync();
            var a = await PostfachSamples.MandantAsync(admin, nameA, beideUser.Id, nurAUser.Id);
            var b = await PostfachSamples.MandantAsync(admin, nameB, beideUser.Id);
            var (verbindungId, sammelordnerId, ordnerKennung) = await PostfachSamples.SammelordnerAsync(s_factory, s_fakes, s_fakes.Microsoft, [a, b], pfad, konto);
            return new Familie(beide, nurA, a, b, nameA, nameB, verbindungId, sammelordnerId, ordnerKennung);
        }
    }

    private static async Task<AbholBody> AbholenAsync(HttpClient client, string postfach)
    {
        using var response = await client.PostAsync($"{postfach}/abholen", null);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AbholBody>())!;
    }

    private static async Task<UebersichtBody> UebersichtAsync(HttpClient client, string postfach) =>
        (await client.GetFromJsonAsync<UebersichtBody>(postfach))!;

    private static async Task<BelegBody[]> BelegeAsync(HttpClient client, Guid mandantId) =>
        (await client.GetFromJsonAsync<BelegBody[]>($"/api/mandanten/{mandantId}/belege?filter=Alle"))!;

    private static Task<HttpResponseMessage> ZuordnenAsync(HttpClient client, string postfach, Guid zuordnungId, Guid mandantId) =>
        client.PostAsJsonAsync($"{postfach}/zuordnungen/{zuordnungId}/zuordnen", new { mandantId });

    private static FakeNachricht Mail(string kennung, params FakeAnhang[] anhaenge) => PostfachSamples.Mail(kennung, anhaenge);

    private static AppDbContext Books() => StandaloneAppDbContext.Create(s_factory.ConnectionString);

    // --- Fetching from a shared folder --------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Sammelordner_MandantConfirmedByTheText_StoresTheBelegThere_WithAHintToCheck()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"rechnung-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja(familie.B, bestaetigt: true);
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));

        // Fetched through A, whose shared folder it is too: A learns nothing of what went to B.
        var ergebnis = await AbholenAsync(familie.Beide, familie.PostfachA);

        Assert.AreEqual((0, 0, 0, "Nichts Neues."), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.Zuzuordnen, ergebnis.Text));
        Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.A));
        Assert.IsEmpty((await UebersichtAsync(familie.Beide, familie.PostfachA)).ZuletztAbgeholt);
        var beleg = (await BelegeAsync(familie.Beide, familie.B)).Single();
        Assert.AreEqual(("Email", PostfachSamples.Sha256(anhang.Inhalt)), (beleg.Herkunft, beleg.Sha256));
        Assert.AreEqual(("Modell", PostfachTexte.VomModellZugeordnet, (Guid?)null), (beleg.Postfach!.Zuordnung, beleg.Postfach.Hinweis, beleg.Postfach.HinweisMandantId));
        Assert.AreEqual(PostfachSamples.Betreff, beleg.Postfach.Betreff);
        var frage = s_urteil.Fragen.Single(entry => entry.Dateiname == anhang.Dateiname);
        Assert.IsTrue(frage.OhneTextFragen, "A shared folder never sends a picture to the language model.");
        CollectionAssert.AreEqual(new[] { familie.A, familie.B }, frage.Firmen.Select(firma => firma.MandantId).ToArray());

        await using (var books = Books())
        {
            var sichtung = await books.Set<PostfachSichtung>().SingleAsync(entry => entry.SammelordnerId == familie.SammelordnerId);
            Assert.AreEqual((PostfachSichtungErgebnis.Zugeordnet, $"mail-{marker}"), (sichtung.Ergebnis, sichtung.NachrichtKennung));
            var nachricht = await books.Set<PostfachNachricht>().SingleAsync(entry => entry.MandantId == familie.B);
            Assert.IsNull(nachricht.OrdnerId);
            Assert.IsFalse(await books.Set<PostfachZuordnung>().AnyAsync(entry => entry.SammelordnerId == familie.SammelordnerId));
        }

        // The person says the firm is right: the hint is gone and the choice counts as hers.
        using var erledigt = await familie.Beide.PostAsync($"{familie.PostfachB}/belege/{beleg.Id}/hinweis-erledigt", null);
        Assert.AreEqual(HttpStatusCode.OK, erledigt.StatusCode, await erledigt.Content.ReadAsStringAsync());
        var danach = (await erledigt.Content.ReadFromJsonAsync<BelegBody>())!;
        Assert.AreEqual(("Person", (string?)null), (danach.Postfach!.Zuordnung, danach.Postfach.Hinweis));
    }

    [TestMethod]
    public async Task Sammelordner_MandantNotCertain_Waits_WithoutStoringTheFile_OnlyForAPersonInEveryMandant()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"bon-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja(familie.A, bestaetigt: false);
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));

        var ergebnis = await AbholenAsync(familie.NurA, familie.PostfachA);

        Assert.AreEqual((0, 0, 1), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.Zuzuordnen));
        Assert.AreEqual(PostfachTexte.Abgeholt(0, 0, 0, 1), ergebnis.Text);
        await using (var books = Books())
        {
            Assert.IsFalse(await books.Set<Beleg>().AnyAsync(entry => entry.MandantId == familie.A || entry.MandantId == familie.B), "A Beleg that waits for its Mandant is not stored anywhere.");
            Assert.IsFalse(await books.Set<PostfachNachricht>().AnyAsync(entry => entry.MandantId == familie.A || entry.MandantId == familie.B));
            Assert.AreEqual(PostfachSichtungErgebnis.ZuKlaeren, (await books.Set<PostfachSichtung>().SingleAsync(entry => entry.SammelordnerId == familie.SammelordnerId)).Ergebnis);
        }

        // The person working in both sees it through either Mandant, with both to choose from.
        foreach (var postfach in new[] { familie.PostfachA, familie.PostfachB })
        {
            var uebersicht = await UebersichtAsync(familie.Beide, postfach);
            Assert.AreEqual(0, uebersicht.ZuordnenVerborgen);
            var wartet = uebersicht.Zuordnen.Single();
            Assert.AreEqual((PostfachSamples.Absender, PostfachSamples.Betreff, anhang.Dateiname, (Guid?)familie.A), (wartet.Absender, wartet.Betreff, wartet.Dateiname, wartet.VorschlagMandantId));
            Assert.AreEqual(PostfachTexte.Zuordnung(PostfachBelegArt.Rechnung), wartet.Text);
            CollectionAssert.AreEqual(new[] { new WahlBody(familie.A, familie.NameA), new WahlBody(familie.B, familie.NameB) }, wartet.Mandanten);
            Assert.IsTrue(uebersicht.Eingerichtet, "A shared folder alone is a folder.");
            Assert.IsTrue(uebersicht.Ordner.Single().Gemeinsam);
        }

        // The person working only in A sees a number, and the attachment does not exist for her – nor for an administrator.
        var nurA = await UebersichtAsync(familie.NurA, familie.PostfachA);
        Assert.IsEmpty(nurA.Zuordnen);
        Assert.AreEqual(1, nurA.ZuordnenVerborgen);
        Assert.AreEqual(PostfachTexte.ZuordnenVerborgen(1), nurA.Hinweis);

        // The start page counts it for the person who may decide it, in either Mandant, and for nobody else.
        foreach (var mandantId in new[] { familie.A, familie.B })
        {
            var start = await familie.Beide.GetFromJsonAsync<JsonElement>($"/api/mandanten/{mandantId}/offene-punkte?jahr=2026");
            Assert.AreEqual(1, start.GetProperty("postfachZuordnen").GetInt32());
        }

        var startNurA = await familie.NurA.GetFromJsonAsync<JsonElement>($"/api/mandanten/{familie.A}/offene-punkte?jahr=2026");
        Assert.AreEqual(JsonValueKind.Null, startNurA.GetProperty("postfachZuordnen").ValueKind);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id;
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            foreach (var client in new[] { familie.NurA, admin })
            {
                foreach (var postfach in new[] { familie.PostfachA, familie.PostfachB })
                {
                    using var datei = await client.GetAsync($"{postfach}/zuordnungen/{zuordnungId}/datei");
                    using var zuordnen = await ZuordnenAsync(client, postfach, zuordnungId, familie.A);
                    using var verwerfen = await client.PostAsync($"{postfach}/zuordnungen/{zuordnungId}/verwerfen", null);
                    foreach (var response in new[] { datei, zuordnen, verwerfen })
                    {
                        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage!.RequestUri!.ToString());
                    }
                }
            }
        }

        // The file is fetched for a look and stored nowhere.
        using (var datei = await familie.Beide.GetAsync($"{familie.PostfachA}/zuordnungen/{zuordnungId}/datei"))
        {
            Assert.AreEqual(HttpStatusCode.OK, datei.StatusCode);
            Assert.AreEqual("application/pdf", datei.Content.Headers.ContentType!.MediaType);
            CollectionAssert.AreEqual(anhang.Inhalt, await datei.Content.ReadAsByteArrayAsync());
        }

        await using (var books = Books())
        {
            Assert.IsFalse(await books.Set<Beleg>().AnyAsync(entry => entry.MandantId == familie.A || entry.MandantId == familie.B));
        }
    }

    [TestMethod]
    public async Task Zuordnen_StoresTheBelegInTheChosenMandant_AndForgetsTheMail()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"bon-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));
        await AbholenAsync(familie.Beide, familie.PostfachA);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id;
        using var fremd = await FamilieAsync();

        using (var unbekannt = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, Guid.NewGuid()))
        using (var ausserhalb = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, fremd.A))
        {
            Assert.AreEqual((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (unbekannt.StatusCode, ausserhalb.StatusCode));
            var problem = (await unbekannt.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
            Assert.IsTrue(problem.Errors.ContainsKey("mandantId"));
        }

        using var response = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, familie.B);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var zugeordnet = (await response.Content.ReadFromJsonAsync<ZugeordnetBody>())!;
        Assert.AreEqual(familie.B, zugeordnet.MandantId);
        var beleg = (await BelegeAsync(familie.Beide, familie.B)).Single();
        Assert.AreEqual(zugeordnet.BelegId, beleg.Id);
        Assert.AreEqual(("Person", (string?)null, PostfachSamples.Betreff), (beleg.Postfach!.Zuordnung, beleg.Postfach.Hinweis, beleg.Postfach.Betreff));
        Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.A));
        Assert.IsEmpty((await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen);
        await using (var books = Books())
        {
            var zeile = await books.Set<PostfachZuordnung>().SingleAsync(entry => entry.Id == zuordnungId);
            Assert.AreEqual((PostfachZuordnungStand.Zugeordnet, (Guid?)familie.B), (zeile.Stand, zeile.MandantId));
            Assert.AreEqual((null, null, null), (zeile.Absender, zeile.Betreff, zeile.Dateiname), "Once decided, the waiting row forgets the mail.");
        }

        using var nochmal = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, familie.A);
        Assert.AreEqual(HttpStatusCode.Conflict, nochmal.StatusCode);
        Assert.AreEqual(PostfachTexte.Fehler(PostfachImportFailure.SchonEntschieden), (await nochmal.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    [TestMethod]
    public async Task Zuordnen_WhileSomeoneElseDecides_IsRefused_AndStoresNothing()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"bon-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));
        await AbholenAsync(familie.Beide, familie.PostfachA);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id;
        var datenbank = new HumerBuchhaltung.Infrastructure.Backup.DatabaseConnectionString(s_factory.ConnectionString);

        // Another request holds the decision about this attachment, as it does while it stores the Beleg.
        await using (var andere = await PostfachImportSperre.FuerZuordnungAsync(datenbank, zuordnungId, CancellationToken.None))
        {
            Assert.IsNotNull(andere);
            using var zuordnen = await ZuordnenAsync(familie.Beide, familie.PostfachB, zuordnungId, familie.B);
            using var verwerfen = await familie.Beide.PostAsync($"{familie.PostfachA}/zuordnungen/{zuordnungId}/verwerfen", null);

            Assert.AreEqual((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (zuordnen.StatusCode, verwerfen.StatusCode));
            Assert.AreEqual(PostfachTexte.Fehler(PostfachImportFailure.SchonEntschieden), (await zuordnen.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
            Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.B), "Nothing is stored while someone else decides.");
            Assert.AreEqual(zuordnungId, (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id, "It still waits.");
        }

        // Once that request is through without a decision, the next one decides.
        using var danach = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, familie.A);
        Assert.AreEqual(HttpStatusCode.OK, danach.StatusCode, await danach.Content.ReadAsStringAsync());
        Assert.HasCount(1, await BelegeAsync(familie.Beide, familie.A));
        Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.B));
    }

    [TestMethod]
    public async Task Zuordnen_ASecondAttempt_CompletesWhatTheFirstLeftHalfDone()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"bon-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));
        await AbholenAsync(familie.Beide, familie.PostfachA);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id;

        // The first attempt stored the file in B and broke off before it recorded anything else.
        await using (var scope = s_factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(familie.B);
            using var inhalt = new MemoryStream(anhang.Inhalt);
            await scope.ServiceProvider.GetRequiredService<IBelegService>().AusPostfachAblegenAsync(inhalt, anhang.Dateiname, null, CancellationToken.None);
        }

        using var response = await ZuordnenAsync(familie.Beide, familie.PostfachB, zuordnungId, familie.B);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var beleg = (await BelegeAsync(familie.Beide, familie.B)).Single();
        Assert.AreEqual(("Person", PostfachSamples.Betreff), (beleg.Postfach!.Zuordnung, beleg.Postfach.Betreff));
        await using var books = Books();
        Assert.AreEqual(1, await books.Set<PostfachAnhang>().CountAsync(entry => entry.MandantId == familie.B));
    }

    [TestMethod]
    public async Task Verwerfen_StoresNothing_AndForgetsTheMail()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"foto-{marker}");
        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));
        await AbholenAsync(familie.Beide, familie.PostfachB);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachB)).Zuordnen.Single().Id;

        using var response = await familie.Beide.PostAsync($"{familie.PostfachB}/zuordnungen/{zuordnungId}/verwerfen", null);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.IsEmpty((await UebersichtAsync(familie.Beide, familie.PostfachB)).Zuordnen);
        Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.A));
        Assert.IsEmpty(await BelegeAsync(familie.Beide, familie.B));
        await using (var books = Books())
        {
            var zeile = await books.Set<PostfachZuordnung>().SingleAsync(entry => entry.Id == zuordnungId);
            Assert.AreEqual((PostfachZuordnungStand.Verworfen, (string?)null, (string?)null, (string?)null), (zeile.Stand, zeile.Absender, zeile.Betreff, zeile.Dateiname));
        }

        using var nochmal = await familie.Beide.PostAsync($"{familie.PostfachB}/zuordnungen/{zuordnungId}/verwerfen", null);
        Assert.AreEqual(HttpStatusCode.Conflict, nochmal.StatusCode);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "A clear no")]
    [DataRow(true, DisplayName = "Unsure, but without any relation to a firm")]
    public async Task Sammelordner_NoBeleg_LeavesOnlyTheLook_AndIsNotReadAgain(bool ohneBezug)
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var betreff = $"Befund-{marker}";
        var absender = $"praxis-{marker}@example.invalid";
        var dateiname = $"Arztbrief-{marker}.pdf";
        s_urteil.Antworten[dateiname] = ohneBezug
            ? new PostfachBeurteilung(true, PostfachBelegUrteil.Unsicher, PostfachBelegArt.Sonstiges, null, false, OhneBezug: true)
            : FakeVorpruefung.Nein(PostfachBelegArt.Sonstiges);
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, new FakeNachricht($"mail-{marker}", PostfachSamples.Empfangen, absender, betreff, [PostfachSamples.Pdf($"brief-{marker}", dateiname)]));

        var ergebnis = await AbholenAsync(familie.Beide, familie.PostfachA);
        var zweites = await AbholenAsync(familie.Beide, familie.PostfachB);

        Assert.AreEqual((0, 0, 0, "Nichts Neues."), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.Zuzuordnen, ergebnis.Text));
        Assert.AreEqual((0, 0), (zweites.Nachrichten, zweites.Zuzuordnen));
        Assert.AreEqual(1, s_fakes.Microsoft.Aufrufe.Count(aufruf => aufruf == $"Nachricht:mail-{marker}"), "A mail looked at is not read again.");
        Assert.IsEmpty((await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen);
        await using var books = Books();
        Assert.AreEqual(PostfachSichtungErgebnis.KeinBeleg, (await books.Set<PostfachSichtung>().SingleAsync(entry => entry.SammelordnerId == familie.SammelordnerId)).Ergebnis);
        Assert.IsFalse(await books.Set<PostfachZuordnung>().AnyAsync(entry => entry.SammelordnerId == familie.SammelordnerId));
        Assert.IsFalse(await books.Set<PostfachNachricht>().AnyAsync(entry => entry.Betreff == betreff || entry.Absender == absender));
        Assert.IsFalse(await books.Set<PostfachAnhang>().AnyAsync(entry => entry.Dateiname == dateiname));
        Assert.IsFalse(await books.Set<PostfachZuordnung>().AnyAsync(entry => entry.Betreff == betreff || entry.Absender == absender || entry.Dateiname == dateiname));
        Assert.IsFalse(await books.Set<Beleg>().AnyAsync(entry => entry.MandantId == familie.A || entry.MandantId == familie.B));
    }

    [TestMethod]
    public async Task Sammelordner_WithoutJudgement_TakesNothing_AndTheNextRunLooksAgain()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"rechnung-{marker}");
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail($"mail-{marker}", anhang));

        var ohne = await AbholenAsync(familie.Beide, familie.PostfachA);

        Assert.AreEqual((0, 0, 0), (ohne.Nachrichten, ohne.Belege, ohne.Zuzuordnen));
        StringAssert.Contains(ohne.Hinweis, PostfachTexte.NichtBeurteilt);
        var uebersicht = await UebersichtAsync(familie.Beide, familie.PostfachA);
        Assert.AreEqual(PostfachTexte.NichtBeurteilt, uebersicht.Hinweis);
        Assert.AreEqual(PostfachTexte.NichtBeurteilt, uebersicht.Ordner.Single().Hinweis);
        await using (var books = Books())
        {
            Assert.IsFalse(await books.Set<PostfachSichtung>().AnyAsync(entry => entry.SammelordnerId == familie.SammelordnerId));
            Assert.IsFalse(await books.Set<PostfachZuordnung>().AnyAsync(entry => entry.SammelordnerId == familie.SammelordnerId));
            Assert.IsFalse(await books.Set<Beleg>().AnyAsync(entry => entry.MandantId == familie.A || entry.MandantId == familie.B));
        }

        s_urteil.Antworten[anhang.Dateiname!] = FakeVorpruefung.Ja(familie.A, bestaetigt: true);
        var mit = await AbholenAsync(familie.Beide, familie.PostfachA);

        Assert.AreEqual((1, 1, (string?)null), (mit.Nachrichten, mit.Belege, mit.Hinweis));
        Assert.HasCount(1, await BelegeAsync(familie.Beide, familie.A));
        var danach = await UebersichtAsync(familie.Beide, familie.PostfachA);
        Assert.IsNull(danach.Ordner.Single().Hinweis);
        Assert.IsNotNull(danach.Ordner.Single().LetzterAbrufAm);
    }

    [TestMethod]
    public async Task Sammelordner_MailWithoutPdfOrPicture_IsLookedAt_WithoutLoadingAnything()
    {
        using var familie = await FamilieAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, Mail(
            $"mail-{marker}",
            new FakeAnhang($"notiz-{marker}", "notiz.txt", "text/plain", "Einkaufsliste"u8.ToArray()),
            new FakeAnhang($"tabelle-{marker}", "tabelle.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [0x50, 0x4b, 0x03, 0x04]),
            new FakeAnhang($"logo-{marker}", "logo.png", "image/png", TestFiles.Png("Logo"), Eingebettet: true)));

        var ergebnis = await AbholenAsync(familie.Beide, familie.PostfachA);

        Assert.AreEqual((0, 0), (ergebnis.Nachrichten, ergebnis.Zuzuordnen));
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Any(aufruf => aufruf.StartsWith($"Anhang:mail-{marker}/", StringComparison.Ordinal)), "Nothing but PDFs and pictures is loaded from a shared folder.");
        await using var books = Books();
        Assert.AreEqual(PostfachSichtungErgebnis.OhneAnhang, (await books.Set<PostfachSichtung>().SingleAsync(entry => entry.SammelordnerId == familie.SammelordnerId)).Ergebnis);
    }

    // --- The hint in a folder of one Mandant ----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Ordner_BelegOfAnotherMandant_IsStoredHere_WithAHint_ShownByNameOnlyToSomeoneWorkingThere()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (beide, beideUser) = await s_factory.SignInNewUserAsync();
        var (nurA, nurAUser) = await s_factory.SignInNewUserAsync();
        using (admin)
        using (beide)
        using (nurA)
        {
            var a = await PostfachSamples.MandantAsync(admin, "Sonnenstrom Muster", beideUser.Id, nurAUser.Id);
            var b = await PostfachSamples.MandantAsync(admin, "Vermittlung Beispiel", beideUser.Id);
            var (verbindungId, _, ordnerA) = await PostfachSamples.OrdnerAsync(s_factory, s_fakes, s_fakes.Microsoft, a);
            await PostfachSamples.WeitererOrdnerAsync(s_factory, s_fakes.Microsoft, verbindungId, b);
            var marker = PostfachSamples.Neu();
            var fremder = PostfachSamples.Pdf($"provision-{marker}");
            var zweiter = PostfachSamples.Pdf($"honorar-{marker}");
            s_urteil.Antworten[fremder.Dateiname!] = FakeVorpruefung.Ja(b, bestaetigt: true);
            s_urteil.Antworten[zweiter.Dateiname!] = FakeVorpruefung.Ja(b, bestaetigt: true);
            s_fakes.Microsoft.Legen(ordnerA, Mail($"mail-{marker}", fremder, zweiter));

            var ergebnis = await AbholenAsync(nurA, $"/api/mandanten/{a}/postfach");

            Assert.AreEqual((1, 2), (ergebnis.Nachrichten, ergebnis.Belege), "Nothing moves by itself: both are stored where the folder says.");
            var frage = s_urteil.Fragen.Single(entry => entry.Dateiname == fremder.Dateiname);
            Assert.IsFalse(frage.OhneTextFragen);
            CollectionAssert.AreEqual(new[] { a, b }, frage.Firmen.Select(firma => firma.MandantId).ToArray(), "The folder's own Mandant comes first, then the others on the same mailbox.");
            Assert.IsEmpty(await BelegeAsync(beide, b));

            var fuerBeide = (await BelegeAsync(beide, a)).Single(beleg => beleg.Sha256 == PostfachSamples.Sha256(fremder.Inhalt));
            Assert.AreEqual(("Ordner", PostfachTexte.AndereFirma("Vermittlung Beispiel"), (Guid?)b), (fuerBeide.Postfach!.Zuordnung, fuerBeide.Postfach.Hinweis, fuerBeide.Postfach.HinweisMandantId));
            var fuerNurA = (await BelegeAsync(nurA, a)).Single(beleg => beleg.Id == fuerBeide.Id);
            Assert.AreEqual((PostfachTexte.VielleichtAndereFirma, (Guid?)null), (fuerNurA.Postfach!.Hinweis, fuerNurA.Postfach.HinweisMandantId), "The name of a Mandant the person does not work in is never shown.");

            // Dismissed by a person: gone.
            using (var erledigt = await nurA.PostAsync($"/api/mandanten/{a}/postfach/belege/{fuerBeide.Id}/hinweis-erledigt", null))
            {
                Assert.AreEqual(HttpStatusCode.OK, erledigt.StatusCode, await erledigt.Content.ReadAsStringAsync());
                Assert.IsNull((await erledigt.Content.ReadFromJsonAsync<BelegBody>())!.Postfach!.Hinweis);
            }

            // Moved to the other Mandant: the hint does not go along, and the row here forgets it.
            var zweiterBeleg = (await BelegeAsync(beide, a)).Single(beleg => beleg.Sha256 == PostfachSamples.Sha256(zweiter.Inhalt));
            Assert.AreEqual((Guid?)b, zweiterBeleg.Postfach!.HinweisMandantId);
            using (var verschieben = await beide.PostAsJsonAsync($"/api/mandanten/{a}/postfach/belege/{zweiterBeleg.Id}/verschieben", new { zielMandantId = b, version = zweiterBeleg.Version, mitVorschlag = true }))
            {
                Assert.AreEqual(HttpStatusCode.OK, verschieben.StatusCode, await verschieben.Content.ReadAsStringAsync());
            }

            var dort = (await BelegeAsync(beide, b)).Single();
            Assert.IsNull(dort.Postfach!.Hinweis);
            await using var books = Books();
            Assert.IsFalse(await books.Set<PostfachAnhang>().AnyAsync(entry => (entry.MandantId == a || entry.MandantId == b) && entry.HinweisMandantId != null));
        }
    }

    [TestMethod]
    public async Task Ordner_OnlyOwnMandantOnTheMailbox_OffersNoFirms()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (client, user) = await s_factory.SignInNewUserAsync();
        using (admin)
        using (client)
        {
            var a = await PostfachSamples.MandantAsync(admin, "Sonnenstrom Muster", user.Id);
            var (_, _, ordner) = await PostfachSamples.OrdnerAsync(s_factory, s_fakes, s_fakes.Microsoft, a);
            var marker = PostfachSamples.Neu();
            var anhang = PostfachSamples.Pdf($"rechnung-{marker}");
            s_fakes.Microsoft.Legen(ordner, Mail($"mail-{marker}", anhang));

            var ergebnis = await AbholenAsync(client, $"/api/mandanten/{a}/postfach");

            Assert.AreEqual(1, ergebnis.Belege, "Without a judgement a folder of one Mandant takes the file over.");
            Assert.IsEmpty(s_urteil.Fragen.Single(entry => entry.Dateiname == anhang.Dateiname).Firmen);
        }
    }

    // --- Log ----------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Log_NamesNoSubjectSenderFileFolderAccountOrMandant()
    {
        var marker = PostfachSamples.Neu();
        var nameA = $"Firma-A-{marker}";
        var nameB = $"Firma-B-{marker}";
        var pfad = $"Posteingang/Familie-{marker}";
        var konto = $"familie-{marker}@example.invalid";
        using var familie = await FamilieAsync(nameA, nameB, pfad, konto);
        var betreff = $"Betreff-{marker}";
        var absender = $"absender-{marker}@example.invalid";
        var sicher = $"Sicher-{marker}.pdf";
        var unsicher = $"Unsicher-{marker}.pdf";
        var nein = $"Nein-{marker}.pdf";
        s_urteil.Antworten[sicher] = FakeVorpruefung.Ja(familie.B, bestaetigt: true);
        s_urteil.Antworten[unsicher] = FakeVorpruefung.Ja(familie.A);
        s_urteil.Antworten[nein] = FakeVorpruefung.Nein();
        s_fakes.Microsoft.Legen(familie.OrdnerKennung, new FakeNachricht(
            $"mail-{marker}",
            PostfachSamples.Empfangen,
            absender,
            betreff,
            [PostfachSamples.Pdf($"a-{marker}", sicher), PostfachSamples.Pdf($"b-{marker}", unsicher), PostfachSamples.Pdf($"c-{marker}", nein)]));

        await AbholenAsync(familie.Beide, familie.PostfachA);
        var zuordnungId = (await UebersichtAsync(familie.Beide, familie.PostfachA)).Zuordnen.Single().Id;
        using (var datei = await familie.Beide.GetAsync($"{familie.PostfachA}/zuordnungen/{zuordnungId}/datei"))
        {
            Assert.AreEqual(HttpStatusCode.OK, datei.StatusCode);
        }

        using (var zugeordnet = await ZuordnenAsync(familie.Beide, familie.PostfachA, zuordnungId, familie.A))
        {
            Assert.AreEqual(HttpStatusCode.OK, zugeordnet.StatusCode);
        }

        var lines = s_log.Lines.ToArray();
        Assert.IsNotEmpty(lines);
        foreach (var geheim in new[] { betreff, absender, sicher, unsicher, nein, pfad, konto, familie.OrdnerKennung, $"mail-{marker}", nameA, nameB })
        {
            Assert.IsFalse(lines.Any(line => line.Contains(geheim, StringComparison.OrdinalIgnoreCase)), $"The log names {geheim}.");
        }
    }
}
