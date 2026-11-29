using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Pins down how the application answers requests that the other tests leave out: broken or
/// missing bodies and values, the client-header check next to body binding, incomplete passkey
/// requests, the OpenAPI document and signing out in demo mode. Each test says what is contract
/// and what a change of the endpoint technology (minimal APIs to controllers) may change.
/// Requests about broken input run in the Production environment: in Development the framework's
/// error page answers instead, which is not behaviour of the product.
/// </summary>
[TestClass]
public sealed class RequestCharacterisationTests
{
    private const string LoginPath = "/api/auth/login";
    private const string ProblemJson = "application/problem+json";

    /// <summary>An endpoint served by a controller that reads a JSON body.</summary>
    private const string ControllerPath = "/api/admin/mandanten";

    private static ApiFactory s_development = null!;
    private static ApiFactory s_production = null!;
    private static ApiFactory s_demo = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_development = new ApiFactory();
        s_production = new ApiFactory { Environment = "Production" };
        s_demo = ApiFactory.Demo();
        await Task.WhenAll(s_development.InitializeAsync(), s_production.InitializeAsync(), s_demo.InitializeAsync());
    }

    [ClassCleanup]
    public static async Task StopAsync()
    {
        await s_development.DisposeAsync();
        await s_production.DisposeAsync();
        await s_demo.DisposeAsync();
    }

    // Contract: 400 and a ProblemDetails. Title and error keys are written by the framework and may change in step 3.
    [TestMethod]
    public async Task MalformedJson_WithClientHeader_IsABadRequestProblem()
    {
        using var client = s_production.CreateWebClient();

        using var response = await client.PostAsync(LoginPath, Json("{"));

        AssertProblem(HttpStatusCode.BadRequest, response);
    }

    // Contract: 400 and a ProblemDetails. Not contract: which fault it reports. Today the body is read
    // before the endpoint filters run, so the broken body wins; in step 3 the header check may run
    // first and report the missing header instead. Both are acceptable.
    [TestMethod]
    public async Task MalformedJson_WithoutClientHeader_IsABadRequestProblem()
    {
        using var client = s_production.CreateClient();

        using var response = await client.PostAsync(LoginPath, Json("{"));

        AssertProblem(HttpStatusCode.BadRequest, response);
    }

    // Contract: some 4xx ProblemDetails, never a 5xx. Today it is 404: without a JSON content type
    // the endpoint does not match and the /api fallback answers. 400 or 415 is equally acceptable later.
    [TestMethod]
    public async Task NoBodyAtAll_IsAClientErrorProblem()
    {
        using var client = s_production.CreateWebClient();

        using var response = await client.PostAsync(LoginPath, null);

        Assert.IsTrue((int)response.StatusCode is >= 400 and < 500, $"Expected a client error, got {(int)response.StatusCode}.");
        Assert.AreEqual(ProblemJson, response.Content.Headers.ContentType?.MediaType);
    }

    // Contract: 400 and a ProblemDetails. The title (today the framework's "Bad Request") may change in step 3.
    [TestMethod]
    public async Task EmptyJsonBody_IsABadRequestProblem()
    {
        using var client = s_production.CreateWebClient();

        using var response = await client.PostAsync(LoginPath, Json(string.Empty));

        AssertProblem(HttpStatusCode.BadRequest, response);
    }

    // Today 400 for a route value that is not a date. Another 4xx (404 if a route constraint is
    // added) would be acceptable in step 3; a 5xx would not.
    [TestMethod]
    public async Task UnparsableRouteValue_IsRefused()
    {
        var (client, mandantId) = await SignInAdministratorWithMandantAsync();
        using var admin = client;

        using var response = await admin.DeleteAsync($"/api/mandanten/{mandantId}/beteiligungen/kein-datum");

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Today 400. Another 4xx would be acceptable in step 3; a 5xx, or ignoring the value, would not.
    [TestMethod]
    public async Task UnparsableQueryValue_IsRefused()
    {
        var (client, mandantId) = await SignInAdministratorWithMandantAsync();
        using var admin = client;

        using var response = await admin.GetAsync($"/api/mandanten/{mandantId}/audit?take=abc");

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Today 400. Another 4xx would be acceptable in step 3; running the import (and storing it,
    // because the value was not read as "trial run") would not. An empty, blank or repeated
    // value is as unreadable as a wrong one.
    [TestMethod]
    [DataRow("x")]
    [DataRow("")]
    [DataRow("%20")]
    [DataRow("false&trialRun=true")]
    public async Task UnparsableTrialRunFlag_IsRefused(string value)
    {
        var (client, _) = await SignInAdministratorWithMandantAsync();
        using var admin = client;

        using var response = await admin.PostAsync($"/api/admin/stammdaten-import?trialRun={value}", Json("""{ "mandanten": [] }"""));

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Contract: 400 for a query value that cannot be read, also when it is empty, blank or given
    // twice; a missing value means the default.
    [TestMethod]
    [DataRow("take=abc")]
    [DataRow("take=")]
    [DataRow("take=%20")]
    [DataRow("before=")]
    [DataRow("take=1&take=2")]
    public async Task UnreadableAuditQueryValue_IsRefused(string query)
    {
        var (client, _) = await SignInAdministratorWithMandantAsync();
        using var admin = client;

        using var refused = await admin.GetAsync($"/api/admin/audit?{query}");
        using var defaults = await admin.GetAsync("/api/admin/audit");

        Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, defaults.StatusCode);
    }

    // Contract for controllers, which read bodies with MVC: what cannot be read as the expected
    // JSON is a validation problem under its JSON path, as a minimal-API endpoint reports it.
    [TestMethod]
    [DataRow("{", "$")]
    [DataRow("""{ "name": "Probe", "type": "Unsinn" }""", "$.type")]
    [DataRow("""{ "name": 5, "type": "Personengemeinschaft" }""", "$.name")]
    public async Task UnreadableBody_OfAController_IsAValidationProblemUnderTheJsonPath(string body, string key)
    {
        using var client = await SignInAdministratorAsync();

        using var response = await client.PostAsync(ControllerPath, Json(body));
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        AssertProblem(HttpStatusCode.BadRequest, response);
        var errors = problem.RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name).ToList();
        CollectionAssert.AreEqual(new[] { key }, errors);
    }

    // Contract for controllers: a body that is no object at all is a plain 400 problem, no error list.
    [TestMethod]
    [DataRow("null")]
    [DataRow("")]
    public async Task MissingBody_OfAController_IsAPlainBadRequest(string body)
    {
        using var client = await SignInAdministratorAsync();

        using var response = await client.PostAsync(ControllerPath, Json(body));
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.AreEqual("400 application/problem+json Bad Request", await OutcomeAsync(response));
        Assert.IsFalse(problem.RootElement.TryGetProperty("errors", out _));
    }

    // Contract for controllers: no JSON content type is 415. (A minimal-API endpoint does not match
    // at all, and the /api fallback answers 404.)
    [TestMethod]
    public async Task NoBodyAtAll_OfAController_IsUnsupportedMediaType()
    {
        using var client = await SignInAdministratorAsync();

        using var response = await client.PostAsync(ControllerPath, null);

        Assert.AreEqual("415 application/problem+json Format nicht unterstützt", await OutcomeAsync(response));
    }

    // Contract: controllers accept JSON as deeply nested as minimal-API endpoints do (64 levels).
    [TestMethod]
    public async Task DeeplyNestedBody_OfAController_IsReadLikeByAMinimalApiEndpoint()
    {
        using var client = await SignInAdministratorAsync();
        var nested = new string('[', 40) + new string(']', 40);

        using var response = await client.PostAsync(ControllerPath, Json($$"""{ "name": "Tief", "type": "Personengemeinschaft", "ignored": {{nested}} }"""));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    // Contract: the swallowed exception of the passkey ceremony stays a clean refusal, never a 500.
    [TestMethod]
    public async Task PasskeyLogin_WithoutCredential_IsACleanRefusal()
    {
        using var client = s_development.CreateWebClient();

        using var response = await client.PostAsync("/api/auth/passkey/login", Json("""{ "rememberMe": false }"""));

        Assert.AreEqual("401 application/problem+json Anmeldung fehlgeschlagen", await OutcomeAsync(response));
    }

    // Contract: as above, and nothing is stored.
    [TestMethod]
    public async Task AddPasskey_WithoutCredential_IsACleanRefusal()
    {
        var (client, _) = await s_development.SignInNewUserAsync();
        using var signedIn = client;

        using var response = await signedIn.PostAsync("/api/account/passkeys", Json("""{ "name": "Handy" }"""));
        var list = await signedIn.GetFromJsonAsync<JsonElement>("/api/account/passkeys");

        Assert.AreEqual("400 application/problem+json Passkey nicht angelegt", await OutcomeAsync(response));
        Assert.AreEqual(0, list.GetArrayLength());
    }

    // Contract: every endpoint name in the inventory is an operation ID, so generated clients keep working.
    [TestMethod]
    public async Task OpenApiDocument_InDevelopment_ListsEveryEndpointNameAsOperation()
    {
        using var client = s_development.CreateClient();
        var names = EndpointInventory.Names(EndpointInventory.Describe(s_development.Services)).ToList();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var operationIds = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Where(operation => operation.Value.ValueKind == JsonValueKind.Object && operation.Value.TryGetProperty("operationId", out _))
            .Select(operation => operation.Value.GetProperty("operationId").GetString())
            .ToHashSet(StringComparer.Ordinal);

        Assert.IsNotEmpty(names);
        var missing = names.Where(name => !operationIds.Contains(name)).ToList();
        Assert.IsEmpty(missing, "Not in the OpenAPI document: " + string.Join(", ", missing));
    }

    // Not mapped, and the path looks like a file, so the web app fallback does not take it either.
    // A request without any endpoint falls under the fallback policy: no session, no answer.
    [TestMethod]
    public async Task OpenApiDocument_OutsideDevelopment_IsNotServed()
    {
        using var client = s_production.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.AreEqual("401 application/problem+json Nicht angemeldet", await OutcomeAsync(response));
    }

    [TestMethod]
    public async Task Logout_InDemoMode_Succeeds_AndTheNextRequestIsSignedInAgain()
    {
        using var client = s_demo.CreateWebClient();

        using var logout = await client.PostAsync("/api/auth/logout", null);
        var session = await client.GetFromJsonAsync<SessionBody>("/api/auth/me");

        Assert.AreEqual("204 no content type", await OutcomeAsync(logout), "Demo mode has nothing to sign out of, but must not fail.");
        Assert.AreEqual("demo@example.invalid", session?.User.Email);
    }

    /// <summary>A signed-in administrator in the Production environment.</summary>
    private static Task<HttpClient> SignInAdministratorAsync() => SignInAdministratorAsync(ApiFactory.NewEmail());

    private static async Task<HttpClient> SignInAdministratorAsync(string email)
    {
        var (key, _) = await s_production.CreateUserWithSecondFactorAsync(email, isAdmin: true);

        // Real operation issues secure cookies only; over plain http the client would not send them back.
        var client = s_production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "web");
        using var login = await ApiFactory.LoginAsync(client, email, ApiFactory.GoodPassword);
        using var code = await ApiFactory.SendCodeAsync(client, Totp.Compute(key));
        Assert.IsTrue(code.IsSuccessStatusCode, "The administrator could not sign in.");
        return client;
    }

    /// <summary>A signed-in administrator in the Production environment, with access to a new Mandant.</summary>
    private static async Task<(HttpClient Client, Guid MandantId)> SignInAdministratorWithMandantAsync()
    {
        var email = ApiFactory.NewEmail();
        var client = await SignInAdministratorAsync(email);
        var user = (await s_production.FindUserAsync(email))!;

        using var create = await client.PostAsJsonAsync("/api/admin/mandanten", new { name = "Probe GesbR", type = "Personengemeinschaft" });
        Assert.AreEqual(HttpStatusCode.OK, create.StatusCode);
        var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var assign = await client.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
        Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        return (client, mandantId);
    }

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    private static void AssertProblem(HttpStatusCode expected, HttpResponseMessage response)
    {
        Assert.AreEqual(expected, response.StatusCode);
        Assert.AreEqual(ProblemJson, response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>Status, media type and, for a ProblemDetails answer, its title: what a caller can tell apart.</summary>
    private static async Task<string> OutcomeAsync(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "no content type";
        if (mediaType != ProblemJson)
        {
            return $"{status} {mediaType}";
        }

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var title = problem.RootElement.TryGetProperty("title", out var value) ? value.GetString() : null;
        return $"{status} {mediaType} {title}";
    }
}
