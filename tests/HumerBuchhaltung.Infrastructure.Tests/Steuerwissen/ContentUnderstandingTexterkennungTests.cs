using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Tests.Steuerwissen;

/// <summary>
/// Reading a scan with a prebuilt analyzer of Content Understanding as the documentation describes it, against a recorded
/// stand-in of the service with invented answers: document sent inline with page range, processing location and UTF-16
/// offsets, no model and no analyzer written, result polled, split by page and deleted, refusals turned into problems.
/// Nothing leaves the test.
/// </summary>
[TestClass]
public sealed class ContentUnderstandingTexterkennungTests
{
    private const string Endpoint = "https://beispiel.cognitiveservices.azure.com/";
    private const string Operation = "https://beispiel.cognitiveservices.azure.com/contentunderstanding/analyzerResults/res-1?api-version=2025-11-01";
    private const string ErsteSeite = "# Erfundene Anleitung\n\nGeheimer Beispieltext der ersten Seite.";
    private const string ZweiteSeite = "Beispieltext der zweiten Seite.";

    private static string Ergebnis()
    {
        var markdown = $"{ErsteSeite}\n<!-- PageBreak -->\n{ZweiteSeite}";
        return JsonSerializer.Serialize(new
        {
            status = "Succeeded",
            result = new
            {
                contents = new[]
                {
                    new
                    {
                        markdown,
                        startPageNumber = 1,
                        endPageNumber = 2,
                        pages = new[]
                        {
                            new { pageNumber = 1, spans = new[] { new { offset = 0, length = ErsteSeite.Length } } },
                            new { pageNumber = 2, spans = new[] { new { offset = markdown.IndexOf(ZweiteSeite, StringComparison.Ordinal), length = ZweiteSeite.Length } } },
                        },
                    },
                },
            },
            usage = new { documentPagesStandard = 2 },
        });
    }

