using System.Globalization;
using System.Text;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Describes every endpoint of the running application by what a caller and the security rules
/// can observe: method, route, access rule, checks, rate limit, body limit, name and summary.
/// Deliberately left out is everything that differs between a minimal-API endpoint and a
/// controller action without changing behaviour (display names, declaring types, tags, order).
/// ACCESS shows policy names only; what each policy demands is pinned by
/// <c>EndpointInventoryTests.Policies_DemandWhatTheyDemandToday</c>. A bare <c>[Authorize]</c>
/// would read <c>policy:default</c>, which in this application is the same policy as the fallback.
/// </summary>
internal static class EndpointInventory
{
    public const string Header = "METHOD | ROUTE | ACCESS | CHECKS | RATE LIMIT | BODY LIMIT | NAME | SUMMARY";

    private const char Separator = '|';
    private const string None = "-";

    /// <summary>Every check the application implements as an endpoint filter, in the order the CHECKS column lists them.</summary>
    private static readonly (Type Filter, string Label)[] KnownChecks =
    [
        (typeof(WebClientHeaderFilter), "client-header"),
        (typeof(ActiveAdminFilter), "admin-recheck"),
        (typeof(MandantAccessFilter), "mandant-access"),
    ];

    /// <summary>One line per endpoint, sorted by route and method, cells separated by <c>|</c>.</summary>
    public static IReadOnlyList<string> Describe(IServiceProvider services)
    {
        var source = services.GetRequiredService<EndpointDataSource>();

        // Endpoint filters leave no trace on the finished endpoint. Building the endpoints once
        // more as a group with a finally convention lets us see them on the builder; that
        // convention runs after every convention of the application, when the list is complete.
        var grouped = source.GetGroupedEndpoints(new RouteGroupContext
        {
            Prefix = RoutePatternFactory.Parse("/"),
            ApplicationServices = services,
            FinallyConventions = [RecordEndpointFilters],
        });

        var rows = grouped.Select(endpoint => Describe((RouteEndpoint)endpoint)).ToList();

        // The second build must describe the same endpoints the application actually serves.
        var served = source.Endpoints.Select(endpoint => Key((RouteEndpoint)endpoint)).Order(StringComparer.Ordinal);
        var rebuilt = grouped.Select(endpoint => Key((RouteEndpoint)endpoint)).Order(StringComparer.Ordinal);
        CollectionAssert.AreEqual(served.ToList(), rebuilt.ToList(), "Rebuilding the endpoints as a group gave a different set.");

        return [.. rows
            .OrderBy(row => row[1], StringComparer.Ordinal)
            .ThenBy(row => row[0], StringComparer.Ordinal)
            .Select(row => string.Join($" {Separator} ", row))];
    }

    /// <summary>Reads a checked-in listing; blank lines and lines starting with <c>#</c> are comments.</summary>
    public static IReadOnlyList<string> Parse(string text) =>
        [.. text
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(Canonical)];

    /// <summary>The METHOD and ROUTE cells, which together must identify an endpoint.</summary>
    public static string RouteKey(string line) => string.Join($" {Separator} ", line.Split(Separator).Take(2).Select(cell => cell.Trim()));

    /// <summary>The NAME cells that are set.</summary>
    public static IEnumerable<string> Names(IEnumerable<string> lines) =>
        lines.Select(line => line.Split(Separator)[6].Trim()).Where(name => name != None);

    /// <summary>The listing as it is checked in: columns aligned, the summary last and unpadded, LF line ends.</summary>
    public static string Render(IReadOnlyList<string> lines, string title)
    {
        // The header is a comment; its "#" belongs to the first cell so that the columns line up.
        var rows = new List<string[]> { ("# " + Header).Split(Separator).Select(cell => cell.Trim()).ToArray() };
        rows.AddRange(lines.Select(line => line.Split(Separator).Select(cell => cell.Trim()).ToArray()));
        var widths = Enumerable.Range(0, rows[0].Length).Select(column => rows.Max(row => row[column].Length)).ToArray();

        var text = new StringBuilder();
        text.Append("# ").Append(title).Append('\n');
        text.Append("# Compared cell by cell; spacing does not matter. EndpointInventoryTests explains how to update it.\n");
        text.Append("#\n");
        foreach (var row in rows)
        {
            var cells = row.Select((cell, column) => column == widths.Length - 1 ? cell : cell.PadRight(widths[column]));
            text.Append(string.Join($" {Separator} ", cells).TrimEnd()).Append('\n');
        }

        return text.ToString();
    }

    private static string Canonical(string line) =>
        string.Join($" {Separator} ", line.Split(Separator).Select(cell => cell.Trim()));

    private static string Key(RouteEndpoint endpoint) => $"{Methods(endpoint)} {Route(endpoint.RoutePattern)}";

    private static string[] Describe(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata;
        var sizeLimit = metadata.GetMetadata<IRequestSizeLimitMetadata>();
        return
        [
            Methods(endpoint),
            Route(endpoint.RoutePattern),
            Access(metadata),
            Checks(endpoint),
            RateLimit(metadata),
            sizeLimit is null ? None : sizeLimit.MaxRequestBodySize?.ToString(CultureInfo.InvariantCulture) ?? "unlimited",
            Cell(metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName),
            Cell(metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary),
        ];
    }

