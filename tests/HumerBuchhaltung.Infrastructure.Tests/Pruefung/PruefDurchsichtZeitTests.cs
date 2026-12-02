using System.Diagnostics;
using Azure.Core;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Pruefung;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Tests.Pruefung;

/// <summary>
/// The review's own time for its one call, the estimate of a call that brought no count back, and the settings. Against a
/// stand-in of the service that never answers; nothing leaves the test.
/// </summary>
[TestClass]
public sealed class PruefDurchsichtZeitTests
{
    private static AzureOpenAiAssistentModell Modell(TimeSpan timeoutDesChats) =>
        new(
            new HttpClient(new AntwortetNie()),
            new Anmeldung(),
            Options.Create(new AssistentOptions { Enabled = true, Endpoint = "https://beispiel.openai.azure.com/", Timeout = timeoutDesChats }),
            NullLogger<AzureOpenAiAssistentModell>.Instance);

    private static StrukturierteAnfrage Anfrage(TimeSpan? zeitlimit) =>
        new("Prüfe.", "Daten", PruefDurchsichtFormat.SchemaName, """{ "type": "object" }""", 100, zeitlimit);

    [TestMethod]
    public async Task Strukturiert_WithATimeOfItsOwn_EndsThenAndNotAtTheTimeOfTheChat()
    {
        var watch = Stopwatch.StartNew();

        var antwort = await Modell(TimeSpan.FromMinutes(5)).StrukturiertAsync(Anfrage(TimeSpan.FromMilliseconds(200)), CancellationToken.None);

        Assert.AreEqual(ModellProblem.NichtErreichbar, antwort.Problem);
        Assert.IsLessThan(TimeSpan.FromSeconds(30), watch.Elapsed, "Its own time, not the five minutes of the chat.");
        Assert.AreEqual(ModellVerbrauch.Keiner, antwort.Verbrauch, "No count comes back from a call that ran out of time.");
    }

    [TestMethod]
    public async Task Strukturiert_WithoutATimeOfItsOwn_KeepsTheTimeOfTheSettings()
    {
        var watch = Stopwatch.StartNew();

        var antwort = await Modell(TimeSpan.FromMilliseconds(200)).StrukturiertAsync(Anfrage(null), CancellationToken.None);

        Assert.AreEqual(ModellProblem.NichtErreichbar, antwort.Problem);
        Assert.IsLessThan(TimeSpan.FromSeconds(30), watch.Elapsed);
    }

    [TestMethod]
    public void Schaetzung_TakesTheInputFromTheLengthOfTheRequest_AndTheOutputAsTheMostAllowed()
    {
        var anfrage = new StrukturierteAnfrage(new string('a', 300), new string('b', 600), PruefDurchsichtFormat.SchemaName, new string('c', 99), PruefDurchsichtFormat.MaxAusgabeTokens);

        var schaetzung = PruefDurchsichtFormat.Schaetzung(anfrage);

        Assert.AreEqual(new ModellVerbrauch(333, 0, PruefDurchsichtFormat.MaxAusgabeTokens), schaetzung, "Three characters a token, rounded up: on the safe side.");
        Assert.IsLessThanOrEqualTo(64, PruefDurchsichtFormat.ZweckGeschaetzt.Length, "The purpose fits its column.");
    }

    [TestMethod]
    public void Optionen_DefaultIsThreeMinutes_ZeroOrHoursAreRefused()
    {
        Assert.AreEqual(TimeSpan.FromSeconds(180), new PruefDurchsichtOptions().Zeitlimit);
        Assert.IsEmpty(new PruefDurchsichtOptions().Fehler());
        Assert.HasCount(1, new PruefDurchsichtOptions { Zeitlimit = TimeSpan.Zero }.Fehler());
        Assert.HasCount(1, new PruefDurchsichtOptions { Zeitlimit = TimeSpan.FromHours(1) }.Fehler());
    }

    [TestMethod]
    public void Satz_ZuLangAndNoAnswer_SayWhatHappenedAndWhatToDo()
    {
        StringAssert.Contains(PruefDurchsichtService.Satz(ModellProblem.ZuLang), "nicht fertig geworden");
        StringAssert.Contains(PruefDurchsichtService.Satz(ModellProblem.ZuLang), "kürzeren Zeitraum");
        StringAssert.Contains(PruefDurchsichtService.Satz(ModellProblem.NichtErreichbar), "Monatslimit");
    }

    /// <summary>A service that takes the request and never answers, until the caller gives up.</summary>
    private sealed class AntwortetNie : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Not reached.");
        }
    }

    private sealed class Anmeldung : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
