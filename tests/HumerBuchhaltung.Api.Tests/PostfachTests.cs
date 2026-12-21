using System.Net;
using System.Net.Http.Json;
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
/// The Postfachimport of a Mandant through the API, against invented mailboxes in memory: every PDF or picture of a new mail
/// becomes a Beleg „noch nicht gebucht“ of the Mandant the folder belongs to, a mail is fetched once, what is no Beleg stays
/// to be clarified with its reason, the recognition makes Vorschläge and never a Buchung, and nothing reaches another
/// Mandant or the log. All names, addresses and amounts are invented.
/// </summary>
[TestClass]
public sealed class PostfachTests
{
    private static ApiFactory s_factory = null!;
    private static readonly PostfachFakes s_fakes = new();
    private static readonly FakeVorpruefung s_vorpruefung = new();
    private static readonly FakePostfachErkennung s_erkennung = new();
    private static readonly CapturingLoggerProvider s_log = new();

    private sealed record Workspace(HttpClient Client, Guid UserId, Guid MandantId, string Path, Guid VerbindungId, Guid OrdnerId, string OrdnerKennung) : IDisposable
    {
        public string Postfach => $"{Path}/postfach";

        public void Dispose() => Client.Dispose();
    }

    private sealed record AbholBody(int Nachrichten, int Belege, int NichtUebernommen, bool Weitere, string Text, string? Hinweis);

    private sealed record AnhangBody(Guid Id, int Nr, string? Dateiname, long Groesse, string Ergebnis, string Text, Guid? BelegId, bool KannUebernommenWerden);

    private sealed record NachrichtBody(Guid Id, DateTimeOffset EmpfangenAm, string? Absender, string? Betreff, DateTimeOffset AbgeholtAm, bool Erledigt, bool ZuKlaeren, string? Hinweis, AnhangBody[] Anhaenge);

    private sealed record OrdnerBody(Guid Id, string Konto, string Pfad, DateOnly AbholenAb, DateTimeOffset? LetzterAbrufAm, string? Hinweis);

    private sealed record UebersichtBody(bool Eingerichtet, OrdnerBody[] Ordner, NachrichtBody[] ZuKlaeren, NachrichtBody[] ZuletztAbgeholt, int ErkennungAusstehend, string? Hinweis);

    private sealed record PostfachBody(string? Absender, string? Betreff, DateTimeOffset EmpfangenAm);

    private sealed record BelegBody(Guid Id, string? FileName, string Sha256, string Herkunft, DateTimeOffset EingegangenAm, Guid? BuchungId, int Version, PostfachBody? Postfach);

