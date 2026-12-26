using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Tests.Assistent;

/// <summary>
/// The conversation with Azure OpenAI as the documentation of the v1 Responses API describes it, against a recorded
/// stand-in of the service: one stateless request per turn with tools, the reasoning handed back unchanged with the tool
/// results, text and calls and tokens read back, refusals turned into problems. Nothing leaves the test.
/// </summary>
[TestClass]
public sealed class AzureOpenAiAssistentModellTests
{
    private const string Endpoint = "https://beispiel.openai.azure.com/";

    private const string MitAufruf = """
        {
          "id": "resp_1", "object": "response", "status": "completed",
          "output": [
            { "type": "reasoning", "id": "rs_1", "summary": [], "encrypted_content": "verschluesselt-1" },
            { "type": "function_call", "id": "fc_1", "call_id": "call_1", "name": "buchungen_suchen", "arguments": "{\"jahr\":2026}", "status": "completed" }
          ],
          "usage": { "input_tokens": 1200, "input_tokens_details": { "cached_tokens": 1000 }, "output_tokens": 80, "output_tokens_details": { "reasoning_tokens": 64 }, "total_tokens": 1280 }
        }
        """;

    private const string MitText = """
        {
          "id": "resp_2", "object": "response", "status": "completed",
          "output": [
            { "type": "reasoning", "id": "rs_2", "summary": [], "encrypted_content": "verschluesselt-2" },
            { "type": "message", "id": "msg_2", "role": "assistant", "status": "completed", "content": [ { "type": "output_text", "text": "Zwei Buchungen [V1].", "annotations": [] } ] }
          ],
          "usage": { "input_tokens": 1500, "output_tokens": 40 }
        }
        """;