    private static ContentUnderstandingTexterkennung Create(FakeService service, ILogger<ContentUnderstandingTexterkennung>? logger = null, TimeSpan? timeout = null) =>
        new(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new BelegerkennungOptions { Enabled = true, Endpoint = Endpoint }),
            Options.Create(new AssistentOptions { TexterkennungTimeout = timeout ?? TimeSpan.FromSeconds(30) }),
            logger ?? new ListLogger())
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
        };

    private static TexterkennungEingabe Scan(int pages = 2, int maxSeiten = 50) =>
        new(Guid.NewGuid(), "application/pdf", Encoding.Latin1.GetBytes("%PDF-1.4 " + string.Concat(Enumerable.Repeat("<< /Type /Page >> ", pages))), maxSeiten);

    [TestMethod]
    public async Task Erkennen_SendsThePdfToPrebuiltLayout_WithoutModels_ReadsThePages_AndDeletesTheResult()
    {
        var logger = new ListLogger();
        var service = new FakeService(request => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("POST", "/contentunderstanding/analyzers/prebuilt-layout:analyze") => Accepted(Operation),
            ("GET", "/contentunderstanding/analyzerResults/res-1") => Json(Ergebnis()),
            ("DELETE", "/contentunderstanding/analyzerResults/res-1") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        });

        var antwort = await Create(service, logger).ErkennenAsync(Scan(maxSeiten: 50), CancellationToken.None);

        Assert.IsNull(antwort.Problem);
        CollectionAssert.AreEqual(new[] { 1, 2 }, antwort.Seiten.Select(seite => seite.Nummer).ToArray());
        Assert.AreEqual(ErsteSeite, antwort.Seiten[0].Markdown);
        Assert.AreEqual(ZweiteSeite, antwort.Seiten[1].Markdown);
        Assert.AreEqual(2, antwort.BerechneteSeiten);
        Assert.AreEqual("Azure Content Understanding, prebuilt-layout", antwort.Quelle);

        Assert.IsTrue(service.Requests.All(request => request.Authorization == "Bearer token-for-https://cognitiveservices.azure.com/.default"), "Signed in with Entra ID, no key.");
        Assert.IsFalse(service.Requests.Any(request => request.Method is "PUT" or "PATCH"), "A prebuilt analyzer is used as it is; nothing is written.");
        var post = service.Requests.Single(request => request.Method == "POST");
        StringAssert.Contains(post.Uri, "api-version=2025-11-01");
        StringAssert.Contains(post.Uri, "processingLocation=dataZone");
        StringAssert.Contains(post.Uri, "stringEncoding=utf16");
        using var body = JsonDocument.Parse(post.Body);
        Assert.IsFalse(body.RootElement.TryGetProperty("modelDeployments", out _), "The prebuilt document analyzers need no model.");
        var input = body.RootElement.GetProperty("inputs")[0];
        Assert.AreEqual("application/pdf", input.GetProperty("mimeType").GetString());
        Assert.AreEqual("1-50", input.GetProperty("range").GetString(), "Never more pages than allowed are read and charged.");
        Assert.IsFalse(string.IsNullOrEmpty(input.GetProperty("data").GetString()));
        Assert.IsTrue(service.Requests.Any(request => request.Method == "DELETE"));
        Assert.IsFalse(logger.Lines.Any(line => line.Contains("Geheimer", StringComparison.Ordinal) || line.Contains("Erfundene", StringComparison.Ordinal)), "No text in the log.");
    }

    [TestMethod]
    public void Lesen_WithoutUsage_CountsThePagesGivenBack()
    {
        using var antwort = JsonDocument.Parse("""{ "status": "Succeeded", "result": { "contents": [{ "markdown": "A\n<!-- PageBreak -->\nB\n<!-- PageBreak -->\nC", "startPageNumber": 1 }] } }""");

        var gelesen = ContentUnderstandingTexterkennung.Lesen(antwort.RootElement, maxSeiten: 200, "Quelle");

        Assert.AreEqual(3, gelesen.Seiten.Count);
        Assert.AreEqual(3, gelesen.BerechneteSeiten);
    }

    [TestMethod]
    public void Lesen_EmptyResult_GivesNoPages_AndChargesWhatTheServiceSays()
    {
        // Reported once at the service for some PDFs: an empty Markdown. It is answered as „no text“ by the caller.
        using var antwort = JsonDocument.Parse("""{ "status": "Succeeded", "result": { "contents": [{ "markdown": "", "pages": [] }] }, "usage": { "documentPagesStandard": 4 } }""");

        var gelesen = ContentUnderstandingTexterkennung.Lesen(antwort.RootElement, maxSeiten: 200, "Quelle");

        Assert.IsTrue(gelesen.Seiten.All(seite => string.IsNullOrWhiteSpace(seite.Markdown)));
        Assert.AreEqual(4, gelesen.BerechneteSeiten);
    }

    [TestMethod]
    public async Task Erkennen_MorePagesThanAllowed_SendsNothing()
    {
        var service = new FakeService(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var antwort = await Create(service).ErkennenAsync(Scan(pages: 6, maxSeiten: 5), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.ZuVieleSeiten, antwort.Problem);
        Assert.AreEqual(0, service.Requests.Count);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.RequestEntityTooLarge, null, TexterkennungProblem.ZuGross)]
    [DataRow(HttpStatusCode.BadRequest, "InvalidRequest/InvalidContent", TexterkennungProblem.ZuGross)]
    [DataRow(HttpStatusCode.BadRequest, "InvalidRequest/PageLimitExceeded", TexterkennungProblem.ZuVieleSeiten)]
    [DataRow(HttpStatusCode.Forbidden, "PermissionDenied", TexterkennungProblem.Abgelehnt)]
    [DataRow(HttpStatusCode.NotFound, "ModelNotFound", TexterkennungProblem.Abgelehnt)]
    [DataRow(HttpStatusCode.InternalServerError, null, TexterkennungProblem.NichtErreichbar)]
    [DataRow(HttpStatusCode.GatewayTimeout, null, TexterkennungProblem.ZeitUeberschritten)]
    public async Task Erkennen_Refused_BecomesAProblem_WithoutRetry(HttpStatusCode status, string? code, TexterkennungProblem problem)
    {
        var service = new FakeService(_ => code is null ? new HttpResponseMessage(status) : Json($$"""{ "error": { "code": "{{code}}", "message": "Erfundene Meldung." } }""", status));

        var antwort = await Create(service).ErkennenAsync(Scan(), CancellationToken.None);

        Assert.AreEqual(problem, antwort.Problem);
        Assert.AreEqual(1, service.Requests.Count, "Not accepted is not charged; only „busy“ is tried again.");
    }

    [TestMethod]
    public async Task Erkennen_BusyTwice_IsTriedOnceMore_ThenNotReachable()
    {
        var service = new FakeService(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(10)) } });

        var antwort = await Create(service).ErkennenAsync(Scan(), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.NichtErreichbar, antwort.Problem);
        Assert.AreEqual(2, service.Requests.Count);
    }

    [TestMethod]
    public async Task Erkennen_OperationFailed_IsNotReachable_AndTheResultIsDeleted()
    {
        var service = new FakeService(request => request.Method.Method switch
        {
            "POST" => Accepted(Operation),
            "GET" => Json("""{ "status": "Failed", "error": { "code": "InternalServerError" } }"""),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service).ErkennenAsync(Scan(), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.NichtErreichbar, antwort.Problem);
        Assert.IsTrue(service.Requests.Any(request => request.Method == "DELETE"));
    }

    [TestMethod]
    public async Task Erkennen_RunningLongerThanAllowed_IsZeitUeberschritten_AndTheResultIsDeleted()
    {
        var service = new FakeService(request => request.Method.Method switch
        {
            "POST" => Accepted(Operation),
            "GET" => Json("""{ "status": "Running" }"""),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });

        var antwort = await Create(service, timeout: TimeSpan.FromMilliseconds(300)).ErkennenAsync(Scan(), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.ZeitUeberschritten, antwort.Problem);
        Assert.IsTrue(service.Requests.Any(request => request.Method == "DELETE"));
    }

    [TestMethod]
    public async Task Erkennen_OperationOnAnotherHost_GetsNoToken()
    {
        var service = new FakeService(request => request.Method.Method switch
        {
            "POST" => Accepted("https://anderswo.invalid/contentunderstanding/analyzerResults/res-x"),
            _ => Json(Ergebnis()),
        });

        var antwort = await Create(service).ErkennenAsync(Scan(), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.NichtErreichbar, antwort.Problem);
        Assert.IsFalse(service.Requests.Any(request => request.Uri.Contains("anderswo", StringComparison.Ordinal)), "The token goes to the configured endpoint only.");
    }

    [TestMethod]
    public async Task Erkennen_NoPdf_IsRefusedWithoutARequest()
    {
        var service = new FakeService(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var antwort = await Create(service).ErkennenAsync(new TexterkennungEingabe(Guid.NewGuid(), "image/png", new byte[] { 1, 2, 3 }, 10), CancellationToken.None);

        Assert.AreEqual(TexterkennungProblem.ZuGross, antwort.Problem);
        Assert.AreEqual(0, service.Requests.Count);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Accepted(string operation)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        response.Headers.Add("Operation-Location", operation);
        return response;
    }

    private sealed record Recorded(string Method, string Uri, string? Authorization, string Body);

    /// <summary>The service as recorded: every request is kept, the test's function answers.</summary>
    private sealed class FakeService(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<Recorded> _requests = new();

        public IReadOnlyCollection<Recorded> Requests => _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            _requests.Enqueue(new Recorded(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return answer(request);
        }
    }

    /// <summary>Keeps every log line, to see what an administrator would read.</summary>
    private sealed class ListLogger : ILogger<ContentUnderstandingTexterkennung>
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
