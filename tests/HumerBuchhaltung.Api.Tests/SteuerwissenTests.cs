using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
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
/// The Steuerwissen through the API, with a model the test scripts: general Unterlagen kept only by administrators and read by
/// everyone, Unterlagen of a Mandant seen by nobody else, a PDF without text refused, vectors made in the background and
/// counted apart from the Mandanten, the search only over searchable versions of the year and never another Mandant's, and
/// the server marking an answer on a general question that cites no Unterlage. All texts are invented.
/// </summary>
[TestClass]
public sealed class SteuerwissenTests
{
    private static ApiFactory s_factory = null!;
    private static readonly SkriptModell s_modell = new();
    private static readonly CapturingLoggerProvider s_log = new();

    private sealed record UnterlageBody(Guid Id, string Bereich, string Titel, int JahrVon, int JahrBis, bool Aktiv, Guid? ErsetztDurchId, bool Durchsuchbar, string Vorbereitung, bool Eingebettet, int Abschnitte, int Version);

    private sealed record AbschnittBody(int Nr, int? Seite, string? Ueberschrift, string Text);

    private sealed record DetailBody(UnterlageBody Unterlage, AbschnittBody[] Abschnitte, UnterlageBody? ErsetztDurch);

    private sealed record VerbrauchBody(string Monat, long Tokens, long Limit, bool LimitErreicht);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(("Assistent:FragenJeMinute", "1000"), ("Assistent:UnterlagenJeZehnMinuten", "1000"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, s_modell);
                services.AddSingleton<ILoggerProvider>(s_log);
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static object Text(string titel, string text, int jahr = 2026, string art = "Anleitung") =>
        new { titel, art, jahrVon = jahr, herausgeber = "Test-Redaktion (erfunden)", stand = $"{jahr}-01-01", text };

    private static async Task<UnterlageBody> OkAsync(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<UnterlageBody>())!;
    }