    private static AzureOpenAiAssistentModell Create(FakeService service) =>
        new(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new AssistentOptions { Enabled = true, Endpoint = Endpoint, Deployment = "gpt-6.1-sol", MaxAusgabeTokens = 8000 }),
            NullLogger<AzureOpenAiAssistentModell>.Instance);

    private static ModellAnfrage Anfrage(IReadOnlyList<ModellEintrag> verlauf) =>
        new("Anweisungen", verlauf, [new ModellWerkzeug("buchungen_suchen", "Sucht Buchungen.", """{ "type": "object", "properties": { "jahr": { "type": "integer" } } }""")], 20_000);

    [TestMethod]
    public async Task Antworten_SendsAStatelessResponsesRequest_AndReadsTheCall()
    {
        var service = new FakeService(_ => Json(MitAufruf));

        var antwort = await Create(service).AntwortenAsync(Anfrage([new ModellText(ModellRolle.Person, "Welche Buchungen?")]), CancellationToken.None);

        var request = service.Requests.Single();
        Assert.AreEqual("https://beispiel.openai.azure.com/openai/v1/responses", request.Uri, "The v1 API takes no api-version.");
        Assert.AreEqual("Bearer token-for-https://cognitiveservices.azure.com/.default", request.Authorization, "Signed in with Entra ID, no key.");
        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.AreEqual("gpt-6.1-sol", root.GetProperty("model").GetString());
        Assert.IsFalse(root.GetProperty("store").GetBoolean(), "Nothing of the conversation is kept at the service.");
        Assert.AreEqual("reasoning.encrypted_content", root.GetProperty("include")[0].GetString());
        Assert.AreEqual(8000, root.GetProperty("max_output_tokens").GetInt32(), "Never more than the setting allows.");
        Assert.AreEqual("medium", root.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.IsFalse(root.TryGetProperty("temperature", out _), "A reasoning model takes no temperature.");
        var tool = root.GetProperty("tools")[0];
        Assert.AreEqual(("function", "buchungen_suchen"), (tool.GetProperty("type").GetString(), tool.GetProperty("name").GetString()));
        Assert.AreEqual("object", tool.GetProperty("parameters").GetProperty("type").GetString());
        var input = root.GetProperty("input")[0];
        Assert.AreEqual(("message", "user", "Welche Buchungen?"), (input.GetProperty("type").GetString(), input.GetProperty("role").GetString(), input.GetProperty("content").GetString()));

        var aufruf = antwort.Aufrufe.Single();
        Assert.AreEqual(("call_1", "buchungen_suchen", "{\"jahr\":2026}"), (aufruf.AufrufId, aufruf.Name, aufruf.Argumente));
        Assert.HasCount(2, antwort.Ausgabe, "Reasoning and call go back with the result.");
        Assert.AreEqual(new ModellVerbrauch(1200, 1000, 80), antwort.Verbrauch);
        Assert.IsNull(antwort.Text);
    }

    [TestMethod]
    public async Task Antworten_HandsBackReasoningAndCall_WithTheToolResult_AndReadsTheText()
    {
        var service = new FakeService(_ => Json(MitText));
        var erste = AzureOpenAiAssistentModell.Lesen(JsonDocument.Parse(MitAufruf).RootElement, ModellVerbrauch.Keiner);
        List<ModellEintrag> verlauf = [new ModellText(ModellRolle.Person, "Welche Buchungen?"), .. erste.Ausgabe, new ModellWerkzeugergebnis("call_1", """{"anzahl":2}""")];

        var antwort = await Create(service).AntwortenAsync(Anfrage(verlauf), CancellationToken.None);

        using var body = JsonDocument.Parse(service.Requests.Single().Body);
        var input = body.RootElement.GetProperty("input");
        Assert.AreEqual(4, input.GetArrayLength());
        Assert.AreEqual(("reasoning", "verschluesselt-1"), (input[1].GetProperty("type").GetString(), input[1].GetProperty("encrypted_content").GetString()), "Handed back unchanged.");
        Assert.AreEqual(("function_call", "call_1"), (input[2].GetProperty("type").GetString(), input[2].GetProperty("call_id").GetString()));
        Assert.AreEqual(("function_call_output", "call_1", """{"anzahl":2}"""), (input[3].GetProperty("type").GetString(), input[3].GetProperty("call_id").GetString(), input[3].GetProperty("output").GetString()));
        Assert.AreEqual("Zwei Buchungen [V1].", antwort.Text);
        Assert.IsEmpty(antwort.Aufrufe);
        Assert.AreEqual(new ModellVerbrauch(1500, 0, 40), antwort.Verbrauch);
    }

    [TestMethod]
    public async Task Antworten_TooManyRequests_TriesOnceMoreAfterTheNamedWait()
    {
        var versuche = 0;
        var service = new FakeService(_ => Interlocked.Increment(ref versuche) == 1
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { { "retry-after-ms", "50" } }, Content = new StringContent("""{"error":{"code":"429","message":"Rate limit"}}""") }
            : Json(MitText));

        var antwort = await Create(service).AntwortenAsync(Anfrage([new ModellText(ModellRolle.Person, "Frage")]), CancellationToken.None);

        Assert.AreEqual(2, versuche);
        Assert.AreEqual("Zwei Buchungen [V1].", antwort.Text);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.TooManyRequests, """{"error":{"code":"429"}}""", ModellProblem.Ausgelastet)]
    [DataRow(HttpStatusCode.BadRequest, """{"error":{"message":"The response was filtered","param":"prompt","code":"content_filter","status":400}}""", ModellProblem.Gefiltert)]
    [DataRow(HttpStatusCode.Unauthorized, "", ModellProblem.Abgelehnt)]
    [DataRow(HttpStatusCode.NotFound, """{"error":{"code":"DeploymentNotFound"}}""", ModellProblem.Abgelehnt)]
    [DataRow(HttpStatusCode.InternalServerError, "", ModellProblem.NichtErreichbar)]
    public async Task Antworten_Refusals_BecomeProblems(HttpStatusCode status, string body, ModellProblem erwartet)
    {
        var service = new FakeService(_ => new HttpResponseMessage(status) { Content = new StringContent(body) });

        var antwort = await Create(service).AntwortenAsync(Anfrage([new ModellText(ModellRolle.Person, "Frage")]), CancellationToken.None);

        Assert.AreEqual(erwartet, antwort.Problem);
        Assert.IsNull(antwort.Text);
    }

    [TestMethod]
    [DataRow("max_output_tokens", ModellProblem.ZuLang)]
    [DataRow("content_filter", ModellProblem.Gefiltert)]
    public async Task Antworten_IncompleteAnswer_BecomesAProblem_WithItsTokens(string grund, ModellProblem erwartet)
    {
        var service = new FakeService(_ => Json($$"""{ "status": "incomplete", "incomplete_details": { "reason": "{{grund}}" }, "output": [], "usage": { "input_tokens": 10, "output_tokens": 8000 } }"""));

        var antwort = await Create(service).AntwortenAsync(Anfrage([new ModellText(ModellRolle.Person, "Frage")]), CancellationToken.None);

        Assert.AreEqual(erwartet, antwort.Problem);
        Assert.AreEqual(8000, antwort.Verbrauch.Ausgabe, "The tokens of a cut answer count as well.");
    }

    [TestMethod]
    public async Task Strukturiert_SendsTheSchemaAsTextFormat_WithoutTools()
    {
        var service = new FakeService(_ => Json("""{ "status": "completed", "output": [ { "type": "message", "role": "assistant", "content": [ { "type": "output_text", "text": "{\"ok\":true}" } ] } ], "usage": { "input_tokens": 5, "output_tokens": 3 } }"""));

        var antwort = await Create(service).StrukturiertAsync(new StrukturierteAnfrage("Prüfe.", "Daten", "pruefung", """{ "type": "object", "properties": { "ok": { "type": "boolean" } }, "required": ["ok"], "additionalProperties": false }""", 2000), CancellationToken.None);

        using var body = JsonDocument.Parse(service.Requests.Single().Body);
        var format = body.RootElement.GetProperty("text").GetProperty("format");
        Assert.AreEqual(("json_schema", "pruefung", true), (format.GetProperty("type").GetString(), format.GetProperty("name").GetString(), format.GetProperty("strict").GetBoolean()));
        Assert.IsFalse(body.RootElement.TryGetProperty("tools", out _));
        Assert.AreEqual("{\"ok\":true}", antwort.Json);
    }

    [TestMethod]
    [DataRow(ModellStufe.Standard, "gpt-6-luna", "gpt-6.1-sol", "medium", DisplayName = "Standard tier with a cheap deployment set")]
    [DataRow(ModellStufe.Guenstig, "gpt-6-luna", "gpt-6-luna", "none", DisplayName = "Cheap tier with its own deployment")]
    [DataRow(ModellStufe.Guenstig, "", "gpt-6.1-sol", "medium", DisplayName = "Cheap tier without a deployment of its own")]
    public async Task Strukturiert_GoesToTheDeploymentOfItsTier_WithItsReasoningEffort(ModellStufe stufe, string guenstigesDeployment, string model, string effort)
    {
        var service = new FakeService(_ => Json("""{ "status": "completed", "output": [ { "type": "message", "role": "assistant", "content": [ { "type": "output_text", "text": "{\"ok\":true}" } ] } ], "usage": { "input_tokens": 5, "output_tokens": 3 } }"""));
        var modell = new AzureOpenAiAssistentModell(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new AssistentOptions { Enabled = true, Endpoint = Endpoint, Deployment = "gpt-6.1-sol", GuenstigesDeployment = guenstigesDeployment }),
            NullLogger<AzureOpenAiAssistentModell>.Instance);

        var antwort = await modell.StrukturiertAsync(new StrukturierteAnfrage("Prüfe.", "Daten", "pruefung", """{ "type": "object" }""", 500, Stufe: stufe), CancellationToken.None);

        var request = service.Requests.Single();
        Assert.AreEqual("https://beispiel.openai.azure.com/openai/v1/responses", request.Uri, "Both tiers live on the same resource.");
        using var body = JsonDocument.Parse(request.Body);
        Assert.AreEqual(model, body.RootElement.GetProperty("model").GetString());
        Assert.AreEqual(effort, body.RootElement.GetProperty("reasoning").GetProperty("effort").GetString(), "The standard deployment never gets the effort of the cheap one.");
        Assert.AreEqual(500, body.RootElement.GetProperty("max_output_tokens").GetInt32());
        Assert.AreEqual("{\"ok\":true}", antwort.Json);
    }

    [TestMethod]
    public async Task Antworten_TheChatStaysOnTheStandardDeployment_WhenACheapOneIsSet()
    {
        var service = new FakeService(_ => Json(MitText));
        var modell = new AzureOpenAiAssistentModell(
            new HttpClient(service),
            new FakeCredential(),
            Options.Create(new AssistentOptions { Enabled = true, Endpoint = Endpoint, Deployment = "gpt-6.1-sol", GuenstigesDeployment = "gpt-6-luna" }),
            NullLogger<AzureOpenAiAssistentModell>.Instance);

        await modell.AntwortenAsync(Anfrage([new ModellText(ModellRolle.Person, "Frage")]), CancellationToken.None);

        using var body = JsonDocument.Parse(service.Requests.Single().Body);
        Assert.AreEqual(("gpt-6.1-sol", "medium"), (body.RootElement.GetProperty("model").GetString(), body.RootElement.GetProperty("reasoning").GetProperty("effort").GetString()));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Recorded(string Method, string Uri, string? Authorization, string Body);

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

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new($"token-for-{string.Join(',', requestContext.Scopes)}", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
