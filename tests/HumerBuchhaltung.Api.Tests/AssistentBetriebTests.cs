using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static HumerBuchhaltung.Api.Tests.AssistentTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Assistent under the settings of operation, each with its own application: the monthly limit (a sentence instead of
/// a call outside), the limit of questions per minute, a model that is not set up, and the demo mode with its stand-in.
/// </summary>
[TestClass]
public sealed class AssistentBetriebTests
{
    private sealed record StatusBody(bool Verfuegbar, string? Quelle, VerbrauchBody Verbrauch);

    private sealed record VerbrauchBody(
        string Monat,
        long Tokens,
        long Limit,
        bool LimitErreicht,
        decimal? Euro,
        string? PreisStand,
        long GuenstigTokens = 0,
        long GuenstigLimit = 0,
        bool GuenstigLimitErreicht = false);

    private static readonly (string, string)[] Testpreise =
    [
        ("Assistent:Preise:EingabeJeMillion", "2.1877"),
        ("Assistent:Preise:GecachteEingabeJeMillion", "0.1094"),
        ("Assistent:Preise:AusgabeJeMillion", "10.9384"),
        ("Assistent:Preise:Stand", "Testpreise"),
    ];

    /// <summary>Two structured answers in the given tiers, for the open Mandant, through the metered model every part gets.</summary>
    private static async Task<StrukturierteAntwort[]> StrukturiertAsync(ApiFactory factory, Guid mandantId, params ModellStufe[] stufen)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var gemessen = scope.ServiceProvider.GetRequiredService<IAssistentModell>();
        var antworten = new List<StrukturierteAntwort>();
        foreach (var stufe in stufen)
        {
            var zweck = stufe == ModellStufe.Guenstig ? "postfach_test" : "pruefung_test";
            antworten.Add(await gemessen.StrukturiertAsync(new StrukturierteAnfrage("Prüfe.", "Daten", zweck, """{ "type": "object" }""", 1000, Stufe: stufe), CancellationToken.None));
        }

        return [.. antworten];
    }

    [TestMethod]
    public async Task CheapTier_HasItsOwnLimit_NeverBlocksTheChat_AndIsPricedAtItsOwnPrices()
    {
        var modell = new SkriptModell { TokensJeAufruf = 400_000 };
        await using var factory = new ApiFactory(
            [
                ("Assistent:MonatslimitTokensPostfach", "300000"),
                ("Assistent:GuenstigesDeployment", "gpt-6-luna"),
                ("Assistent:GuenstigePreise:EingabeJeMillion", "0.11"),
                ("Assistent:GuenstigePreise:AusgabeJeMillion", "0.55"),
                ("Assistent:GuenstigePreise:Stand", "Testpreise günstig"),
                .. Testpreise,
            ])
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);

        var antworten = await StrukturiertAsync(factory, work.MandantId, ModellStufe.Guenstig, ModellStufe.Guenstig, ModellStufe.Standard);
        var thread = await NewThreadAsync(work);
        var gelesen = await AskAsync(work, thread.Kopf.Id, "Und jetzt eine Frage?");
        var status = (await work.Client.GetFromJsonAsync<StatusBody>(work.Assistent))!;

        Assert.AreEqual("{}", antworten[0].Json);
        Assert.AreEqual(ModellProblem.LimitErreicht, antworten[1].Problem, "The cheap tier stops at its own limit.");
        Assert.AreEqual("{}", antworten[2].Json, "Its full limit does not block another structured answer …");
        Assert.AreNotEqual("Limit", gelesen.Nachrichten.Last().Art, "… nor the chat.");
        Assert.AreEqual(3, modell.Aufrufe, "Only the refused call stayed home.");
        Assert.AreEqual((1_000_000L, 2_000_000L, false), (status.Verbrauch.Tokens, status.Verbrauch.Limit, status.Verbrauch.LimitErreicht), "The cheap tier does not count into the chat.");
        Assert.AreEqual((500_000L, 300_000L, true), (status.Verbrauch.GuenstigTokens, status.Verbrauch.GuenstigLimit, status.Verbrauch.GuenstigLimitErreicht));
        Assert.AreEqual(4.04m, status.Verbrauch.Euro, "0,8 Mio. × 2,1877 + 0,2 Mio. × 10,9384 for the chat, 0,4 Mio. × 0,11 + 0,1 Mio. × 0,55 for the cheap tier.");
        Assert.AreEqual("Testpreise", status.Verbrauch.PreisStand);

        await using var daten = StandaloneAppDbContext.Create(factory.ConnectionString);
        var zeilen = await daten.Set<AssistentVerbrauch>().IgnoreQueryFilters().Where(zeile => zeile.MandantId == work.MandantId).ToListAsync();
        Assert.AreEqual(ModellStufe.Guenstig, zeilen.Single(zeile => zeile.Zweck == "postfach_test").Stufe, "Recorded in the tier it was asked in.");
        Assert.IsTrue(zeilen.Where(zeile => zeile.Zweck != "postfach_test").All(zeile => zeile.Stufe == ModellStufe.Standard));
    }

    [TestMethod]
    public async Task ChatLimitReached_DoesNotBlockTheCheapTier_WhichWithoutItsOwnDeploymentCostsTheStandardPrices()
    {
        var modell = new SkriptModell { TokensJeAufruf = 400_000 };
        await using var factory = new ApiFactory([("Assistent:MonatslimitTokens", "300000"), ("Assistent:MonatslimitTokensPostfach", "1000000"), .. Testpreise])
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);

        var antworten = await StrukturiertAsync(factory, work.MandantId, ModellStufe.Standard, ModellStufe.Standard, ModellStufe.Guenstig);
        var status = (await work.Client.GetFromJsonAsync<StatusBody>(work.Assistent))!;

        Assert.AreEqual(ModellProblem.LimitErreicht, antworten[1].Problem, "The chat's limit holds for structured answers of the standard tier.");
        Assert.AreEqual("{}", antworten[2].Json, "The cheap tier still goes out: the chat's limit never blocks it.");
        Assert.AreEqual(2, modell.Aufrufe);
        Assert.AreEqual((500_000L, true), (status.Verbrauch.Tokens, status.Verbrauch.LimitErreicht));
        Assert.AreEqual((500_000L, false), (status.Verbrauch.GuenstigTokens, status.Verbrauch.GuenstigLimitErreicht));
        Assert.AreEqual(3.94m, status.Verbrauch.Euro, "Without a cheap deployment the standard one answered: all at its prices, 0,8 Mio. × 2,1877 + 0,2 Mio. × 10,9384.");
    }

    [TestMethod]
    public async Task MonthlyLimitReached_AnswersWithASentence_WithoutCallingTheModel()
    {
        var modell = new SkriptModell { TokensJeAufruf = 400 };
        await using var factory = new ApiFactory(
            ("Assistent:MonatslimitTokens", "300"),
            ("Assistent:Preise:EingabeJeMillion", "2.1877"),
            ("Assistent:Preise:GecachteEingabeJeMillion", "0.1094"),
            ("Assistent:Preise:AusgabeJeMillion", "10.9384"),
            ("Assistent:Preise:Stand", "Testpreise"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var thread = await NewThreadAsync(work);

        await AskAsync(work, thread.Kopf.Id, "Erste Frage");
        var aufrufe = modell.Aufrufe;
        var gelesen = await AskAsync(work, thread.Kopf.Id, "Zweite Frage");
        var status = (await work.Client.GetFromJsonAsync<StatusBody>(work.Assistent))!;

        Assert.AreEqual(aufrufe, modell.Aufrufe, "Nothing goes outside once the limit is reached.");
        Assert.AreEqual("Limit", gelesen.Nachrichten.Last().Art);
        StringAssert.Contains(gelesen.Nachrichten.Last().Text, "Monatslimit");
        Assert.AreEqual("Zweite Frage", gelesen.Nachrichten[^2].Text, "The question stays.");
        Assert.IsTrue(status.Verbrauch.LimitErreicht);
        Assert.AreEqual(500, status.Verbrauch.Tokens);
        Assert.AreEqual(0.00m, status.Verbrauch.Euro, "400 input and 100 output tokens cost less than half a cent.");
        Assert.AreEqual("Testpreise", status.Verbrauch.PreisStand);
    }

    [TestMethod]
    public async Task QuestionsPerMinute_AreLimitedPerPerson()
    {
        var modell = new SkriptModell();
        await using var factory = new ApiFactory(("Assistent:FragenJeMinute", "2"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        var (zweite, zweiteUser) = await factory.SignInNewUserAsync();
        using var _ = zweite;
        using var work = await NewWorkspaceAsync(factory, alsoFor: zweiteUser);
        var thread = await NewThreadAsync(work);

        await AskAsync(work, thread.Kopf.Id, "Eins");
        await AskAsync(work, thread.Kopf.Id, "Zwei");
        using var drei = await SendAsync(work.Client, work.Assistent, thread.Kopf.Id, "Drei");
        using var andere = await SendAsync(zweite, work.Assistent, thread.Kopf.Id, "Frage der zweiten Person");
        using var lesen = await work.Client.GetAsync($"{work.Assistent}/threads/{thread.Kopf.Id}");

        Assert.AreEqual(HttpStatusCode.TooManyRequests, drei.StatusCode);
        StringAssert.Contains((await drei.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "Minute");
        Assert.AreEqual(HttpStatusCode.OK, andere.StatusCode, "Another person from the same address still gets through: the limit counts per person.");
        Assert.AreEqual(HttpStatusCode.OK, lesen.StatusCode, "Reading is not limited.");
    }

    [TestMethod]
    public async Task StructuredAnswers_CountAgainstTheSameLimit_AndCannotGoAroundIt()
    {
        var modell = new SkriptModell { TokensJeAufruf = 400 };
        await using var factory = new ApiFactory(("Assistent:MonatslimitTokens", "300"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAllKeyed<IAssistentModell>(AssistentModellAnbindung.Schluessel);
                services.AddKeyedSingleton<IAssistentModell>(AssistentModellAnbindung.Schluessel, modell);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var anfrage = new StrukturierteAnfrage("Prüfe.", "Daten", "pruefung", """{ "type": "object" }""", 1000);

        StrukturierteAntwort erste, zweite;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var ohneMandant = scope.ServiceProvider.GetRequiredService<IAssistentModell>();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => ohneMandant.StrukturiertAsync(anfrage, CancellationToken.None), "No call without an open Mandant.");
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(work.MandantId);
            var gemessen = scope.ServiceProvider.GetRequiredService<IAssistentModell>();
            Assert.AreNotSame(modell, gemessen, "Whoever asks for the model gets the metered one.");
            erste = await gemessen.StrukturiertAsync(anfrage, CancellationToken.None);
            zweite = await gemessen.StrukturiertAsync(anfrage, CancellationToken.None);
        }

        var thread = await NewThreadAsync(work);
        var gelesen = await AskAsync(work, thread.Kopf.Id, "Und jetzt eine Frage?");
        var status = (await work.Client.GetFromJsonAsync<StatusBody>(work.Assistent))!;

        Assert.AreEqual("{}", erste.Json);
        Assert.AreEqual(ModellProblem.LimitErreicht, zweite.Problem, "The structured answer of another part of the application is limited as well.");
        Assert.AreEqual(1, modell.Aufrufe, "Nothing more went out.");
        Assert.AreEqual(500, status.Verbrauch.Tokens, "One place counts every call.");
        Assert.AreEqual("Limit", gelesen.Nachrichten.Last().Art);
    }

    /// <summary>The connection to the service is asked for by the metered model only; everything else gets the metered one.</summary>
    [TestMethod]
    public void TheConnectionToTheModel_IsUsedByTheMeteredModelOnly()
    {
        var nutzer = new[] { typeof(Program).Assembly, typeof(Infrastructure.DependencyInjection).Assembly, typeof(IAssistentModell).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.GetCustomAttributes(typeof(FromKeyedServicesAttribute), false).Cast<FromKeyedServicesAttribute>().Any(key => Equals(key.Key, AssistentModellAnbindung.Schluessel))))
            .Select(type => type.Name)
            .ToList();

        CollectionAssert.AreEqual(new[] { "GemessenesAssistentModell" }, nutzer);
    }

    [TestMethod]
    public async Task NotSetUp_SaysSo_AndSendsNothing()
    {
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var thread = await NewThreadAsync(work);

        var status = (await work.Client.GetFromJsonAsync<StatusBody>(work.Assistent))!;
        using var frage = await SendAsync(work.Client, work.Assistent, thread.Kopf.Id, "Wie viel Vorsteuer?");

        Assert.IsFalse(status.Verfuegbar);
        Assert.AreEqual(HttpStatusCode.Conflict, frage.StatusCode);
        StringAssert.Contains((await frage.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "nicht eingerichtet");
        Assert.AreEqual(0, (await work.Client.GetFromJsonAsync<ThreadBody>($"{work.Assistent}/threads/{thread.Kopf.Id}"))!.Kopf.Nachrichten);
    }

    [TestMethod]
    public async Task DemoMode_StandInAnswersFromTheDemoData_AndProposesACard()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var sonnenstrom = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
        var assistent = $"/api/mandanten/{sonnenstrom}/assistent";
        var geseedet = (await demo.GetFromJsonAsync<KopfBody[]>($"{assistent}/threads"))!;
        using var neu = await demo.PostAsJsonAsync($"{assistent}/threads", new { });
        var thread = (await neu.Content.ReadFromJsonAsync<ThreadBody>())!;

        using var vorsteuer = await SendAsync(demo, assistent, thread.Kopf.Id, "Wie viel Vorsteuer im 3. Quartal 2026?");
        using var buchen = await SendAsync(demo, assistent, thread.Kopf.Id, "Buche die Rechnung RE-2026-0301 von Elektro Probe über 240 € als Wartung und Reinigung");

        Assert.HasCount(4, geseedet, "The demo seeds four invented threads.");
        var beratung = (await demo.GetFromJsonAsync<ThreadBody>($"{assistent}/threads/{geseedet.Single(kopf => kopf.Titel == "Steuern sparen 2026").Id}"))!.Nachrichten.Last();
        Assert.AreEqual("Antwort", beratung.Art, beratung.Text);
        Assert.Contains("1. ", beratung.Text, "Advice from the demo data: " + beratung.Text);
        var gesaet = (await demo.GetFromJsonAsync<ThreadBody>($"{assistent}/threads/{geseedet.Single(kopf => kopf.Titel == "Kategorie der Elektro-Rechnung").Id}"))!;
        Assert.AreEqual("KategorieAendern", gesaet.Nachrichten.Last().Karten.SingleOrDefault()?.Art, string.Join(" | ", gesaet.Nachrichten.Select(nachricht => nachricht.Text)));
        var wissen = (await demo.GetFromJsonAsync<ThreadBody>($"{assistent}/threads/{geseedet.Single(kopf => kopf.Titel == "Musterpauschale").Id}"))!;
        var antworten = wissen.Nachrichten.Where(nachricht => nachricht.Rolle != "Person").ToArray();
        Assert.IsTrue(antworten[0].Verweise.Any(verweis => verweis.Art == "Unterlage"), "The question covered by the invented instruction is answered with its citation: " + antworten[0].Text);
        StringAssert.EndsWith(antworten[1].Text, AssistentRegeln.AusAllgemeinemWissen, "The question that the Unterlagen do not cover is marked by the server.");
        Assert.AreEqual(HttpStatusCode.OK, vorsteuer.StatusCode, await vorsteuer.Content.ReadAsStringAsync());
        var antwort = (await vorsteuer.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last();
        StringAssert.Contains(antwort.Text, "Kennzahl 060");
        Assert.AreEqual(("Uva", "2026-Q3"), (antwort.Verweise.Single().Art, antwort.Verweise.Single().Kennung));
        var karte = (await buchen.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last().Karten.Single();
        Assert.AreEqual("BuchungAnlegen", karte.Art);
        Assert.AreEqual((200.00m, 40.00m), (karte.Inhalt.Positionen.Single().Netto, karte.Inhalt.Positionen.Single().Umsatzsteuer));
    }

    /// <summary>The stand-in advises and points out findings for a business and a Privatperson from the tools alone, with citations.</summary>
    [TestMethod]
    public async Task DemoMode_AdviceAndFindings_AnswerWithCitations_ForABusinessAndAPrivatperson()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandanten = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!;

        async Task<NachrichtBody> FrageAsync(string art, string frage)
        {
            var mandant = mandanten.First(entry => entry.GetProperty("type").GetString() == art).GetProperty("id").GetGuid();
            var assistent = $"/api/mandanten/{mandant}/assistent";
            using var neu = await demo.PostAsJsonAsync($"{assistent}/threads", new { });
            var thread = (await neu.Content.ReadFromJsonAsync<ThreadBody>())!;
            using var antwort = await SendAsync(demo, assistent, thread.Kopf.Id, frage);
            Assert.AreEqual(HttpStatusCode.OK, antwort.StatusCode, await antwort.Content.ReadAsStringAsync());
            return (await antwort.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last();
        }

        var betrieb = await FrageAsync("Personengemeinschaft", "Wo kann ich heuer noch Steuern sparen?");
        var privat = await FrageAsync("Privatperson", "Was kann ich für 2025 noch absetzen?");
        var auffaellig = await FrageAsync("Personengemeinschaft", "Was fällt dir in den Buchungen auf?");

        foreach (var antwort in new[] { betrieb, privat, auffaellig })
        {
            Console.WriteLine(antwort.Text + "\n---");
            Assert.AreEqual("Antwort", antwort.Art, antwort.Text);
            Assert.IsNotEmpty(antwort.Verweise, antwort.Text);
            Assert.DoesNotContain("ließ sich nicht lesen", antwort.Text);
        }

        CollectionAssert.IsSubsetOf(new[] { "sieht das Steuerprofil an", "liest die Einnahmen-Ausgaben-Rechnung", "sucht in den Unterlagen" }, betrieb.Schritte);
        CollectionAssert.IsSubsetOf(new[] { "sieht das Steuerprofil an", "liest die Arbeitnehmerveranlagung", "sucht in den Unterlagen" }, privat.Schritte);
        Assert.IsTrue(privat.Verweise.Any(verweis => (verweis.Art, verweis.Kennung) == ("Veranlagung", "2025")));
        CollectionAssert.AreEqual(new[] { "sieht die Prüfhinweise an" }, auffaellig.Schritte);
        Assert.IsTrue(auffaellig.Verweise.Any(verweis => verweis.Art == "Pruefung"));
    }
}
