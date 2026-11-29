using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The client-header check is a middleware and leaves no trace on an endpoint; the endpoint
/// listing shows it by rule. This walks the real route table and proves the rule: every changing
/// request, to a controller or a minimal-API endpoint, is refused without the header. The check
/// covers /api only, so a changing endpoint mapped anywhere else fails here as well.
/// </summary>
[TestClass]
public sealed class ClientHeaderTests
{
    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task EveryChangingEndpoint_WithoutClientHeader_IsRefused()
    {
        var endpoints = ChangingEndpoints();
        using var client = await CallerWithEveryAccessAsync();
        var accepted = new List<string>();

        foreach (var (method, endpoint) in endpoints)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), SamplePath(endpoint.RoutePattern))
            {
                Content = new StringContent("{}", MediaTypeHeaderValue.Parse("application/json")),
            };
            using var response = await client.SendAsync(request);
            if (!await IsRefusedForMissingHeaderAsync(response))
            {
                accepted.Add($"{method} {EndpointInventory.Route(endpoint.RoutePattern)}: {(int)response.StatusCode}");
            }
        }

        Assert.IsTrue(endpoints.Any(entry => IsController(entry.Endpoint)), "No controller action was tried.");
        Assert.IsTrue(endpoints.Any(entry => !IsController(entry.Endpoint)), "No minimal-API endpoint was tried.");
        Assert.IsEmpty(accepted, "Not refused without the client header: " + string.Join(", ", accepted));
    }

    /// <summary>Each changing method of each endpoint, wherever it lies; "any method" stands for POST.</summary>
    private static List<(string Method, RouteEndpoint Endpoint)> ChangingEndpoints() =>
    [
        .. s_factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => Methods(endpoint).Select(method => (method, endpoint)))
            .Where(entry => !(HttpMethods.IsGet(entry.method) || HttpMethods.IsHead(entry.method) || HttpMethods.IsOptions(entry.method))),
    ];

    private static IReadOnlyList<string> Methods(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is { HttpMethods.Count: > 0 } metadata
            ? metadata.HttpMethods
            : [HttpMethods.Post];

    /// <summary>
    /// Signed in completely as an administrator and carrying a backup token, so that no endpoint
    /// refuses the request for lack of access before the header is looked at.
    /// </summary>
    private static async Task<HttpClient> CallerWithEveryAccessAsync()
    {
        var (client, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (var key = RSA.Create(3072))
        {
            await BackupTests.RegisterKeyAsync(client, key);
        }

        var token = await BackupTests.CreateTokenAsync(client);
        client.DefaultRequestHeaders.Remove(ApiFactory.ClientHeader);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    /// <summary>A concrete path for a route: a fresh ID for a GUID parameter, a placeholder for any other.</summary>
    private static string SamplePath(RoutePattern pattern)
    {
        var segments = pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart { ParameterPolicies: var policies } when policies.Any(policy => policy.Content == "guid") =>
                Guid.NewGuid().ToString(),
            RoutePatternParameterPart => "probe",
            _ => throw new NotSupportedException($"Unknown route part {part.GetType().Name}."),
        })));
        return "/" + string.Join('/', segments);
    }

    private static async Task<bool> IsRefusedForMissingHeaderAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.BadRequest || response.Content.Headers.ContentType?.MediaType != "application/problem+json")
        {
            return false;
        }

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.TryGetProperty("title", out var title) && title.GetString() == "Anfrage abgelehnt";
    }

    private static bool IsController(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null;
}
