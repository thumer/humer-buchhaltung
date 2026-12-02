using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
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

    private sealed record VerbrauchBody(string Monat, long Tokens, long Limit, bool LimitErreicht, decimal? Euro, string? PreisStand);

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

        Assert.HasCount(3, geseedet, "The demo seeds three invented threads.");
        var gesaet = (await demo.GetFromJsonAsync<ThreadBody>($"{assistent}/threads/{geseedet.Single(kopf => kopf.Titel == "Kategorie der Elektro-Rechnung").Id}"))!;
        Assert.AreEqual("KategorieAendern", gesaet.Nachrichten.Last().Karten.SingleOrDefault()?.Art, string.Join(" | ", gesaet.Nachrichten.Select(nachricht => nachricht.Text)));
        var wissen = (await demo.GetFromJsonAsync<ThreadBody>($"{assistent}/threads/{geseedet.Single(kopf => kopf.Titel == "Musterpauschale").Id}"))!;
        var antworten = wissen.Nachrichten.Where(nachricht => nachricht.Rolle != "Person").ToArray();
        Assert.IsTrue(antworten[0].Verweise.Any(verweis => verweis.Art == "Unterlage"), "The question covered by the invented instruction is answered with its citation: " + antworten[0].Text);
        StringAssert.Contains(antworten[1].Text, "Nicht belegt", "The question that the Unterlagen do not cover is marked as not supported.");
        Assert.AreEqual(HttpStatusCode.OK, vorsteuer.StatusCode, await vorsteuer.Content.ReadAsStringAsync());
        var antwort = (await vorsteuer.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last();
        StringAssert.Contains(antwort.Text, "Kennzahl 060");
        Assert.AreEqual(("Uva", "2026-Q3"), (antwort.Verweise.Single().Art, antwort.Verweise.Single().Kennung));
        var karte = (await buchen.Content.ReadFromJsonAsync<ThreadBody>())!.Nachrichten.Last().Karten.Single();
        Assert.AreEqual("BuchungAnlegen", karte.Art);
        Assert.AreEqual((200.00m, 40.00m), (karte.Inhalt.Positionen.Single().Netto, karte.Inhalt.Positionen.Single().Umsatzsteuer));
    }
}
