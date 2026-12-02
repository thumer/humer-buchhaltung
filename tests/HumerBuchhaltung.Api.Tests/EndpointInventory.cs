using System.Globalization;
using System.Text;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Describes every endpoint of the running application by what a caller and the security rules
/// can observe: method, route, access rule, checks, rate limit, body limit, name and summary.
/// Deliberately left out is everything that can differ between two ways of building the same
/// endpoint without changing behaviour (display names, declaring types, tags, order).
/// ACCESS shows policy names only; what each policy demands is pinned by
/// <c>EndpointInventoryTests.Policies_DemandWhatTheyDemandToday</c>. A bare <c>[Authorize]</c>
/// would read <c>policy:default</c>, which in this application is the same policy as the fallback.
/// </summary>
internal static class EndpointInventory
{
    public const string Header = "METHOD | ROUTE | ACCESS | CHECKS | RATE LIMIT | BODY LIMIT | NAME | SUMMARY";

    private const char Separator = '|';
    private const string None = "-";

    /// <summary>Every check the application implements, in the order the CHECKS column lists them.</summary>
    private static readonly Check[] KnownChecks =
    [
        // A middleware leaves no trace on the endpoint, so the cell follows the rule the middleware
        // itself applies. ClientHeaderTests proves on the real route table that the rule holds.
        new("client-header", endpoint => WebClientHeaderCheck.Covers(Route(endpoint.RoutePattern))),
        Filter<ActiveAdminFilter>("admin-recheck"),
        Filter<MandantAccessFilter>("mandant-access"),

        // Questions to the Assistent per person and minute; after the access check, when the person is known.
        Filter<Assistent.AssistentRateLimitFilter>("assistent-limit"),

        // Uploading and preparing Unterlagen per person and ten minutes; each sends text to the service for vectors.
        Filter<Steuerwissen.UnterlagenRateLimitFilter>("unterlagen-limit"),

        // Reviews by the language model per person and ten minutes; after the access check, when the person is known.
        Filter<Pruefung.PruefDurchsichtRateLimitFilter>("durchsicht-limit"),

        // Not a check of access: the action reads the uploaded file from the body itself, and the
        // form is not buffered by the framework first. Listed so that every filter is visible.
        Filter<StreamedUploadAttribute>("streamed-upload"),
    ];

    /// <summary>One line per endpoint, sorted by route and method, cells separated by <c>|</c>.</summary>
    public static IReadOnlyList<string> Describe(IServiceProvider services) => [.. Rows(services).Select(row => row.Line)];

