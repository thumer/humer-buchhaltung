using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Steuerwissen;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static HumerBuchhaltung.Api.Tests.AssistentTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Deleting a Unterlage for good: all its versions with their sections and files go, from the newest version and based on the
/// version read; a stranger and an administrator without assignment get 404, a person who is no administrator cannot delete a
/// general one; the change log keeps each version as deleted, without its text; an old answer citing it stays readable and says
/// the source is no longer there; a preparation waiting or running skips it without an error. All texts are invented.
/// </summary>
[TestClass]
public sealed class UnterlagenLoeschenTests
{
    private static ApiFactory s_factory = null!;
    private static readonly SkriptModell s_modell = new();

    private sealed record UnterlageBody(Guid Id, string Titel, Guid? ErsetztDurchId, string Vorbereitung, int Abschnitte, int Version);

    private sealed record LoeschungBody(Guid Id, string Titel, int Fassungen);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("Assistent:FragenJeMinute", "1000"), ("Assistent:UnterlagenJeZehnMinuten", "1000"))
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

    private static object Text(string titel, string text, string art = "Notiz") =>
        new { titel, art, jahrVon = 2026, herausgeber = "Test-Redaktion (erfunden)", stand = "2026-01-01", text };

    private static async Task<UnterlageBody> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<UnterlageBody>())!;
        }
    }

    /// <summary>Until the background has prepared it (a few moments at most).</summary>
    private static async Task BereitAsync(HttpClient client, string pfad)
    {
        var bis = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < bis && (await client.GetFromJsonAsync<JsonElement>(pfad)).GetProperty("unterlage").GetProperty("vorbereitung").GetString() == "Wartet")
        {
            await Task.Delay(100);
        }
    }

    /// <summary>The stored files of these versions, and how many sections they have, as the database says.</summary>
    private static async Task<(List<string> Dateien, int Abschnitte)> GespeichertAsync(ApiFactory factory, Guid? mandantId, IReadOnlyList<Guid> ids)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        if (mandantId is { } mandant)
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return (
                await context.Set<MandantUnterlage>().Where(unterlage => ids.Contains(unterlage.Id)).Select(unterlage => unterlage.Datei).ToListAsync(),
                await context.Set<MandantUnterlageAbschnitt>().CountAsync(abschnitt => ids.Contains(abschnitt.UnterlageId)));
        }

        var allgemein = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await allgemein.Set<Unterlage>().Where(unterlage => ids.Contains(unterlage.Id)).Select(unterlage => unterlage.Datei).ToListAsync(),
            await allgemein.Set<UnterlageAbschnitt>().CountAsync(abschnitt => ids.Contains(abschnitt.UnterlageId)));
    }

    private static async Task<bool> DateiDaAsync(ApiFactory factory, string datei)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await using var inhalt = await scope.ServiceProvider.GetRequiredService<IDocumentStore>().OpenReadAsync(datei, CancellationToken.None);
        return inhalt is not null;
    }

    /// <summary>The entries „deleted“ of these versions; the test reads past the filter of the Mandant, limited to their IDs.</summary>
    private static async Task<List<AuditEntry>> ProtokollAsync(ApiFactory factory, IReadOnlyList<Guid> ids)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var keys = ids.Select(id => id.ToString()).ToList();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(entry => keys.Contains(entry.EntityId) && entry.Action == AuditAction.Deleted)
            .ToListAsync();
    }

    [TestMethod]
    public async Task Loeschen_RemovesEveryVersionWithSectionsAndFiles_AndTheChangeLogKeepsThemWithoutText()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var wort = $"Loeschwort{Guid.NewGuid():N}"[..22];
        var erste = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Erste Fassung", $"# Teil eins\n\nDas {wort} in der ersten Fassung.\n\n# Teil zwei\n\nNoch ein Absatz.")));
        var zweite = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/{erste.Id}/ersetzen/text", Text("Zweite Fassung", $"Das {wort} in der zweiten Fassung.")));
        var dritte = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/{zweite.Id}/ersetzen/text", Text("Dritte Fassung", $"Das {wort} in der dritten Fassung.")));
        var andere = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Bleibt stehen", "Eine andere Notiz, die bleibt.")));
        Guid[] kette = [erste.Id, zweite.Id, dritte.Id];
        var (dateien, abschnitte) = await GespeichertAsync(s_factory, work.MandantId, kette);

        using var antwort = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{dritte.Id}?version={dritte.Version}");
        var loeschung = await antwort.Content.ReadFromJsonAsync<LoeschungBody>();
        var nachher = await GespeichertAsync(s_factory, work.MandantId, kette);
        var liste = (await work.Client.GetFromJsonAsync<UnterlageBody[]>($"{work.Path}/unterlagen"))!;
        var gelesen = new List<HttpStatusCode>();
        foreach (var id in kette)
        {
            using var lesen = await work.Client.GetAsync($"{work.Path}/unterlagen/{id}");
            using var datei = await work.Client.GetAsync($"{work.Path}/unterlagen/{id}/datei");
            gelesen.AddRange([lesen.StatusCode, datei.StatusCode]);
        }

        var protokoll = await ProtokollAsync(s_factory, kette);

        Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode);
        Assert.AreEqual((dritte.Id, "Dritte Fassung", 3), (loeschung!.Id, loeschung.Titel, loeschung.Fassungen));
        Assert.AreEqual((3, 4), (dateien.Count, abschnitte), "Before: three versions with their sections.");
        Assert.AreEqual((0, 0), (nachher.Dateien.Count, nachher.Abschnitte), "Every version and every section is gone.");
        foreach (var datei in dateien)
        {
            Assert.IsFalse(await DateiDaAsync(s_factory, datei), "The stored files go along.");
        }

        Assert.IsTrue(gelesen.All(code => code == HttpStatusCode.NotFound), string.Join(", ", gelesen));
        Assert.AreEqual(andere.Id, liste.Single().Id, "Another Unterlage of the Mandant stays.");
        Assert.HasCount(3, protokoll, "One entry per version, as deleted.");
        Assert.IsTrue(protokoll.All(entry => entry.EntityType == nameof(MandantUnterlage) && entry.MandantId == work.MandantId && entry.ActorId == work.User.Id));
        Assert.IsTrue(protokoll.Any(entry => entry.Changes.Any(change => change.Field == "Titel" && change.Before == "Erste Fassung" && change.After is null)), "The log keeps what was deleted.");
        Assert.IsFalse(protokoll.Any(entry => entry.Changes.Any(change => (change.Before ?? string.Empty).Contains(wort, StringComparison.Ordinal))), "No text of the Unterlage in the change log.");
    }

    [TestMethod]
    public async Task Loeschen_GoesFromTheNewestVersion_BasedOnTheVersionRead()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var alt = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Alte Fassung", "Der Testtext der alten Fassung.")));
        var neu = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/{alt.Id}/ersetzen/text", Text("Neue Fassung", "Der Testtext der neuen Fassung.")));
        var geaendert = await OkAsync(await work.Client.PutAsJsonAsync($"{work.Path}/unterlagen/{neu.Id}", new { titel = "Neue Fassung, geändert", art = "Notiz", jahrVon = 2026, herausgeber = "Test-Redaktion (erfunden)", stand = "2026-01-01", version = neu.Version }));

        using var ueberAlte = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{alt.Id}?version={alt.Version + 1}");
        using var veraltet = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{neu.Id}?version={neu.Version}");
        using var ohneVersion = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{neu.Id}");
        var liste = (await work.Client.GetFromJsonAsync<UnterlageBody[]>($"{work.Path}/unterlagen"))!;

        Assert.AreEqual(HttpStatusCode.Conflict, ueberAlte.StatusCode);
        StringAssert.Contains((await ueberAlte.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "neueste Fassung");
        Assert.AreEqual(HttpStatusCode.Conflict, veraltet.StatusCode, "Changed meanwhile: the person decides again with what is there now.");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneVersion.StatusCode);
        Assert.HasCount(2, liste, "Nothing was deleted.");
        Assert.AreNotEqual(neu.Version, geaendert.Version);
    }

    [TestMethod]
    public async Task Loeschen_OfAMandant_StrangerAndAdministratorWithoutAssignmentGet404()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var notiz = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Eigene Notiz", "Die Testnotiz gehört nur diesem Mandanten.")));
        using var fremd = await NewWorkspaceAsync(s_factory);
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var a = admin;

        using var vomFremden = await fremd.Client.DeleteAsync($"{work.Path}/unterlagen/{notiz.Id}?version={notiz.Version}");
        using var ueberEigenenMandanten = await fremd.Client.DeleteAsync($"{fremd.Path}/unterlagen/{notiz.Id}?version={notiz.Version}");
        using var vomAdministrator = await admin.DeleteAsync($"{work.Path}/unterlagen/{notiz.Id}?version={notiz.Version}");
        using var alsAllgemeine = await admin.DeleteAsync($"/api/admin/unterlagen/{notiz.Id}?version={notiz.Version}");
        var liste = (await work.Client.GetFromJsonAsync<UnterlageBody[]>($"{work.Path}/unterlagen"))!;

        Assert.AreEqual(HttpStatusCode.NotFound, vomFremden.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, ueberEigenenMandanten.StatusCode, "Through another Mandant it is not found either.");
        Assert.AreEqual(HttpStatusCode.NotFound, vomAdministrator.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, alsAllgemeine.StatusCode, "A Unterlage of a Mandant is no general one.");
        Assert.AreEqual(notiz.Id, liste.Single().Id, "It stays.");
    }

    [TestMethod]
    public async Task Loeschen_General_OnlyAdministrators_AndTheLogKeepsItAsAdministrative()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (person, _) = await s_factory.SignInNewUserAsync();
        using var a = admin;
        using var p = person;
        var unterlage = await OkAsync(await admin.PostAsJsonAsync("/api/admin/unterlagen/text", Text("Allgemeine Testanleitung zum Löschen", "Ein erfundener Text für alle.", art: "Anleitung")));
        var (dateien, _) = await GespeichertAsync(s_factory, null, [unterlage.Id]);

        using var vonPerson = await person.DeleteAsync($"/api/admin/unterlagen/{unterlage.Id}?version={unterlage.Version}");
        using var nochDa = await person.GetAsync($"/api/unterlagen/{unterlage.Id}");
        using var vomAdministrator = await admin.DeleteAsync($"/api/admin/unterlagen/{unterlage.Id}?version={unterlage.Version}");
        using var weg = await person.GetAsync($"/api/unterlagen/{unterlage.Id}");
        var protokoll = await ProtokollAsync(s_factory, [unterlage.Id]);

        Assert.AreEqual(HttpStatusCode.Forbidden, vonPerson.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, nochDa.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, vomAdministrator.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, weg.StatusCode);
        Assert.IsFalse(await DateiDaAsync(s_factory, dateien.Single()));
        var eintrag = protokoll.Single();
        Assert.AreEqual(("Unterlage", true, (Guid?)null), (eintrag.EntityType, eintrag.IsAdministrative, eintrag.MandantId));
    }

    [TestMethod]
    public async Task OldThread_CitingADeletedUnterlage_StaysReadable_AndSaysTheSourceIsNoLongerThere()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var wort = $"Zitatwort{Guid.NewGuid():N}"[..22];
        var geht = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Notiz, die gelöscht wird", $"Das {wort} beträgt im Testjahr vier Testeinheiten.")));
        var bleibt = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Notiz, die bleibt", $"Das {wort} gilt auch hier, sagt die zweite Notiz.")));
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{geht.Id}");
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{bleibt.Id}");
        var marke = Guid.NewGuid().ToString("N");
        s_modell.Skripte[marke] = (_, ergebnisse) => ergebnisse.Count == 0
            ? SkriptModell.Rufe(("steuerwissen_suchen", $$"""{ "frage": "Wie hoch ist das {{wort}}?", "jahr": 2026 }"""))
            : SkriptModell.Text("Laut [V1] und [V2] beträgt es vier Testeinheiten.");
        var thread = await NewThreadAsync(work);
        var vorher = (await AskAsync(work, thread.Kopf.Id, $"Wie hoch? {marke}")).Nachrichten.Last();

        using var loeschen = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{geht.Id}?version={geht.Version}");
        using var lesen = await work.Client.GetAsync($"{work.Assistent}/threads/{thread.Kopf.Id}");
        var antwort = (await lesen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("nachrichten").EnumerateArray().Last();
        var verweise = antwort.GetProperty("verweise").EnumerateArray().ToList();

        Assert.HasCount(2, vorher.Verweise, string.Join(" | ", vorher.Verweise.Select(verweis => verweis.Bezeichnung)));
        Assert.AreEqual(HttpStatusCode.OK, loeschen.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, lesen.StatusCode, "The old thread stays readable.");
        Assert.AreEqual(vorher.Text, antwort.GetProperty("text").GetString(), "The answer stays as it was written.");
        var weg = verweise.Single(verweis => verweis.GetProperty("kennung").GetString()!.StartsWith(geht.Id.ToString(), StringComparison.Ordinal));
        var da = verweise.Single(verweis => verweis.GetProperty("kennung").GetString()!.StartsWith(bleibt.Id.ToString(), StringComparison.Ordinal));
        Assert.IsTrue(weg.GetProperty("nichtMehrHinterlegt").GetBoolean(), "The citation says its source is no longer there.");
        StringAssert.Contains(weg.GetProperty("bezeichnung").GetString(), "Notiz, die gelöscht wird", "Its label is a copy and stays.");
        Assert.IsFalse(da.TryGetProperty("nichtMehrHinterlegt", out _), "A citation of a Unterlage still there is as before.");
    }

    [TestMethod]
    public async Task Loeschen_WhileWaitingForItsPreparation_TheBackgroundSkipsItWithoutAnError()
    {
        var log = new CapturingLoggerProvider();
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, new SkriptModell());
                services.AddSingleton<ILoggerProvider>(log);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var dienst = factory.Services.GetServices<IHostedService>().OfType<UnterlagenVorbereitung>().Single();
        await dienst.StopAsync(CancellationToken.None);
        var wartet = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Wartet noch", "Ein Testtext, der in der Warteschlange steht.")));

        using var loeschen = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{wartet.Id}?version={wartet.Version}");
        await dienst.StartAsync(CancellationToken.None);
        var danach = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Danach", "Ein Testtext nach dem gelöschten.")));
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{danach.Id}");
        var bereit = (await work.Client.GetFromJsonAsync<JsonElement>($"{work.Path}/unterlagen/{danach.Id}")).GetProperty("unterlage").GetProperty("vorbereitung").GetString();

        Assert.AreEqual(HttpStatusCode.OK, loeschen.StatusCode, "Deleting does not wait for the preparation.");
        Assert.AreEqual("Bereit", bereit, "The queue went on past the deleted one.");
        Assert.IsFalse(log.Lines.Any(line => line.Contains(wartet.Id.ToString(), StringComparison.Ordinal) && line.Contains("failed", StringComparison.Ordinal)), string.Join("\n", log.Lines.Where(line => line.Contains(wartet.Id.ToString(), StringComparison.Ordinal))));
    }

    [TestMethod]
    public async Task Loeschen_WhileItIsBeingEmbedded_TheBackgroundStopsCalmly()
    {
        var log = new CapturingLoggerProvider();
        var modell = new GebremstesModell();
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
                services.AddSingleton<ILoggerProvider>(log);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var unterlage = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Wird eingebettet", "# Erster Teil\n\nEin Testtext.\n\n# Zweiter Teil\n\nNoch ein Testtext.")));
        await modell.Begonnen.Task.WaitAsync(TimeSpan.FromSeconds(30));

        using var loeschen = await work.Client.DeleteAsync($"{work.Path}/unterlagen/{unterlage.Id}?version={unterlage.Version}");
        modell.Freigabe.SetResult();
        var bis = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < bis && !log.Lines.Any(line => line.Contains($"Unterlage {unterlage.Id} was deleted while it was being prepared", StringComparison.Ordinal)))
        {
            await Task.Delay(100);
        }

        var zeilen = log.Lines.Where(line => line.Contains(unterlage.Id.ToString(), StringComparison.Ordinal)).ToList();
        Assert.AreEqual(HttpStatusCode.OK, loeschen.StatusCode, "Deleting does not wait for the preparation.");
        Assert.IsTrue(zeilen.Any(line => line.Contains("was deleted while it was being prepared", StringComparison.Ordinal)), string.Join("\n", zeilen));
        Assert.IsFalse(zeilen.Any(line => line.Contains("failed", StringComparison.Ordinal) || line.Contains("Exception", StringComparison.Ordinal)), string.Join("\n", zeilen));
        Assert.AreEqual(0, (await GespeichertAsync(factory, work.MandantId, [unterlage.Id])).Abschnitte, "No vector brought a section back.");
    }

    /// <summary>Makes vectors like the scripted model, but the first request waits until released: a preparation caught in the middle.</summary>
    private sealed class GebremstesModell : IAssistentModell
    {
        private readonly SkriptModell _modell = new();
        private int _aufrufe;

        public TaskCompletionSource Begonnen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Freigabe { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsAvailable => true;

        public string Quelle => "Test-Skript";

        public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken) => _modell.AntwortenAsync(anfrage, cancellationToken);

        public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken) => _modell.StrukturiertAsync(anfrage, cancellationToken);

        public async Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _aufrufe) == 1)
            {
                Begonnen.SetResult();
                await Freigabe.Task.WaitAsync(cancellationToken);
            }

            return await _modell.EinbettenAsync(anfrage, cancellationToken);
        }
    }
}