    private sealed record VerschobenBody(Guid ZielMandantId, Guid BelegId);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("Postfach:AbholenAlleMinuten", "0"))
        {
            ConfigureTestServices = Register(s_fakes, s_erkennung),
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static Action<IServiceCollection> Register(PostfachFakes fakes, FakePostfachErkennung erkennung) => services =>
    {
        fakes.Register(services);
        services.RemoveAll<IPostfachImportVorpruefung>();
        services.AddSingleton<IPostfachImportVorpruefung>(s_vorpruefung);
        services.RemoveAll<IBelegErkennung>();
        services.AddSingleton<IBelegErkennung>(erkennung);
        services.AddLogging(logging => logging
            .AddProvider(s_log)
            .SetMinimumLevel(LogLevel.Trace)
            .AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
    };

    private static async Task<Workspace> NewWorkspaceAsync(ApiFactory? factory = null, PostfachFakes? fakes = null, string pfad = "Posteingang/Belege Muster", string konto = "belege@example.invalid")
    {
        factory ??= s_factory;
        fakes ??= s_fakes;
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await factory.SignInNewUserAsync();
            var mandantId = await PostfachSamples.MandantAsync(admin, "Sonnenstrom Muster", user.Id);
            var (verbindungId, ordnerId, ordnerKennung) = await PostfachSamples.OrdnerAsync(factory, fakes, fakes.Microsoft, mandantId, pfad, konto);
            return new Workspace(client, user.Id, mandantId, $"/api/mandanten/{mandantId}", verbindungId, ordnerId, ordnerKennung);
        }
    }

    private static async Task<AbholBody> AbholenAsync(Workspace work)
    {
        using var response = await work.Client.PostAsync($"{work.Postfach}/abholen", null);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AbholBody>())!;
    }

    private static async Task<UebersichtBody> UebersichtAsync(Workspace work) =>
        (await work.Client.GetFromJsonAsync<UebersichtBody>(work.Postfach))!;

    private static async Task<NachrichtBody> NachrichtAsync(Workspace work, string betreff = PostfachSamples.Betreff) =>
        (await UebersichtAsync(work)).ZuletztAbgeholt.Single(nachricht => nachricht.Betreff == betreff);

    private static async Task<BelegBody[]> BelegeAsync(Workspace work) =>
        (await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?filter=Alle"))!;

    /// <summary>Until the recognition in the background has read what the fetch took over.</summary>
    private static Task GelesenAsync(Workspace work) =>
        PostfachSamples.WartenAsync(async () => (await UebersichtAsync(work)).ErkennungAusstehend == 0, "the recognition of the fetched Belege");

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Detail;

    /// <summary>The title and the errors per field of a refusal, without what differs per request (trace).</summary>
    private static async Task<string> FehlerAsync(HttpResponseMessage response)
    {
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        return $"{(int)response.StatusCode} {problem.Title} {string.Join(";", problem.Errors.Select(error => $"{error.Key}={string.Join("|", error.Value)}"))}";
    }

    private static Task<HttpResponseMessage> VerschiebenAsync(Workspace work, Guid belegId, Guid zielMandantId, int version, bool mitVorschlag = false) =>
        work.Client.PostAsJsonAsync($"{work.Postfach}/belege/{belegId}/verschieben", new { zielMandantId, version, mitVorschlag });

    // --- Fetching -----------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Abholen_StoresEveryFileAsBelegOfTheMandant_WithTheMailItCameWith()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail(
            $"mail-{marker}",
            PostfachSamples.Pdf($"rechnung-{marker}"),
            PostfachSamples.Pdf($"lieferschein-{marker}"),
            new FakeAnhang($"logo-{marker}", "logo.png", "image/png", TestFiles.Png("Logo"), Eingebettet: true)));

        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual((1, 2, 0, false), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.NichtUebernommen, ergebnis.Weitere));
        Assert.AreEqual("2 Belege aus 1 E-Mail übernommen.", ergebnis.Text);
        var belege = await BelegeAsync(work);
        Assert.HasCount(2, belege);
        foreach (var beleg in belege)
        {
            Assert.AreEqual("Email", beleg.Herkunft);
            Assert.IsNull(beleg.BuchungId, "A fetched Beleg is „noch nicht gebucht“.");
            Assert.AreEqual(new PostfachBody(PostfachSamples.Absender, PostfachSamples.Betreff, PostfachSamples.Empfangen), beleg.Postfach);
            var einzeln = await work.Client.GetFromJsonAsync<BelegBody>($"{work.Path}/belege/{beleg.Id}");
            Assert.AreEqual(beleg.Postfach, einzeln!.Postfach);
        }

        var nachricht = await NachrichtAsync(work);
        Assert.IsFalse(nachricht.ZuKlaeren);
        CollectionAssert.AreEqual(new[] { $"rechnung-{marker}.pdf", $"lieferschein-{marker}.pdf" }, nachricht.Anhaenge.Select(anhang => anhang.Dateiname).ToArray(), "The embedded logo is not recorded.");
        CollectionAssert.AreEquivalent(belege.Select(beleg => (Guid?)beleg.Id).ToArray(), nachricht.Anhaenge.Select(anhang => anhang.BelegId).ToArray());
        var uebersicht = await UebersichtAsync(work);
        Assert.IsTrue(uebersicht.Eingerichtet);
        Assert.IsNotNull(uebersicht.Ordner.Single().LetzterAbrufAm);
        Assert.AreEqual("belege@example.invalid", uebersicht.Ordner.Single().Konto);
    }

    [TestMethod]
    public async Task Abholen_Again_StoresNothingTwice_AndDoesNotReadAKnownMailAgain()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", PostfachSamples.Pdf($"rechnung-{marker}")));
        await AbholenAsync(work);

        var zweites = await AbholenAsync(work);

        Assert.AreEqual((0, 0, "Nichts Neues."), (zweites.Nachrichten, zweites.Belege, zweites.Text));
        Assert.HasCount(1, await BelegeAsync(work));
        Assert.AreEqual(1, s_fakes.Microsoft.Aufrufe.Count(aufruf => aufruf == $"Nachricht:mail-{marker}"));
        Assert.AreEqual(1, s_fakes.Microsoft.Aufrufe.Count(aufruf => aufruf.StartsWith($"Anhang:mail-{marker}/", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Abholen_FileUploadedBefore_IsThereAlready_AndNotAskedAbout()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"rechnung-{marker}");
        using (var upload = await BelegeTests.UploadAsync(work.Client, work.Path, anhang.Inhalt, "hochgeladen.pdf"))
        {
            Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode);
        }

        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", anhang));

        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual((1, 0, 0), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.NichtUebernommen));
        var beleg = (await BelegeAsync(work)).Single();
        Assert.AreEqual("Upload", beleg.Herkunft);
        var zeile = (await NachrichtAsync(work)).Anhaenge.Single();
        Assert.AreEqual(("SchonVorhanden", (Guid?)beleg.Id), (zeile.Ergebnis, zeile.BelegId));
        Assert.AreEqual(0, s_vorpruefung.Gefragt(anhang.Dateiname!), "A file that is a Beleg already is not asked about.");
    }

    [TestMethod]
    public async Task Abholen_MailWithoutAttachment_IsToBeClarified_UntilTickedOff()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}"));

        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual("1 neue E-Mail, kein Beleg übernommen.", ergebnis.Text);
        var nachricht = (await UebersichtAsync(work)).ZuKlaeren.Single();
        Assert.AreEqual(("Ohne Anhang.", true), (nachricht.Hinweis, nachricht.ZuKlaeren));

        using var erledigt = await work.Client.PostAsync($"{work.Postfach}/nachrichten/{nachricht.Id}/erledigt", null);
        Assert.AreEqual(HttpStatusCode.OK, erledigt.StatusCode, await erledigt.Content.ReadAsStringAsync());
        Assert.IsTrue((await erledigt.Content.ReadFromJsonAsync<NachrichtBody>())!.Erledigt);
        Assert.IsEmpty((await UebersichtAsync(work)).ZuKlaeren);
        Assert.IsTrue((await NachrichtAsync(work)).Erledigt);
    }

    [TestMethod]
    public async Task Abholen_FilesThatAreNoBeleg_AreRecordedWithTheirReason_AndTheMailIsToBeClarified()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        List<FakeAnhang> anhaenge =
        [
            new($"text-{marker}", "notiz.pdf", "application/pdf", "Nur ein Text, kein PDF."u8.ToArray()),
            new($"weitergeleitet-{marker}", "Weitergeleitet", "message/rfc822", [1, 2, 3], IstDatei: false),
            new($"riesig-{marker}", "scan.pdf", "application/pdf", new byte[BelegFiles.MaxBytes + 1]),
            new($"leer-{marker}", "leer.pdf", "application/pdf", []),
            .. Enumerable.Range(1, 11).Select(nr => PostfachSamples.Pdf($"seite-{nr}-{marker}")),
        ];
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", [.. anhaenge]));

        var ergebnis = await AbholenAsync(work);

        // Ten files are loaded at most; the text and the empty file count among them, so eight pages become Belege.
        Assert.AreEqual((1, 8), (ergebnis.Nachrichten, ergebnis.Belege));
        var zeilen = (await NachrichtAsync(work)).Anhaenge;
        CollectionAssert.AreEqual(
            new[] { "NichtUnterstuetzt", "NichtUnterstuetzt", "ZuGross", "NichtLesbar" },
            zeilen.Take(4).Select(zeile => zeile.Ergebnis).ToArray());
        Assert.IsTrue(zeilen.Skip(4).Take(8).All(zeile => zeile.Ergebnis == "Uebernommen"));
        CollectionAssert.AreEqual(new[] { "ZuViele", "ZuViele", "ZuViele" }, zeilen.Skip(12).Select(zeile => zeile.Ergebnis).ToArray());
        Assert.AreEqual(7, ergebnis.NichtUebernommen);
        Assert.IsTrue((await UebersichtAsync(work)).ZuKlaeren.Any(nachricht => nachricht.Anhaenge.Length == 15));
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Contains($"Anhang:mail-{marker}/riesig-{marker}"), "A file stated too large is not loaded.");
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Contains($"Anhang:mail-{marker}/weitergeleitet-{marker}"));
    }

    [TestMethod]
    public async Task Vorpruefung_ClearNo_HoldsTheFileBack_AndAPersonCanTakeItOverAnyway()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        var agb = PostfachSamples.Pdf($"agb-{marker}");
        s_vorpruefung.Antworten[agb.Dateiname!] = FakeVorpruefung.Nein(PostfachBelegArt.Agb);
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", agb, PostfachSamples.Pdf($"rechnung-{marker}")));

        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual((1, 1, 1), (ergebnis.Nachrichten, ergebnis.Belege, ergebnis.NichtUebernommen));
        Assert.HasCount(1, await BelegeAsync(work));
        var zeile = (await UebersichtAsync(work)).ZuKlaeren.Single().Anhaenge.Single(anhang => anhang.Dateiname == agb.Dateiname);
        Assert.AreEqual(("KeinBeleg", "Kein Beleg: Allgemeine Geschäftsbedingungen.", true, (Guid?)null), (zeile.Ergebnis, zeile.Text, zeile.KannUebernommenWerden, zeile.BelegId));

        using var uebernommen = await work.Client.PostAsync($"{work.Postfach}/anhaenge/{zeile.Id}/uebernehmen", null);
        Assert.AreEqual(HttpStatusCode.OK, uebernommen.StatusCode, await uebernommen.Content.ReadAsStringAsync());
        var beleg = (await uebernommen.Content.ReadFromJsonAsync<BelegBody>())!;
        Assert.AreEqual(("Email", PostfachSamples.Sha256(agb.Inhalt)), (beleg.Herkunft, beleg.Sha256));
        Assert.AreEqual(1, s_vorpruefung.Gefragt(agb.Dateiname!), "Taking over by hand does not ask again.");
        Assert.HasCount(2, await BelegeAsync(work));
        var nachher = (await NachrichtAsync(work)).Anhaenge.Single(anhang => anhang.Id == zeile.Id);
        Assert.AreEqual(("Uebernommen", (Guid?)beleg.Id, false), (nachher.Ergebnis, nachher.BelegId, nachher.KannUebernommenWerden));
        Assert.IsEmpty((await UebersichtAsync(work)).ZuKlaeren);

        using var nochmal = await work.Client.PostAsync($"{work.Postfach}/anhaenge/{zeile.Id}/uebernehmen", null);
        Assert.AreEqual(HttpStatusCode.Conflict, nochmal.StatusCode);
    }

    [TestMethod]
    public async Task Abholen_PassingErrorInTheMiddleOfAMail_RecordsNothingOfIt_AndTheNextRunCompletesIt()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.AnhangProbleme[$"zweite-{marker}"] = PostfachProblem.Voruebergehend;
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", PostfachSamples.Pdf($"erste-{marker}"), PostfachSamples.Pdf($"zweite-{marker}")));

        using (var gestoert = await work.Client.PostAsync($"{work.Postfach}/abholen", null))
        {
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, gestoert.StatusCode, await gestoert.Content.ReadAsStringAsync());
        }

        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            Assert.IsFalse(await books.Set<PostfachNachricht>().AnyAsync(nachricht => nachricht.MandantId == work.MandantId));
            Assert.IsNotNull((await books.Set<PostfachVerbindung>().SingleAsync(verbindung => verbindung.Id == work.VerbindungId)).LetzterFehler);
        }

        s_fakes.Microsoft.AnhangProbleme.TryRemove($"zweite-{marker}", out _);
        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual((1, 2), (ergebnis.Nachrichten, ergebnis.Belege), "The Beleg stored by the broken run counts as taken over now.");
        Assert.HasCount(2, await BelegeAsync(work));
        Assert.IsTrue((await NachrichtAsync(work)).Anhaenge.All(anhang => anhang.Ergebnis == "Uebernommen"));
    }

    [TestMethod]
    public async Task Abholen_ConsentNoLongerValid_DisturbsTheConnection_AndFetchesNothing()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", PostfachSamples.Pdf($"rechnung-{marker}")));
        s_fakes.Anmeldung.Ungueltig[work.VerbindungId] = true;

        using var response = await work.Client.PostAsync($"{work.Postfach}/abholen", null);

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        Assert.AreEqual(PostfachTexte.Fehler(PostfachImportFailure.PostfachGestoert), await DetailAsync(response));
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var verbindung = await books.Set<PostfachVerbindung>().SingleAsync(entry => entry.Id == work.VerbindungId);
        Assert.AreEqual(PostfachStand.Gestoert, verbindung.Stand);
        Assert.IsEmpty(await BelegeAsync(work));
        var uebersicht = await UebersichtAsync(work);
        Assert.AreEqual(PostfachTexte.NeuVerbinden, uebersicht.Hinweis);
        Assert.AreEqual(PostfachTexte.NeuVerbinden, uebersicht.Ordner.Single().Hinweis);
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Contains($"Nachricht:mail-{marker}"));
    }

    [TestMethod]
    public async Task Abholen_WithoutFolder_IsRefused()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (client, user) = await s_factory.SignInNewUserAsync();
        using (admin)
        using (client)
        {
            var mandantId = await PostfachSamples.MandantAsync(admin, "Ohne Postfach Muster", user.Id);

            using var response = await client.PostAsync($"/api/mandanten/{mandantId}/postfach/abholen", null);
            var uebersicht = await client.GetFromJsonAsync<UebersichtBody>($"/api/mandanten/{mandantId}/postfach");

            Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
            Assert.IsFalse(uebersicht!.Eingerichtet);
        }
    }

    // --- Recognition --------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Erkennung_OfAFetchedBeleg_MakesOnlyAVorschlag_NeverABuchung()
    {
        using var work = await NewWorkspaceAsync();
        await PostfachSamples.StammdatenAsync(s_factory, work.MandantId);
        var marker = PostfachSamples.Neu();
        var gutschrift = PostfachSamples.Pdf($"gutschrift-{marker}");
        var sha = PostfachSamples.Sha256(gutschrift.Inhalt);
        s_erkennung.Answers[sha] = BelegErkennungAntwort.Ok(PostfachSamples.Gutschrift($"GS-{marker}"));
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", gutschrift));

        await AbholenAsync(work);
        await GelesenAsync(work);

        Assert.AreEqual(1, s_erkennung.CallsFor(sha));
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var buchungen = await books.Set<Buchung>().Where(buchung => buchung.MandantId == work.MandantId).ToListAsync();
        Assert.HasCount(1, buchungen);
        Assert.AreEqual(BuchungStatus.Vorschlag, buchungen[0].Status);
        var zeile = await books.Set<PostfachAnhang>().SingleAsync(anhang => anhang.MandantId == work.MandantId);
        Assert.AreEqual(PostfachErkennung.Erledigt, zeile.Erkennung);
    }

    [TestMethod]
    public async Task Hintergrundlauf_FetchesTheFoldersOfTheMandanten_AndNothingTwice()
    {
        var fakes = new PostfachFakes();
        await using var factory = new ApiFactory(("Postfach:AbholenAlleMinuten", "0"))
        {
            ConfigureTestServices = Register(fakes, new FakePostfachErkennung()),
        };
        await factory.InitializeAsync();
        var lauf = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<PostfachAbholung>().Single();

        // No mailbox connected yet: the run has nothing to look at.
        await lauf.AlleAsync(CancellationToken.None);

        using var work = await NewWorkspaceAsync(factory, fakes);
        var marker = PostfachSamples.Neu();
        fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", PostfachSamples.Pdf($"rechnung-{marker}")));

        await lauf.AlleAsync(CancellationToken.None);
        await lauf.AlleAsync(CancellationToken.None);

        var beleg = (await BelegeAsync(work)).Single();
        Assert.AreEqual(("Email", PostfachSamples.Betreff), (beleg.Herkunft, beleg.Postfach!.Betreff));
        Assert.IsNull(beleg.BuchungId, "The run in the background books nothing.");
        Assert.HasCount(1, (await UebersichtAsync(work)).ZuletztAbgeholt, "A mail fetched once is not fetched again.");
    }

    [TestMethod]
    public async Task Erkennung_StopsAtTheMonthlyLimit_AndTheRestWaits()
    {
        var erkennung = new FakePostfachErkennung();
        var fakes = new PostfachFakes();
        await using var factory = new ApiFactory(("Postfach:AbholenAlleMinuten", "0"), ("Postfach:MonatslimitErkennungen", "1"))
        {
            ConfigureTestServices = Register(fakes, erkennung),
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory, fakes);
        var marker = PostfachSamples.Neu();
        var erste = PostfachSamples.Pdf($"erste-{marker}");
        var zweite = PostfachSamples.Pdf($"zweite-{marker}");
        erkennung.Answers[PostfachSamples.Sha256(erste.Inhalt)] = BelegErkennungAntwort.Ok(PostfachSamples.Gutschrift($"GS-1-{marker}"));
        erkennung.Answers[PostfachSamples.Sha256(zweite.Inhalt)] = BelegErkennungAntwort.Ok(PostfachSamples.Gutschrift($"GS-2-{marker}"));
        fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", erste, zweite));

        using (var abholen = await work.Client.PostAsync($"{work.Postfach}/abholen", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, abholen.StatusCode);
        }

        await PostfachSamples.WartenAsync(
            async () =>
            {
                await using var books = StandaloneAppDbContext.Create(factory.ConnectionString);
                return await books.Set<PostfachAnhang>().AnyAsync(anhang => anhang.MandantId == work.MandantId && anhang.Erkennung == PostfachErkennung.Erledigt);
            },
            "the first recognition");

        // Asked again directly: the limit holds, nothing more is read this month.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(work.MandantId);
            Assert.AreEqual(0, await scope.ServiceProvider.GetRequiredService<IPostfachImportService>().ErkennungenNachholenAsync(CancellationToken.None));
        }

        Assert.AreEqual(1, erkennung.CallsFor(PostfachSamples.Sha256(erste.Inhalt)) + erkennung.CallsFor(PostfachSamples.Sha256(zweite.Inhalt)));
        var uebersicht = await work.Client.GetFromJsonAsync<UebersichtBody>(work.Postfach);
        Assert.AreEqual((1, PostfachTexte.Monatslimit(1)), (uebersicht!.ErkennungAusstehend, uebersicht.Hinweis));
    }

    // --- Mandantentrennung --------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task EveryRoute_OfAForeignMandant_Is404_AlsoForAnAdministrator()
    {
        using var work = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", PostfachSamples.Pdf($"rechnung-{marker}")));
        await AbholenAsync(work);
        var nachricht = await NachrichtAsync(work);
        var anhang = nachricht.Anhaenge.Single();
        using var other = await NewWorkspaceAsync();
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            foreach (var client in new[] { other.Client, admin })
            {
                using var get = await client.GetAsync(work.Postfach);
                using var abholen = await client.PostAsync($"{work.Postfach}/abholen", null);
                using var erledigt = await client.PostAsync($"{work.Postfach}/nachrichten/{nachricht.Id}/erledigt", null);
                using var uebernehmen = await client.PostAsync($"{work.Postfach}/anhaenge/{anhang.Id}/uebernehmen", null);
                using var verschieben = await client.PostAsJsonAsync($"{work.Postfach}/belege/{anhang.BelegId}/verschieben", new { zielMandantId = other.MandantId, version = 1 });

                foreach (var response in new[] { get, abholen, erledigt, uebernehmen, verschieben })
                {
                    Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, response.RequestMessage!.RequestUri!.ToString());
                }
            }

            // IDs of one Mandant are unknown in another, even to a person who works in it.
            using var fremd = await other.Client.PostAsync($"{other.Postfach}/nachrichten/{nachricht.Id}/erledigt", null);
            Assert.AreEqual(HttpStatusCode.NotFound, fremd.StatusCode);
        }

        Assert.IsFalse((await NachrichtAsync(work)).Erledigt);
    }

    [TestMethod]
    public async Task Abholen_ForOneMandant_TouchesNoFolderOfAnother()
    {
        using var work = await NewWorkspaceAsync();
        using var other = await NewWorkspaceAsync();
        var marker = PostfachSamples.Neu();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-a-{marker}", PostfachSamples.Pdf($"a-{marker}")));
        s_fakes.Microsoft.Legen(other.OrdnerKennung, PostfachSamples.Mail($"mail-b-{marker}", PostfachSamples.Pdf($"b-{marker}")));

        var ergebnis = await AbholenAsync(work);

        Assert.AreEqual((1, 1), (ergebnis.Nachrichten, ergebnis.Belege));
        Assert.IsFalse(s_fakes.Microsoft.Aufrufe.Contains($"Nachrichten:{other.OrdnerKennung}"));
        Assert.IsEmpty(await BelegeAsync(other));
        await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        Assert.IsFalse(await books.Set<PostfachNachricht>().AnyAsync(nachricht => nachricht.MandantId == other.MandantId));
        Assert.IsTrue(await books.Set<PostfachNachricht>().AnyAsync(nachricht => nachricht.MandantId == work.MandantId && nachricht.NachrichtKennung == $"mail-a-{marker}"));
    }

    // --- Moving -------------------------------------------------------------------------------------------------------------

    /// <summary>A person working in two Mandanten, the first with a folder and a fetched Beleg.</summary>
    private static async Task<(Workspace Work, Guid ZielMandantId, BelegBody Beleg, string Marker)> ZweiMandantenAsync(bool erkannt = false)
    {
        var work = await NewWorkspaceAsync();
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        Guid ziel;
        using (admin)
        {
            ziel = await PostfachSamples.MandantAsync(admin, "Vermittlung Beispiel", work.UserId);
        }

        var marker = PostfachSamples.Neu();
        var anhang = PostfachSamples.Pdf($"rechnung-{marker}");
        if (erkannt)
        {
            await PostfachSamples.StammdatenAsync(s_factory, work.MandantId);
            s_erkennung.Answers[PostfachSamples.Sha256(anhang.Inhalt)] = BelegErkennungAntwort.Ok(PostfachSamples.Gutschrift($"GS-{marker}"));
        }

        s_fakes.Microsoft.Legen(work.OrdnerKennung, PostfachSamples.Mail($"mail-{marker}", anhang));
        await AbholenAsync(work);
        await GelesenAsync(work);
        return (work, ziel, (await BelegeAsync(work)).Single(), marker);
    }

    [TestMethod]
    public async Task Verschieben_ToAnotherMandantOfThePerson_TakesTheBelegAndItsMailAlong()
    {
        var (work, ziel, beleg, _) = await ZweiMandantenAsync(erkannt: true);
        using (work)
        {
            using (var ohneZustimmung = await VerschiebenAsync(work, beleg.Id, ziel, beleg.Version))
            {
                Assert.AreEqual(HttpStatusCode.Conflict, ohneZustimmung.StatusCode, "The Vorschlag of the recognition needs a consent, as on delete.");
                var problem = await ohneZustimmung.Content.ReadFromJsonAsync<ProblemDetails>();
                Assert.AreEqual("Vorschlag im Eingang", problem!.Title);
                Assert.IsTrue(problem.Extensions.ContainsKey("vorschlag"));
            }

            using var response = await VerschiebenAsync(work, beleg.Id, ziel, beleg.Version, mitVorschlag: true);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var verschoben = (await response.Content.ReadFromJsonAsync<VerschobenBody>())!;
            Assert.AreEqual(ziel, verschoben.ZielMandantId);
            using (var weg = await work.Client.GetAsync($"{work.Path}/belege/{beleg.Id}"))
            {
                Assert.AreEqual(HttpStatusCode.NotFound, weg.StatusCode);
            }

            var dort = (await work.Client.GetFromJsonAsync<BelegBody>($"/api/mandanten/{ziel}/belege/{verschoben.BelegId}"))!;
            Assert.AreEqual(("Email", beleg.Sha256, beleg.EingegangenAm, beleg.Postfach), (dort.Herkunft, dort.Sha256, dort.EingegangenAm, dort.Postfach));
            var zeile = (await NachrichtAsync(work)).Anhaenge.Single();
            Assert.AreEqual(("Verschoben", (Guid?)null), (zeile.Ergebnis, zeile.BelegId));

            await using var books = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            Assert.IsFalse(await books.Set<Buchung>().AnyAsync(buchung => buchung.MandantId == work.MandantId || buchung.MandantId == ziel), "The Vorschlag goes with the Beleg; nothing is booked.");
            var zielZeile = await books.Set<PostfachAnhang>().SingleAsync(anhang => anhang.MandantId == ziel);
            Assert.AreEqual((PostfachAnhangErgebnis.Uebernommen, PostfachErkennung.Keine, (Guid?)verschoben.BelegId), (zielZeile.Ergebnis, zielZeile.Erkennung, zielZeile.BelegId));
            Assert.IsNull((await books.Set<PostfachNachricht>().SingleAsync(nachricht => nachricht.MandantId == ziel)).OrdnerId);
        }
    }

    [TestMethod]
    public async Task Verschieben_ASecondAttempt_CompletesWhatTheFirstLeftHalfDone()
    {
        var (work, ziel, beleg, marker) = await ZweiMandantenAsync();
        using (work)
        {
            // The first attempt stored the file in the other Mandant and broke off before deleting it here.
            await using (var scope = s_factory.Services.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<MandantScope>().Open(ziel);
                using var inhalt = new MemoryStream(PostfachSamples.Inhalt($"rechnung-{marker}"));
                await scope.ServiceProvider.GetRequiredService<IBelegService>().AusPostfachAblegenAsync(inhalt, beleg.FileName, beleg.EingegangenAm, CancellationToken.None);
            }

            using var response = await VerschiebenAsync(work, beleg.Id, ziel, beleg.Version);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            Assert.IsEmpty(await BelegeAsync(work));
            var dort = (await work.Client.GetFromJsonAsync<BelegBody[]>($"/api/mandanten/{ziel}/belege?filter=Alle"))!;
            Assert.AreEqual(beleg.Postfach, dort.Single().Postfach);
        }
    }

    [TestMethod]
    public async Task Verschieben_IsRefused_ForABookedBeleg_AnUploadAndAnOldVersion()
    {
        var (work, ziel, beleg, _) = await ZweiMandantenAsync();
        using (work)
        {
            using (var alt = await VerschiebenAsync(work, beleg.Id, ziel, beleg.Version + 1))
            {
                Assert.AreEqual(HttpStatusCode.Conflict, alt.StatusCode);
            }

            Guid buchungId;
            await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
            {
                var stammdaten = await BuchhaltungSamples.AddStammdatenAsync(books, work.MandantId);
                var buchung = Buchung.Record(Guid.CreateVersion7(), work.MandantId, BuchhaltungSamples.Wartung(stammdaten, "WR-2026-901"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
                books.Add(buchung);
                await books.SaveChangesAsync();
                buchungId = buchung.Id;
            }

            using (var link = await work.Client.PutAsJsonAsync($"{work.Path}/belege/{beleg.Id}/buchung", new { buchungId }))
            {
                Assert.AreEqual(HttpStatusCode.OK, link.StatusCode, await link.Content.ReadAsStringAsync());
            }

            var gebucht = (await BelegeAsync(work)).Single();
            using (var refused = await VerschiebenAsync(work, gebucht.Id, ziel, gebucht.Version))
            {
                Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.AreEqual(PostfachTexte.NichtVerschiebbar(BelegFailure.BelegtBuchung), await DetailAsync(refused));
            }

            using var upload = await BelegeTests.UploadAsync(work.Client, work.Path, TestFiles.Pdf($"Upload {Guid.NewGuid():N}"), "upload.pdf");
            var hochgeladen = (await upload.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!.Beleg;
            using (var keinPostfach = await VerschiebenAsync(work, hochgeladen.Id, ziel, hochgeladen.Version))
            {
                Assert.AreEqual(HttpStatusCode.Conflict, keinPostfach.StatusCode);
                Assert.AreEqual(PostfachTexte.Fehler(PostfachImportFailure.KeinPostfachBeleg), await DetailAsync(keinPostfach));
            }

            Assert.HasCount(2, await BelegeAsync(work));
            Assert.IsEmpty((await work.Client.GetFromJsonAsync<BelegBody[]>($"/api/mandanten/{ziel}/belege?filter=Alle"))!);
        }
    }

    [TestMethod]
    public async Task Verschieben_ToAMandantThePersonDoesNotWorkIn_LooksLikeAnUnknownOne()
    {
        var (work, _, beleg, _) = await ZweiMandantenAsync();
        using (work)
        {
            using var fremd = await NewWorkspaceAsync();

            using var zuFremd = await VerschiebenAsync(work, beleg.Id, fremd.MandantId, beleg.Version);
            using var zuUnbekannt = await VerschiebenAsync(work, beleg.Id, Guid.NewGuid(), beleg.Version);
            using var zuSich = await VerschiebenAsync(work, beleg.Id, work.MandantId, beleg.Version);

            Assert.AreEqual(HttpStatusCode.BadRequest, zuFremd.StatusCode);
            Assert.AreEqual(zuUnbekannt.StatusCode, zuFremd.StatusCode);
            var unbekannt = await FehlerAsync(zuUnbekannt);
            Assert.AreEqual(unbekannt, await FehlerAsync(zuFremd));
            Assert.AreEqual(unbekannt, await FehlerAsync(zuSich));
            Assert.HasCount(1, await BelegeAsync(work));
            Assert.IsEmpty(await BelegeAsync(fremd));
        }
    }

    // --- Log ----------------------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Log_NamesNoSubjectSenderFileFolderOrAccount()
    {
        var marker = PostfachSamples.Neu();
        var pfad = $"Posteingang/Ordner-{marker}";
        var konto = $"konto-{marker}@example.invalid";
        using var work = await NewWorkspaceAsync(pfad: pfad, konto: konto);
        var betreff = $"Betreff-{marker}";
        var absender = $"absender-{marker}@example.invalid";
        var dateiname = $"Datei-{marker}.pdf";
        var gehalten = $"Gehalten-{marker}.pdf";
        s_vorpruefung.Antworten[gehalten] = FakeVorpruefung.Nein();
        s_fakes.Microsoft.Legen(work.OrdnerKennung, new FakeNachricht(
            $"mail-{marker}",
            PostfachSamples.Empfangen,
            absender,
            betreff,
            [PostfachSamples.Pdf($"a-{marker}", dateiname), PostfachSamples.Pdf($"b-{marker}", gehalten), new FakeAnhang($"c-{marker}", $"Kaputt-{marker}.pdf", "application/pdf", [1, 2, 3])]));

        await AbholenAsync(work);
        await GelesenAsync(work);
        var zeile = (await NachrichtAsync(work, betreff)).Anhaenge.Single(anhang => anhang.Dateiname == gehalten);
        using (var uebernommen = await work.Client.PostAsync($"{work.Postfach}/anhaenge/{zeile.Id}/uebernehmen", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, uebernommen.StatusCode);
        }

        s_fakes.Anmeldung.Ungueltig[work.VerbindungId] = true;
        using (var gestoert = await work.Client.PostAsync($"{work.Postfach}/abholen", null))
        {
            Assert.AreEqual(HttpStatusCode.Conflict, gestoert.StatusCode);
        }

        var lines = s_log.Lines.ToArray();
        Assert.IsNotEmpty(lines);
        foreach (var geheim in new[] { betreff, absender, dateiname, gehalten, $"Kaputt-{marker}", pfad, konto, work.OrdnerKennung, $"mail-{marker}" })
        {
            Assert.IsFalse(lines.Any(line => line.Contains(geheim, StringComparison.OrdinalIgnoreCase)), $"The log names {geheim}.");
        }
    }
}