    /// <summary>Every endpoint the application serves, sorted by route and method.</summary>
    public static IReadOnlyList<EndpointRow> Rows(IServiceProvider services)
    {
        var source = services.GetRequiredService<EndpointDataSource>();

        // Every check of the application is an MVC filter, which the action descriptor shows. An
        // endpoint filter (possible only on the remaining fallbacks) would leave no trace on the
        // finished endpoint and could hide a check. Building the endpoints once more as a group with
        // a finally convention shows the filters on the builder; that convention runs last.
        var grouped = source.GetGroupedEndpoints(new RouteGroupContext
        {
            Prefix = RoutePatternFactory.Parse("/"),
            ApplicationServices = services,
            FinallyConventions = [RefuseEndpointFilters],
        });

        var rows = grouped.Select(endpoint => Describe((RouteEndpoint)endpoint)).ToList();

        // The second build must describe the same endpoints the application actually serves.
        var served = source.Endpoints.Select(endpoint => Key((RouteEndpoint)endpoint)).Order(StringComparer.Ordinal);
        var rebuilt = grouped.Select(endpoint => Key((RouteEndpoint)endpoint)).Order(StringComparer.Ordinal);
        CollectionAssert.AreEqual(served.ToList(), rebuilt.ToList(), "Rebuilding the endpoints as a group gave a different set.");

        return [.. rows
            .OrderBy(row => row.Route, StringComparer.Ordinal)
            .ThenBy(row => row.Method, StringComparer.Ordinal)];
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

    private static EndpointRow Describe(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata;
        var sizeLimit = metadata.GetMetadata<IRequestSizeLimitMetadata>();
        return new EndpointRow(
            Methods(endpoint),
            Route(endpoint.RoutePattern),
            Access(metadata),
            Checks(endpoint),
            RateLimit(metadata),
            sizeLimit is null ? None : sizeLimit.MaxRequestBodySize?.ToString(CultureInfo.InvariantCulture) ?? "unlimited",
            Cell(metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName),
            Cell(metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary),
            endpoint.RoutePattern,
            metadata.GetMetadata<ControllerActionDescriptor>());
    }

    private static string Cell(IReadOnlyList<string> values) => values.Count == 0 ? None : string.Join(',', values);

    private static string Methods(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is { HttpMethods.Count: > 0 } methods
            ? string.Join(',', methods.HttpMethods.Order(StringComparer.Ordinal))
            : "*";

    /// <summary>
    /// Rebuilt from the parsed segments, so that "/a/b/", "a/b" and a group prefix joined with
    /// "/" all read the same. Names, constraints and case stay as written.
    /// </summary>
    public static string Route(RoutePattern pattern)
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
    private static IReadOnlyList<string> Access(EndpointMetadataCollection metadata)
    {
        if (metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return ["anonymous"];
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

        return rules.Count == 0 ? ["fallback"] : [.. rules];
    }

    private static IReadOnlyList<string> Checks(RouteEndpoint endpoint)
    {
        // A filter nobody gave a label would silently drop out of the listing.
        var unknown = FilterTypes(endpoint).FirstOrDefault(type => !KnownChecks.Any(check => check.Filter == type));
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"The filter {unknown.Name} has no label in {nameof(KnownChecks)}; add one so that the listing shows it.");
        }

        return [.. KnownChecks.Where(check => check.Runs(endpoint)).Select(check => check.Label)];
    }

    /// <summary>
    /// The MVC filters of the application that run for a controller action, read from its action
    /// descriptor. That descriptor lists the filters of every scope (global, controller, action), so
    /// a check stays visible whether it is set on the action, on a base controller or for all of MVC.
    /// The framework's own filters (model state, formatters, request size) are not checks of the
    /// application and are left out.
    /// </summary>
    private static IEnumerable<Type> FilterTypes(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<ActionDescriptor>()?.FilterDescriptors
            .Select(descriptor => IdentifyFilter(descriptor.Filter))
            .Where(type => type.Assembly == typeof(Program).Assembly) ?? [];

    /// <summary>A filter applied through an attribute is known by the type the attribute creates.</summary>
    private static Type IdentifyFilter(IFilterMetadata filter) => filter switch
    {
        ServiceFilterAttribute service => service.ServiceType,
        TypeFilterAttribute type => type.ImplementationType,
        _ => filter.GetType(),
    };

    private static Check Filter<TFilter>(string label) =>
        new(label, endpoint => FilterTypes(endpoint).Contains(typeof(TFilter)), typeof(TFilter));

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

    /// <summary>Refuses an endpoint filter: it would run a check that the listing cannot show.</summary>
    private static void RefuseEndpointFilters(EndpointBuilder builder)
    {
        if (builder.FilterFactories.Count > 0)
        {
            throw new InvalidOperationException(
                $"The endpoint {builder.DisplayName} has an endpoint filter. Implement checks as MVC filters on controllers, so that the listing shows them.");
        }
    }
    /// <summary>A check, how to tell that it runs for an endpoint, and the filter that implements it, if it is one.</summary>
    private sealed record Check(string Label, Func<RouteEndpoint, bool> Runs, Type? Filter = null);

    /// <summary>
    /// One endpoint with the cells of its line in the listing (<see cref="Line"/>), for rules that
    /// look at single cells. <see cref="Pattern"/> and <see cref="Action"/> are not in the
    /// listing; the action is null for the fallbacks, which are no controller actions.
    /// </summary>
    public sealed record EndpointRow(
        string Method,
        string Route,
        IReadOnlyList<string> Access,
        IReadOnlyList<string> Checks,
        string RateLimit,
        string BodyLimit,
        string Name,
        string Summary,
        RoutePattern Pattern,
        ControllerActionDescriptor? Action)
    {
        public string Line =>
            string.Join($" {Separator} ", Method, Route, Cell(Access), Cell(Checks), RateLimit, BodyLimit, Name, Summary);

        /// <summary>The controller of the action; null for the fallbacks.</summary>
        public Type? Controller => Action?.ControllerTypeInfo.AsType();
    }
}
