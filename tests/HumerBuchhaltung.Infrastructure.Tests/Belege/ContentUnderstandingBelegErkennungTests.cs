using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Tests.Belege;

/// <summary>
/// The conversation with Content Understanding as the documentation describes it, against a recorded
/// stand-in of the service: analyzer checked and created, document sent inline with the model
/// deployments and the processing location, result polled and deleted, refusals turned into problems.
/// Nothing leaves the test.
/// </summary>
[TestClass]
public sealed class ContentUnderstandingBelegErkennungTests
{
    private const string Endpoint = "https://beispiel.cognitiveservices.azure.com/";
    private const string Result = """{ "status": "Succeeded", "result": { "contents": [{ "startPageNumber": 1, "endPageNumber": 1, "fields": { "DocumentNumber": { "type": "string", "valueString": "R-1", "confidence": 0.9 } } }] } }""";

    private static ContentUnderstandingBelegErkennung Create(FakeService service, string model, int maxSeiten = 10) =>
        new(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new BelegerkennungOptions { Enabled = true, Endpoint = Endpoint, CompletionModel = model, CompletionDeployment = model + "-dep", MaxSeiten = maxSeiten }),
            NullLogger<ContentUnderstandingBelegErkennung>.Instance);

    private static BelegErkennungEingabe Pdf(int pages = 1) =>
        new(Guid.NewGuid(), "application/pdf", new string('0', 64), 100, new MemoryStream(Encoding.Latin1.GetBytes("%PDF-1.4 " + string.Concat(Enumerable.Repeat("<< /Type /Page >> ", pages)))));

    [TestMethod]
    public async Task Erkennen_CreatesTheAnalyzer_SendsTheDocument_PollsAndDeletesTheResult()
    {
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => new HttpResponseMessage(HttpStatusCode.NotFound),
            ("PUT", "/contentunderstanding/analyzers/humerBeleg") => Accepted(HttpStatusCode.Created, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzers/humerBeleg/operations/op-1?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzers/humerBeleg/operations/op-1") => Json("""{ "status": "Succeeded" }"""),
            ("POST", "/contentunderstanding/analyzers/humerBeleg:analyze") => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-1?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzerResults/res-1") => Json(Result),
            ("DELETE", "/contentunderstanding/analyzerResults/res-1") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });

        var antwort = await Create(service, "modell-a").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.AreEqual("R-1", antwort.Beleg!.Belegnummer!.Wert);
        Assert.IsTrue(service.Requests.All(request => request.Authorization == "Bearer token-for-https://cognitiveservices.azure.com/.default"), "Signed in with Entra ID, no key.");
        var put = service.Requests.Single(request => request.Method == "PUT");
        StringAssert.Contains(put.Uri, "allowReplace=true");
        StringAssert.Contains(put.Body, "\"completion\":\"modell-a\"");
        var post = service.Requests.Single(request => request.Method == "POST");
        StringAssert.Contains(post.Uri, "api-version=2025-11-01");
        StringAssert.Contains(post.Uri, "processingLocation=dataZone");
        using var body = JsonDocument.Parse(post.Body);
        var input = body.RootElement.GetProperty("inputs")[0];
        Assert.AreEqual("application/pdf", input.GetProperty("mimeType").GetString());
        Assert.AreEqual("1-10", input.GetProperty("range").GetString(), "Never more pages than the limit are read and charged.");
        Assert.IsFalse(string.IsNullOrEmpty(input.GetProperty("data").GetString()));
        Assert.AreEqual("modell-a-dep", body.RootElement.GetProperty("modelDeployments").GetProperty("modell-a").GetString());

        await WaitForAsync(() => service.Requests.Any(request => request.Method == "DELETE"));
    }

    [TestMethod]
    public async Task Erkennen_AnalyzerOfTheCurrentVersion_IsNotSentAgain()
    {
        var version = ContentUnderstandingBelegErkennung.AnalyzerDefinition(new BelegerkennungOptions { CompletionModel = "modell-b" })["tags"]!["humerSchema"]!.GetValue<string>();
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "analyzerId": "humerBeleg", "tags": { "humerSchema": "{{version}}" } }"""),
            ("POST", _) => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-2?api-version=2025-11-01"),
            ("GET", _) => Json(Result),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service, "modell-b").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.IsFalse(service.Requests.Any(request => request.Method == "PUT"));
    }

    [TestMethod]
    public async Task Erkennen_WithAPrebuiltAnalyzer_NeverWritesIt()
    {
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("POST", "/contentunderstanding/analyzers/prebuilt-invoice:analyze") => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-3?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzerResults/res-3") => Json(Result),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });
        var erkennung = new ContentUnderstandingBelegErkennung(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new BelegerkennungOptions { Enabled = true, Endpoint = Endpoint, AnalyzerId = "prebuilt-invoice" }),
            NullLogger<ContentUnderstandingBelegErkennung>.Instance);

        var antwort = await erkennung.ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.IsFalse(service.Requests.Any(request => request.Uri.Contains("/analyzers/prebuilt-invoice?", StringComparison.Ordinal)), "Neither read nor written.");
    }

    private static string Version(string model) =>
        ContentUnderstandingBelegErkennung.AnalyzerDefinition(new BelegerkennungOptions { CompletionModel = model })["tags"]!["humerSchema"]!.GetValue<string>();

    [TestMethod]
    public async Task Erkennen_RequestAbortedAfterAcceptance_FetchesTheResultAnyway_AndDeletesIt()
    {
        using var request = new CancellationTokenSource();
        var version = Version("modell-f");
        var service = new FakeService(message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "tags": { "humerSchema": "{{version}}" } }"""),
            ("POST", _) => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-6?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzerResults/res-6") => Abort(request, Json(Result)),
            ("DELETE", "/contentunderstanding/analyzerResults/res-6") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });

        var antwort = await Create(service, "modell-f").ErkennenAsync(Pdf(), request.Token);

        Assert.IsTrue(request.IsCancellationRequested, "The person left while the service read.");
        Assert.AreEqual("R-1", antwort.Beleg!.Belegnummer!.Wert, "Charged once accepted: the result is fetched and handed on.");
        Assert.IsTrue(service.Requests.Any(entry => entry.Method == "DELETE"), "What the service keeps of the document is deleted right away.");
    }

    [TestMethod]
    public async Task Erkennen_ResultNeverArrives_StillDeletesWhatTheServiceKeeps()
    {
        var version = Version("modell-g");
        var service = new FakeService(message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "tags": { "humerSchema": "{{version}}" } }"""),
            ("POST", _) => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-7?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzerResults/res-7") => Json("keine JSON-Antwort"),
            ("DELETE", _) => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });

        var antwort = await Create(service, "modell-g").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.AreEqual(BelegErkennungProblem.NichtErreichbar, antwort.Problem, "A malformed answer is a passing fault with the 424 sentence.");
        Assert.IsTrue(service.Requests.Any(entry => entry.Method == "DELETE"));
    }

    [TestMethod]
    public async Task Erkennen_AnalyzerDeletedAtTheServiceAfterTheCheck_IsCreatedOnceMore()
    {
        var version = Version("modell-h");
        var gets = 0;
        var posts = 0;
        var service = new FakeService(message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Interlocked.Increment(ref gets) == 1
                ? Json($$"""{ "tags": { "humerSchema": "{{version}}" } }""")
                : new HttpResponseMessage(HttpStatusCode.NotFound),
            ("PUT", _) => Accepted(HttpStatusCode.Created, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzers/humerBeleg/operations/op-8?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzers/humerBeleg/operations/op-8") => Json("""{ "status": "Succeeded" }"""),
            ("POST", _) => Interlocked.Increment(ref posts) == 1
                ? Json("""{ "error": { "code": "NotFound" } }""", HttpStatusCode.NotFound)
                : Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-8?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzerResults/res-8") => Json(Result),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service, "modell-h").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.AreEqual(1, service.Requests.Count(entry => entry.Method == "PUT"));
        Assert.AreEqual(2, posts);
    }

    [TestMethod]
    [DataRow("image/webp", 1000L, BelegErkennungProblem.DateiartNichtUnterstuetzt)]
    [DataRow("application/pdf", 16L * 1024 * 1024, BelegErkennungProblem.ZuGross)]
    public async Task Erkennen_FileTheServiceDoesNotTake_IsRefusedBeforeAnythingIsSent(string mediaType, long size, BelegErkennungProblem expected)
    {
        var service = new FakeService(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var antwort = await Create(service, "modell-i").ErkennenAsync(new BelegErkennungEingabe(Guid.NewGuid(), mediaType, new string('0', 64), size, new MemoryStream([1, 2, 3])), CancellationToken.None);

        Assert.AreEqual(expected, antwort.Problem);
        Assert.IsEmpty(service.Requests);
    }

    private static HttpResponseMessage Abort(CancellationTokenSource request, HttpResponseMessage response)
    {
        request.Cancel();
        return response;
    }

    [TestMethod]
    public async Task Erkennen_TooManyPages_IsRefusedBeforeAnythingIsSent()
    {
        var service = new FakeService(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var antwort = await Create(service, "modell-c", maxSeiten: 2).ErkennenAsync(Pdf(pages: 3), CancellationToken.None);

        Assert.AreEqual(BelegErkennungProblem.ZuVieleSeiten, antwort.Problem);
        Assert.IsEmpty(service.Requests);
    }

    [TestMethod]
    public async Task Erkennen_RefusedAsBusy_IsTriedOnceMore_RefusedFile_IsNot()
    {
        var version = ContentUnderstandingBelegErkennung.AnalyzerDefinition(new BelegerkennungOptions { CompletionModel = "modell-d" })["tags"]!["humerSchema"]!.GetValue<string>();
        var posts = 0;
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "tags": { "humerSchema": "{{version}}" } }"""),
            ("POST", _) => Interlocked.Increment(ref posts) == 1
                ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(10)) } }
                : Json("""{ "error": { "code": "InvalidRequest", "innererror": { "code": "UnsupportedContent" } } }""", HttpStatusCode.BadRequest),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });

        var antwort = await Create(service, "modell-d").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.AreEqual(BelegErkennungProblem.FormatNichtUnterstuetzt, antwort.Problem);
        Assert.AreEqual(2, posts);
    }

    [TestMethod]
    public async Task Erkennen_OperationAddressOnAnotherHost_GetsNoToken()
    {
        var version = ContentUnderstandingBelegErkennung.AnalyzerDefinition(new BelegerkennungOptions { CompletionModel = "modell-e" })["tags"]!["humerSchema"]!.GetValue<string>();
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "tags": { "humerSchema": "{{version}}" } }"""),
            ("POST", _) => Accepted(HttpStatusCode.Accepted, "https://anderswo.example.invalid/result"),
            _ => Json(Result),
        });

        var antwort = await Create(service, "modell-e").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.AreEqual(BelegErkennungProblem.NichtErreichbar, antwort.Problem);
        Assert.IsFalse(service.Requests.Any(request => request.Uri.Contains("anderswo", StringComparison.Ordinal)));
    }

    // --- Resource defaults ------------------------------------------------------------------------------

    private static Func<HttpRequestMessage, HttpResponseMessage> NewAnalyzer(string result) => message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
    {
        ("GET", "/contentunderstanding/analyzers/humerBeleg") => new HttpResponseMessage(HttpStatusCode.NotFound),
        ("PUT", "/contentunderstanding/analyzers/humerBeleg") => Accepted(HttpStatusCode.Created, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzers/humerBeleg/operations/op-d?api-version=2025-11-01"),
        ("GET", "/contentunderstanding/analyzers/humerBeleg/operations/op-d") => Json("""{ "status": "Succeeded" }"""),
        ("POST", _) => Accepted(HttpStatusCode.Accepted, $"https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/{result}?api-version=2025-11-01"),
        ("GET", _) => Json(Result),
        _ => new HttpResponseMessage(HttpStatusCode.NoContent),
    };

    private static ContentUnderstandingBelegErkennung Create(FakeService service, string model, ILogger<ContentUnderstandingBelegErkennung> logger) =>
        new(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new BelegerkennungOptions { Enabled = true, Endpoint = Endpoint, CompletionModel = model, CompletionDeployment = model + "-dep" }),
            logger);

    [TestMethod]
    public async Task Erkennen_DefaultsMissing_SetsOurMappingAsMergePatch_BeforeTheAnalyzerIsCreated()
    {
        var service = new FakeService(NewAnalyzer("res-d1"));

        var antwort = await Create(service, "modell-d1").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        var requests = service.Requests.ToList();
        var patch = requests.Single(entry => entry.Method == "PATCH");
        Assert.AreEqual("application/merge-patch+json", patch.MediaType);
        StringAssert.Contains(patch.Uri, "/contentunderstanding/defaults?api-version=2025-11-01");
        CollectionAssert.AreEquivalent(
            new Dictionary<string, string>
            {
                ["modell-d1"] = "modell-d1-dep",
                ["text-embedding-3-large"] = "text-embedding-3-large",
                ["prebuilt-analyzer-completion"] = "modell-d1-dep",
                ["prebuilt-analyzer-completion-mini"] = "modell-d1-dep",
                ["prebuilt-analyzer-embedding"] = "text-embedding-3-large",
            },
            service.Defaults.ToDictionary());
        Assert.IsLessThan(requests.FindIndex(entry => entry.Method == "PUT"), requests.IndexOf(patch), "The mapping comes before the analyzer that names the models.");
    }

    [TestMethod]
    public async Task Erkennen_DefaultsPresent_SendsNoPatch()
    {
        var service = new FakeService(NewAnalyzer("res-d2"));
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["modell-d2"] = "modell-d2-dep",
            ["text-embedding-3-large"] = "text-embedding-3-large",
            ["prebuilt-analyzer-completion"] = "anderes-dep",
            ["prebuilt-analyzer-completion-mini"] = "anderes-dep",
            ["prebuilt-analyzer-embedding"] = "anderes-emb",
        })
        {
            service.Defaults[key] = value;
        }

        var antwort = await Create(service, "modell-d2").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.IsFalse(service.Requests.Any(entry => entry.Method == "PATCH"));
    }

    [TestMethod]
    public async Task Erkennen_DefaultsOfOthers_StayAsTheyAre_OnlyOurDifferingMappingIsSent()
    {
        var service = new FakeService(NewAnalyzer("res-d3"));
        service.Defaults["modell-d3"] = "alte-dep";
        service.Defaults["text-embedding-3-large"] = "text-embedding-3-large";
        service.Defaults["prebuilt-analyzer-completion"] = "fremd-dep";
        service.Defaults["prebuilt-analyzer-completion-mini"] = "fremd-mini";
        service.Defaults["prebuilt-analyzer-embedding"] = "fremd-emb";
        service.Defaults["gpt-anderes"] = "fremd";

        await Create(service, "modell-d3").ErkennenAsync(Pdf(), CancellationToken.None);

        using var patch = JsonDocument.Parse(service.Requests.Single(entry => entry.Method == "PATCH").Body);
        var gesendet = patch.RootElement.GetProperty("modelDeployments").EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetString());
        CollectionAssert.AreEquivalent(new Dictionary<string, string?> { ["modell-d3"] = "modell-d3-dep" }, gesendet, "Nothing that is not ours, and never a removal (null).");
        Assert.AreEqual("fremd-dep", service.Defaults["prebuilt-analyzer-completion"]);
        Assert.AreEqual("fremd", service.Defaults["gpt-anderes"]);
    }

    [TestMethod]
    public async Task Erkennen_PatchRefused_SaysThatTheDefaultsCouldNotBeSet_AndCreatesNoAnalyzer()
    {
        var logger = new ListLogger();
        var service = new FakeService(NewAnalyzer("res-d4"))
        {
            PatchAnswer = () => Json("""{ "error": { "code": "PermissionDenied", "message": "The principal lacks the data action defaults/write." } }""", HttpStatusCode.Forbidden),
        };

        var antwort = await Create(service, "modell-d4", logger).ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.AreEqual(BelegErkennungProblem.StandardwerteNichtGesetzt, antwort.Problem);
        Assert.IsFalse(service.Requests.Any(entry => entry.Method is "PUT" or "POST"));
        Assert.IsTrue(
            logger.Lines.Any(line => line.Contains("model defaults", StringComparison.Ordinal) && line.Contains("403", StringComparison.Ordinal) && line.Contains("PermissionDenied", StringComparison.Ordinal) && line.Contains("defaults/write", StringComparison.Ordinal)),
            string.Join(Environment.NewLine, logger.Lines));
    }

    [TestMethod]
    public async Task Erkennen_DefaultsNotSetOnAnalyze_SetsThemOnceMore_AndTriesAgain()
    {
        var posts = 0;
        var service = new FakeService(message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => Json($$"""{ "tags": { "humerSchema": "{{Version("modell-d5")}}" } }"""),
            ("POST", _) => Interlocked.Increment(ref posts) == 1
                ? Json("""{ "error": { "code": "InvalidRequest", "innererror": { "code": "DefaultsNotSet" } } }""", HttpStatusCode.BadRequest)
                : Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-d5?api-version=2025-11-01"),
            ("GET", _) => Json(Result),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service, "modell-d5").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.AreEqual(2, posts);
        Assert.AreEqual(2, service.Requests.Count(entry => entry.Method == "PATCH"), "Once missing at the start, once more – unconditionally – after the refusal.");
    }

    [TestMethod]
    public async Task Erkennen_DefaultsNotSetOnCreate_SetsThemOnceMore_AndCreatesAgain()
    {
        var puts = 0;
        var service = new FakeService(message => (message.Method.Method, message.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/contentunderstanding/analyzers/humerBeleg") => new HttpResponseMessage(HttpStatusCode.NotFound),
            ("PUT", _) => Interlocked.Increment(ref puts) == 1
                ? Json("""{ "error": { "code": "InvalidRequest", "innererror": { "code": "DefaultsNotSet" }, "message": "Default model deployments are not set." } }""", HttpStatusCode.BadRequest)
                : Accepted(HttpStatusCode.Created, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzers/humerBeleg/operations/op-d6?api-version=2025-11-01"),
            ("GET", "/contentunderstanding/analyzers/humerBeleg/operations/op-d6") => Json("""{ "status": "Succeeded" }"""),
            ("POST", _) => Accepted(HttpStatusCode.Accepted, "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-d6?api-version=2025-11-01"),
            ("GET", _) => Json(Result),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service, "modell-d6").ErkennenAsync(Pdf(), CancellationToken.None);

        Assert.IsNotNull(antwort.Beleg);
        Assert.AreEqual(2, puts);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Accepted(HttpStatusCode status, string operation)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        response.Headers.Add("Operation-Location", operation);
        return response;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50 && !condition(); attempt++)
        {
            await Task.Delay(100);
        }

        Assert.IsTrue(condition());
    }

    private sealed record Recorded(string Method, string Uri, string? Authorization, string Body, string? MediaType = null);

    /// <summary>
    /// The service as recorded: the resource defaults behave like the real ones (GET returns them, a
    /// PATCH merges into them, unless <see cref="PatchAnswer"/> refuses it); everything else answers
    /// the test's function.
    /// </summary>
    private sealed class FakeService(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<Recorded> _requests = new();

        public IReadOnlyCollection<Recorded> Requests => _requests;

        public ConcurrentDictionary<string, string> Defaults { get; } = new(StringComparer.Ordinal);

        public Func<HttpResponseMessage>? PatchAnswer { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            _requests.Enqueue(new Recorded(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body, request.Content?.Headers.ContentType?.MediaType));
            if (request.RequestUri.AbsolutePath == "/contentunderstanding/defaults")
            {
                if (request.Method == HttpMethod.Patch)
                {
                    if (PatchAnswer is { } refuse)
                    {
                        return refuse();
                    }

                    using var patch = JsonDocument.Parse(body);
                    foreach (var entry in patch.RootElement.GetProperty("modelDeployments").EnumerateObject())
                    {
                        Defaults[entry.Name] = entry.Value.GetString()!;
                    }
                }
                else if (Defaults.IsEmpty)
                {
                    // As the real service answers while nothing is set yet (seen on the first rollout).
                    return Json("""{ "error": { "code": "InvalidRequest", "message": "Invalid request.", "innererror": { "code": "DefaultsNotSet" } } }""", HttpStatusCode.BadRequest);
                }

                return Json(JsonSerializer.Serialize(new { modelDeployments = Defaults }));
            }

            return answer(request);
        }
    }

    /// <summary>Keeps every log line, to see what an administrator would read.</summary>
    private sealed class ListLogger : ILogger<ContentUnderstandingBelegErkennung>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception));
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new($"token-for-{string.Join(',', requestContext.Scopes)}", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