    private static string Methods(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is { HttpMethods.Count: > 0 } methods
            ? string.Join(',', methods.HttpMethods.Order(StringComparer.Ordinal))
            : "*";

    /// <summary>
    /// Rebuilt from the parsed segments, so that "/a/b/", "a/b" and a group prefix joined with
    /// "/" all read the same. Names, constraints and case stay as written.
    /// </summary>
    private static string Route(RoutePattern pattern)
    {
        var segments = pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(Part)));
        return "/" + string.Join('/', segments);

        static string Part(RoutePatternPart part) => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => Parameter(parameter),
            _ => throw new NotSupportedException($"Unknown route part {part.GetType().Name}."),
        };

        static string Parameter(RoutePatternParameterPart parameter)
        {
            var text = new StringBuilder("{");
            if (parameter.IsCatchAll)
            {
                text.Append(parameter.EncodeSlashes ? "*" : "**");
            }

            text.Append(parameter.Name);
            foreach (var policy in parameter.ParameterPolicies)
            {
                text.Append(':').Append(policy.Content ?? policy.ParameterPolicy?.GetType().Name);
            }

            if (parameter.IsOptional)
            {
                text.Append('?');
            }

            if (parameter.Default is not null)
            {
                text.Append('=').Append(parameter.Default);
            }

            return text.Append('}').ToString();
        }
    }

    /// <summary>
    /// "anonymous" wins over everything, as in the authorization middleware. Without any
    /// authorization metadata the fallback policy applies (session with second factor).
    /// </summary>
    private static string Access(EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return "anonymous";
        }

        var rules = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var data in metadata.GetOrderedMetadata<IAuthorizeData>())
        {
            rules.Add($"policy:{data.Policy ?? "default"}");
            if (!string.IsNullOrEmpty(data.Roles))
            {
                rules.Add($"roles:{data.Roles}");
            }

            if (!string.IsNullOrEmpty(data.AuthenticationSchemes))
            {
                rules.Add($"schemes:{data.AuthenticationSchemes}");
            }
        }

        if (metadata.GetMetadata<AuthorizationPolicy>() is not null || metadata.GetMetadata<IAuthorizationRequirementData>() is not null)
        {
            rules.Add("inline-policy");
        }

        return rules.Count == 0 ? "fallback" : string.Join(',', rules);
    }

    private static string Checks(RouteEndpoint endpoint)
    {
        // A filter nobody gave a label would silently drop out of the listing.
        var unknown = endpoint.Metadata.GetMetadata<EndpointFilterTypes>()?.Types
            .FirstOrDefault(type => !KnownChecks.Any(check => check.Filter == type));
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"The endpoint filter {unknown.Name} has no label in {nameof(KnownChecks)}; add one so that the listing shows it.");
        }

        var checks = KnownChecks.Where(check => RunsCheck(endpoint, check.Filter)).Select(check => check.Label).ToList();
        return checks.Count == 0 ? None : string.Join(',', checks);
    }

    /// <summary>
    /// Whether the check implemented by <paramref name="filterType"/> runs for the endpoint.
    /// Today all checks are minimal-API endpoint filters, recorded by <see cref="RecordEndpointFilters"/>.
    /// To adapt in step 3, when they become MVC filters: also look for them in the endpoint metadata
    /// as <c>IFilterMetadata</c> (the filter itself, <c>ServiceFilterAttribute.ServiceType</c> or
    /// <c>TypeFilterAttribute.ImplementationType</c>), mapped to the same check; the listing stays as it is.
    /// A check that becomes a global MVC filter, middleware or an authorization requirement leaves no
    /// trace on the endpoint and is invisible here: it must then be pinned by a different test.
    /// </summary>
    private static bool RunsCheck(RouteEndpoint endpoint, Type filterType) =>
        endpoint.Metadata.GetMetadata<EndpointFilterTypes>()?.Types.Contains(filterType) == true;

    /// <summary>
    /// The last attribute wins, as in the rate-limiting middleware; switching it off beats any policy.
    /// </summary>
    private static string RateLimit(EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
        {
            return "disabled";
        }

        return metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? None;
    }

    private static string Cell(string? value) =>
        string.IsNullOrWhiteSpace(value) ? None : value.Replace(Separator, '/').Trim();

    private static void RecordEndpointFilters(EndpointBuilder builder) =>
        builder.Metadata.Add(new EndpointFilterTypes([.. builder.FilterFactories.Select(IdentifyFilter)]));

    /// <summary>
    /// <c>AddEndpointFilter&lt;TFilter&gt;()</c> registers a lambda whose closure is generic over
    /// the filter type; that is the only place the type is still visible. A factory we cannot
    /// identify is reported, so that a changed framework fails the test instead of hiding a check.
    /// </summary>
    private static Type IdentifyFilter(Func<EndpointFilterFactoryContext, EndpointFilterDelegate, EndpointFilterDelegate> factory)
    {
        var closure = factory.Target?.GetType();
        var filter = closure is { IsGenericType: true }
            ? closure.GetGenericArguments().FirstOrDefault(type => typeof(IEndpointFilter).IsAssignableFrom(type))
            : null;
        return filter ?? throw new InvalidOperationException(
            $"An endpoint filter could not be identified (factory {factory.Method.DeclaringType}.{factory.Method.Name}); adapt {nameof(IdentifyFilter)}.");
    }

    private sealed record EndpointFilterTypes(IReadOnlyList<Type> Types);
}