    private static MultipartFormDataContent Pdf(byte[] inhalt, string titel = "Testanleitung als PDF", int jahr = 2026)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(titel), "titel" },
            { new StringContent("Anleitung"), "art" },
            { new StringContent(jahr.ToString(System.Globalization.CultureInfo.InvariantCulture)), "jahrVon" },
            { new StringContent("Test-Redaktion (erfunden)"), "herausgeber" },
            { new StringContent($"{jahr}-01-01"), "stand" },
        };
        var datei = new ByteArrayContent(inhalt);
        datei.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(datei, "datei", "anleitung.pdf");
        return form;
    }

    /// <summary>Until the background has made the vectors (a few moments at most).</summary>
    private static async Task<DetailBody> BereitAsync(HttpClient client, string pfad)
    {
        var bis = DateTime.UtcNow.AddSeconds(30);
        DetailBody detail;
        do
        {
            detail = (await client.GetFromJsonAsync<DetailBody>(pfad))!;
            if (detail.Unterlage.Vorbereitung != "Wartet")
            {
                return detail;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < bis);
        return detail;
    }

    [TestMethod]
    public async Task General_PdfWithText_IsCutIntoSections_AndPreparedInTheBackground_CountedApartFromTheMandanten()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var _ = admin;
        var vorher = (await admin.GetFromJsonAsync<VerbrauchBody>("/api/admin/unterlagen/verbrauch"))!;

        var unterlage = await OkAsync(await admin.PostAsync("/api/admin/unterlagen", Pdf(TestFiles.Pdf($"Der Testzuschlag {Guid.NewGuid():N} betraegt im Testjahr sieben Euro je Teststunde."))));
        var detail = await BereitAsync(admin, $"/api/unterlagen/{unterlage.Id}");
        using var datei = await admin.GetAsync($"/api/unterlagen/{unterlage.Id}/datei");
        var nachher = (await admin.GetFromJsonAsync<VerbrauchBody>("/api/admin/unterlagen/verbrauch"))!;

        Assert.AreEqual(("Bereit", true), (detail.Unterlage.Vorbereitung, detail.Unterlage.Eingebettet));
        Assert.AreEqual(1, detail.Abschnitte.Single().Seite);
        StringAssert.Contains(detail.Abschnitte.Single().Text, "Testzuschlag");
        Assert.AreEqual(HttpStatusCode.OK, datei.StatusCode);
        Assert.AreEqual("application/pdf", datei.Content.Headers.ContentType?.MediaType);
        Assert.IsGreaterThan(vorher.Tokens, nachher.Tokens, "Preparing a general Unterlage counts against the general limit of the application.");
    }

    [TestMethod]
    public async Task Upload_PdfWithoutText_OrNoPdf_IsRefusedWithASentence()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var _ = admin;

        using var scan = await admin.PostAsync("/api/admin/unterlagen", Pdf(TestFiles.Pdf(string.Empty)));
        using var bild = await admin.PostAsync("/api/admin/unterlagen", Pdf(TestFiles.Png()));

        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, scan.StatusCode);
        StringAssert.Contains((await scan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "keinen lesbaren Text");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, bild.StatusCode);
    }

    [TestMethod]
    public async Task General_OnlyAdministratorsWrite_EveryoneSignedInReads()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (person, _) = await s_factory.SignInNewUserAsync();
        using var a = admin;
        using var p = person;
        var unterlage = await OkAsync(await admin.PostAsJsonAsync("/api/admin/unterlagen/text", Text("Allgemeine Testanleitung", "Der Testbetrag ist im Testjahr gleich drei Testeinheiten.")));

        using var schreiben = await person.PostAsJsonAsync("/api/admin/unterlagen/text", Text("Von einer Person", "Darf nicht entstehen."));
        using var aendern = await person.PutAsJsonAsync($"/api/admin/unterlagen/{unterlage.Id}", new { titel = "Geändert", art = "Anleitung", jahrVon = 2026, herausgeber = "X", stand = "2026-01-01", version = unterlage.Version });
        using var ersetzen = await person.PostAsJsonAsync($"/api/admin/unterlagen/{unterlage.Id}/ersetzen/text", Text("Ersatz", "Darf nicht entstehen."));
        var lesen = (await person.GetFromJsonAsync<UnterlageBody[]>("/api/unterlagen?jahr=2026"))!;

        Assert.AreEqual(HttpStatusCode.Forbidden, schreiben.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, aendern.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, ersetzen.StatusCode);
        Assert.IsTrue(lesen.Any(entry => entry.Id == unterlage.Id), "Everyone signed in reads the general Unterlagen.");
        Assert.IsFalse(lesen.Any(entry => entry.Titel == "Von einer Person"));
    }

    [TestMethod]
    public async Task MandantUnterlagen_AreSeenByTheMandantOnly_NotByAnAdministratorWithoutAssignment()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var notiz = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Eigene Notiz", "Die Testverpflegung wird im Testjahr voll angesetzt.", art: "Notiz")));
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        var (fremder, _) = await s_factory.SignInNewUserAsync();
        using var a = admin;
        using var f = fremder;

        HttpResponseMessage[] antworten =
        [
            await admin.GetAsync($"{work.Path}/unterlagen"),
            await admin.GetAsync($"{work.Path}/unterlagen/{notiz.Id}"),
            await fremder.GetAsync($"{work.Path}/unterlagen/{notiz.Id}/datei"),
            await fremder.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Fremd", "Fremder Text.")),
            await fremder.PutAsJsonAsync($"{work.Path}/unterlagen/{notiz.Id}", new { titel = "Fremd", art = "Notiz", jahrVon = 2026, herausgeber = "X", stand = "2026-01-01", aktiv = false, version = notiz.Version }),
            await fremder.PostAsJsonAsync($"{work.Path}/unterlagen/{notiz.Id}/ersetzen/text", Text("Fremd", "Fremder Text.")),
            await fremder.PostAsync($"{work.Path}/unterlagen/{notiz.Id}/vorbereitung", null),
            await admin.GetAsync($"/api/unterlagen/{notiz.Id}"),
        ];

        try
        {
            Assert.IsTrue(antworten.All(antwort => antwort.StatusCode == HttpStatusCode.NotFound), string.Join(", ", antworten.Select(antwort => antwort.StatusCode)));
            Assert.AreEqual(notiz.Id, (await work.Client.GetFromJsonAsync<UnterlageBody[]>($"{work.Path}/unterlagen"))!.Single().Id);
        }
        finally
        {
            foreach (var antwort in antworten)
            {
                antwort.Dispose();
            }
        }
    }

    [TestMethod]
    public async Task Answer_CitesTheUnterlage_AndAnAnswerWithoutCitationIsMarkedAsNotSupported()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var wort = $"Zitierzuschlag{Guid.NewGuid():N}"[..24];
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{(await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Testnotiz zum Zuschlag", $"Der {wort} beträgt im Testjahr neun Testeinheiten.", art: "Notiz")))).Id}");
        var belegt = Guid.NewGuid().ToString("N");
        var unbelegt = Guid.NewGuid().ToString("N");
        s_modell.Skripte[belegt] = (_, ergebnisse) => ergebnisse.Count == 0
            ? SkriptModell.Rufe(("steuerwissen_suchen", $$"""{ "frage": "Wie hoch ist der {{wort}}?", "jahr": 2026 }"""))
            : SkriptModell.Text("Laut [V1] beträgt er neun Testeinheiten.");
        s_modell.Skripte[unbelegt] = (_, ergebnisse) => ergebnisse.Count == 0
            ? SkriptModell.Rufe(("steuerwissen_suchen", """{ "frage": "Wie hoch ist die Testgrenze ohne Unterlage?", "jahr": 2026 }"""))
            : SkriptModell.Text("Die Testgrenze beträgt 55.000 Testeinheiten.");
        var thread = await NewThreadAsync(work);

        var mitZitat = (await AskAsync(work, thread.Kopf.Id, $"Wie hoch ist der Zuschlag? {belegt}")).Nachrichten.Last();
        var ohneZitat = (await AskAsync(work, thread.Kopf.Id, $"Und die Grenze? {unbelegt}")).Nachrichten.Last();

        var verweis = mitZitat.Verweise.Single();
        Assert.AreEqual(("EigeneUnterlage", 2026), (verweis.Art, verweis.Jahr));
        StringAssert.Contains(verweis.Bezeichnung, "2026", "Source and year are visible in the citation.");
        Assert.DoesNotContain(AssistentRegeln.AusAllgemeinemWissen, mitZitat.Text);
        StringAssert.EndsWith(ohneZitat.Text, AssistentRegeln.AusAllgemeinemWissen, "Whatever the model wrote: without a citation the answer is marked.");
        Assert.IsFalse(s_log.Lines.Any(line => line.Contains(wort, StringComparison.Ordinal)), "No text of a Unterlage in the log.");
    }

    [TestMethod]
    public async Task Search_NeverFindsAnotherMandantsUnterlage_NorReplacedInactiveOrOtherYearsVersions()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        using var fremd = await NewWorkspaceAsync(s_factory);
        var stichwort = $"Prueffeld{Guid.NewGuid():N}"[..20];
        await OkAsync(await fremd.Client.PostAsJsonAsync($"{fremd.Path}/unterlagen/text", Text("Fremde Notiz", $"Das {stichwort} gehört dem anderen Mandanten.", art: "Notiz")));
        var alt = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Alte Fassung", $"Das {stichwort} galt in der alten Fassung.")));
        var neu = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/{alt.Id}/ersetzen/text", Text("Neue Fassung", $"Das {stichwort} gilt in der neuen Fassung.")));
        var aus = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Abgeschaltet", $"Das {stichwort} aus einer abgeschalteten Unterlage.")));
        await OkAsync(await work.Client.PutAsJsonAsync($"{work.Path}/unterlagen/{aus.Id}", new { titel = "Abgeschaltet", art = "Anleitung", jahrVon = 2026, herausgeber = "Test-Redaktion (erfunden)", stand = "2026-01-01", aktiv = false, version = aus.Version }));
        await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Anderes Jahr", $"Das {stichwort} im Jahr davor.", jahr: 2025)));
        var gelesen = new ConcurrentQueue<string>();
        var marke = Guid.NewGuid().ToString("N");
        var marke2027 = Guid.NewGuid().ToString("N");
        foreach (var (key, jahr) in new[] { (marke, 2026), (marke2027, 2027) })
        {
            s_modell.Skripte[key] = (_, ergebnisse) =>
            {
                if (ergebnisse.Count == 0)
                {
                    return SkriptModell.Rufe(("steuerwissen_suchen", $$"""{ "frage": "Was gilt für das {{stichwort}}?", "jahr": {{jahr}} }"""));
                }

                gelesen.Enqueue(ergebnisse.Single().Ergebnis);
                return SkriptModell.Text("Gelesen.");
            };
        }

        var thread = await NewThreadAsync(work);
        await AskAsync(work, thread.Kopf.Id, $"Was gilt? {marke}");
        await AskAsync(work, thread.Kopf.Id, $"Und 2027? {marke2027}");

        var ergebnis2026 = gelesen.First();
        var ergebnis2027 = JsonDocument.Parse(gelesen.Last()).RootElement;
        StringAssert.Contains(ergebnis2026, "neuen Fassung");
        Assert.DoesNotContain("alten Fassung", ergebnis2026, "A replaced version is not searched.");
        Assert.DoesNotContain("abgeschalteten", ergebnis2026, "An inactive version is not searched.");
        Assert.DoesNotContain("anderen Mandanten", ergebnis2026, "Another Mandant's Unterlage is never searched.");
        Assert.DoesNotContain("Jahr davor", ergebnis2026, "A Unterlage of another year is not searched.");
        Assert.AreEqual(0, ergebnis2027.GetProperty("treffer").GetArrayLength(), "No Unterlage for 2027.");
        Assert.IsTrue(ergebnis2027.GetProperty("vorhandeneJahre").EnumerateArray().Any(jahr => jahr.GetInt32() == 2026));
        var alte = (await work.Client.GetFromJsonAsync<DetailBody>($"{work.Path}/unterlagen/{alt.Id}"))!;
        Assert.AreEqual((neu.Id, false), (alte.Unterlage.ErsetztDurchId, alte.Unterlage.Durchsuchbar), "The old version stays readable, replaced.");
    }

    [TestMethod]
    public async Task Preparation_ServiceDown_FailsCalmly_AndTheSearchGoesByWords()
    {
        var modell = new SkriptModell { EinbettenProblem = ModellProblem.NichtErreichbar };
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var stichwort = $"Notfallwort{Guid.NewGuid():N}"[..22];
        var unterlage = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Ohne Vektoren", $"Das {stichwort} steht hier.")));
        var marke = Guid.NewGuid().ToString("N");
        string? ergebnis = null;
        modell.Skripte[marke] = (_, ergebnisse) =>
        {
            if (ergebnisse.Count == 0)
            {
                return SkriptModell.Rufe(("steuerwissen_suchen", $$"""{ "frage": "Was steht zum {{stichwort}}?", "jahr": 2026 }"""));
            }

            ergebnis = ergebnisse.Single().Ergebnis;
            return SkriptModell.Text("Laut [V1] steht es da.");
        };

        var detail = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{unterlage.Id}");
        var thread = await NewThreadAsync(work);
        var antwort = (await AskAsync(work, thread.Kopf.Id, $"Was steht da? {marke}")).Nachrichten.Last();

        Assert.AreEqual(("Fehlgeschlagen", false), (detail.Unterlage.Vorbereitung, detail.Unterlage.Eingebettet));
        StringAssert.Contains(ergebnis, stichwort, "Found by words without vectors.");
        Assert.AreEqual("EigeneUnterlage", antwort.Verweise.Single().Art);
    }

    [TestMethod]
    public async Task Preparation_CanBeRepeated()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var stichwort = $"Wortsuche{Guid.NewGuid():N}"[..20];
        var unterlage = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Wortsuche", $"Das {stichwort} wird nach Worten gefunden.")));
        var bereit = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{unterlage.Id}");

        using var nochmal = await work.Client.PostAsync($"{work.Path}/unterlagen/{unterlage.Id}/vorbereitung", null);
        var wieder = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{unterlage.Id}");

        Assert.AreEqual("Bereit", bereit.Unterlage.Vorbereitung);
        Assert.AreEqual(HttpStatusCode.OK, nochmal.StatusCode);
        Assert.AreEqual("Bereit", wieder.Unterlage.Vorbereitung);
    }

    [TestMethod]
    public async Task Search_FindsWordsWrittenWithoutUmlautsOrSharpS_ThroughThePatternOfTheDatabase()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var kennung = $"Kennung{Guid.NewGuid():N}"[..16];
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{(await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Testnotiz zur Fläche", $"Die Größe der Grundstücksfläche in der Teststraße ist maßgeblich ({kennung}).", art: "Notiz")))).Id}");
        var marke = Guid.NewGuid().ToString("N");
        string? ergebnis = null;
        s_modell.Skripte[marke] = (_, ergebnisse) =>
        {
            if (ergebnisse.Count == 0)
            {
                return SkriptModell.Rufe(("steuerwissen_suchen", """{ "frage": "Groesse der Grundstuecksflaeche in der Teststrasse", "jahr": 2026 }"""));
            }

            ergebnis = ergebnisse.Single().Ergebnis;
            return SkriptModell.Text("Gelesen.");
        };

        await AskAsync(work, (await NewThreadAsync(work)).Kopf.Id, $"Wie groß? {marke}");

        StringAssert.Contains(ergebnis, kennung, "„oe“, „ue“, „ae“ and „ss“ find „ö“, „ü“, „ä“ and „ß“ also when the database picks the sections.");
    }

    [TestMethod]
    public async Task Replace_SameVersionTwiceAtOnce_OneStands_TheOthersAreAnsweredAsReplaced()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var alt = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Erste Fassung", "Der Testwert der ersten Fassung.")));

        var antworten = await Task.WhenAll(Enumerable.Range(1, 4).Select(nummer =>
            work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/{alt.Id}/ersetzen/text", Text($"Fassung {nummer}", $"Der Testwert der Fassung {nummer}."))));
        var codes = antworten.Select(antwort => antwort.StatusCode).ToList();
        foreach (var antwort in antworten)
        {
            antwort.Dispose();
        }

        var liste = (await work.Client.GetFromJsonAsync<UnterlageBody[]>($"{work.Path}/unterlagen"))!;
        Assert.AreEqual(1, codes.Count(code => code == HttpStatusCode.OK), string.Join(", ", codes));
        Assert.AreEqual(3, codes.Count(code => code == HttpStatusCode.Conflict), string.Join(", ", codes));
        Assert.HasCount(2, liste, "The old version and the one new version that stood; nothing of the others is left.");
    }

    [TestMethod]
    public async Task Upload_IsBoundedPerPerson_TheNextOneIsAnsweredWith429_AnotherPersonGoesOn()
    {
        await using var factory = new ApiFactory(("Assistent:UnterlagenJeZehnMinuten", "2"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, new SkriptModell());
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        using var andere = await NewWorkspaceAsync(factory);
        var erste = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Erste", "Der erste Testtext.")));

        using var vorbereiten = await work.Client.PostAsync($"{work.Path}/unterlagen/{erste.Id}/vorbereitung", null);
        using var dritte = await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Dritte", "Der dritte Testtext."));
        using var fremd = await andere.Client.PostAsJsonAsync($"{andere.Path}/unterlagen/text", Text("Andere", "Ein Testtext einer anderen Person."));
        using var lesen = await work.Client.GetAsync($"{work.Path}/unterlagen");

        Assert.AreEqual(HttpStatusCode.OK, vorbereiten.StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, dritte.StatusCode);
        StringAssert.Contains((await dritte.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "zehn Minuten");
        Assert.AreEqual(HttpStatusCode.OK, fremd.StatusCode, "Counted per person.");
        Assert.AreEqual(HttpStatusCode.OK, lesen.StatusCode, "Reading is not bounded.");
    }

    [TestMethod]
    public async Task Steuerwissen_CountsApartFromTheChat_ItsLimitNeverBlocksTheChat()
    {
        var modell = new SkriptModell();
        await using var factory = new ApiFactory(("Assistent:MonatslimitTokensSteuerwissen", "1"), ("Assistent:FragenJeMinute", "1000"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var erste = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{(await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Erstes Buch", "Ein langer erfundener Testtext über die Musterpauschale.")))).Id}");
        var zweite = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{(await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Zweites Buch", "Noch ein erfundener Testtext über die Mustergrenze.")))).Id}");
        var vorher = (await work.Client.GetFromJsonAsync<JsonElement>(work.Assistent)).GetProperty("verbrauch");
        var marke = Guid.NewGuid().ToString("N");
        modell.Skripte[marke] = (_, _) => SkriptModell.Text("Der Chat antwortet.");

        var antwort = (await AskAsync(work, (await NewThreadAsync(work)).Kopf.Id, $"Geht der Chat? {marke}")).Nachrichten.Last();

        Assert.AreEqual(("Bereit", true), (erste.Unterlage.Vorbereitung, erste.Unterlage.Eingebettet));
        Assert.AreEqual("Fehlgeschlagen", zweite.Unterlage.Vorbereitung, "The limit of the Steuerwissen is reached: no more vectors this month.");
        Assert.IsGreaterThan(0L, vorher.GetProperty("steuerwissenTokens").GetInt64());
        Assert.IsTrue(vorher.GetProperty("steuerwissenLimitErreicht").GetBoolean());
        Assert.AreEqual((0L, false), (vorher.GetProperty("tokens").GetInt64(), vorher.GetProperty("limitErreicht").GetBoolean()), "The vectors do not count against the chat.");
        Assert.AreEqual("Der Chat antwortet.", antwort.Text);
    }

    [TestMethod]
    public async Task Start_PreparesWhatWaited_AndMakesVectorsOfAnotherLengthAgain()
    {
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, new SkriptModell());
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var wartet = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Wartet", "Ein Testtext, der nach dem Neustart vorbereitet wird.")));
        var kurz = await OkAsync(await work.Client.PostAsJsonAsync($"{work.Path}/unterlagen/text", Text("Kurze Vektoren", "Ein Testtext mit Vektoren einer anderen Länge.")));
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{wartet.Id}");
        await BereitAsync(work.Client, $"{work.Path}/unterlagen/{kurz.Id}");

        // Stopped, as before a restart; meanwhile one version waits and one has vectors of another length.
        var dienst = factory.Services.GetServices<IHostedService>().OfType<UnterlagenVorbereitung>().Single();
        await dienst.StopAsync(CancellationToken.None);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(work.MandantId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await context.Set<MandantUnterlage>().SingleAsync(unterlage => unterlage.Id == wartet.Id)).NeuVorbereiten();
            foreach (var abschnitt in await context.Set<MandantUnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == kurz.Id).ToListAsync())
            {
                abschnitt.Einbetten(new byte[8]);
            }

            await context.SaveChangesAsync();
        }

        var vorStart = (await work.Client.GetFromJsonAsync<DetailBody>($"{work.Path}/unterlagen/{wartet.Id}"))!;
        await dienst.StartAsync(CancellationToken.None);
        var nachStart = await BereitAsync(work.Client, $"{work.Path}/unterlagen/{wartet.Id}");
        var laengen = await VektorlaengenAsync(factory, work.MandantId, kurz.Id, SkriptModell.Dimensionen * sizeof(float));

        Assert.AreEqual("Wartet", vorStart.Unterlage.Vorbereitung);
        Assert.AreEqual("Bereit", nachStart.Unterlage.Vorbereitung, "What waited at the start is prepared without anyone starting it again.");
        Assert.IsTrue(laengen.All(laenge => laenge == SkriptModell.Dimensionen * sizeof(float)), string.Join(", ", laengen));
    }

    /// <summary>The lengths of the vectors of a Unterlage, once they all have the one expected (a few moments at most).</summary>
    private static async Task<List<int?>> VektorlaengenAsync(ApiFactory factory, Guid mandantId, Guid unterlageId, int erwartet)
    {
        var bis = DateTime.UtcNow.AddSeconds(30);
        List<int?> laengen;
        do
        {
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
            laengen = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<MandantUnterlageAbschnitt>()
                .Where(abschnitt => abschnitt.UnterlageId == unterlageId)
                .Select(abschnitt => abschnitt.Einbettung == null ? (int?)null : abschnitt.Einbettung.Length)
                .ToListAsync();
            if (laengen.All(laenge => laenge == erwartet))
            {
                return laengen;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < bis);
        return laengen;
    }
}
