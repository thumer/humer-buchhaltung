using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Api reads requests, calls a service and maps its outcome to an answer. Accounts, sign-in,
/// account e-mails and the database are handled behind the services in Infrastructure; the Api
/// must not reach for them directly. Checked on the compiled assembly's metadata: whenever IL
/// mentions a type of another assembly, in whatever construct (parameter, local, generic argument,
/// <c>GetRequiredService&lt;T&gt;()</c>, cast, <c>typeof</c>), the assembly carries a type reference
/// to it. That holds in Debug and Release alike, unlike what reflection over members can see.
/// The rules about endpoints are checked on the running application, minimal APIs and
/// controllers alike, through the same description the endpoint listing uses.
/// </summary>
[TestClass]
public sealed class ArchitectureTests
{
    private static readonly (string Namespace, string Name)[] Forbidden =
    [
        ("Microsoft.AspNetCore.Identity", "UserManager`1"),
        ("Microsoft.AspNetCore.Identity", "SignInManager`1"),
        ("HumerBuchhaltung.Infrastructure.Identity", "AppUser"),
        ("HumerBuchhaltung.Infrastructure.Identity", "AccountMailer"),
        ("HumerBuchhaltung.Infrastructure.Identity", "SecondFactorReset"),
        ("HumerBuchhaltung.Infrastructure.Persistence", "AppDbContext"),
    ];

    private static ApiFactory s_factory = null!;
    private static IReadOnlyList<EndpointInventory.EndpointRow> s_endpoints = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
        s_endpoints = EndpointInventory.Rows(s_factory.Services);
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public void ApiAssembly_DoesNotReferenceAccountInternalsOrTheDatabase()
    {
        var found = ForbiddenReferences(typeof(Program).Assembly.Location);

        Assert.IsEmpty(found, "Use a service of Application instead of: " + string.Join(", ", found));
    }

    // Guards the check itself: a reader that found nothing would let every violation through.
    // Infrastructure's services use the Identity managers; this test assembly uses AppUser and the
    // database context to prepare data. AccountMailer and SecondFactorReset are internal to
    // Infrastructure, so no other assembly can refer to them at all; they are listed for safety.
    [TestMethod]
    public void Check_FindsReferences_InAssembliesThatHaveThem()
    {
        var infrastructure = ForbiddenReferences(typeof(AppUser).Assembly.Location);
        var tests = ForbiddenReferences(typeof(ArchitectureTests).Assembly.Location);

        CollectionAssert.IsSubsetOf(
            new[] { "Microsoft.AspNetCore.Identity.SignInManager`1", "Microsoft.AspNetCore.Identity.UserManager`1" },
            infrastructure.ToList());
        CollectionAssert.IsSubsetOf(
            new[] { "HumerBuchhaltung.Infrastructure.Identity.AppUser", "HumerBuchhaltung.Infrastructure.Persistence.AppDbContext" },
            tests.ToList());
    }

    /// <summary>The controllers MVC actually serves, not only the classes that look like one.</summary>
    [TestMethod]
    public void Controllers_DeriveFromApiController_AndAreSealed()
    {
        var feature = new ControllerFeature();
        s_factory.Services.GetRequiredService<ApplicationPartManager>().PopulateFeature(feature);

        var wrong = feature.Controllers
            .Where(controller => !controller.IsSubclassOf(typeof(ApiController)) || !controller.IsSealed)
            .Select(controller => controller.Name)
            .ToList();

        Assert.IsNotEmpty(feature.Controllers);
        Assert.IsEmpty(wrong, "Controllers must be sealed and derive from ApiController: " + string.Join(", ", wrong));
    }

    /// <summary>Everything a controller serves belongs to the API, where the client-header check and the /api fallback apply.</summary>
    [TestMethod]
    public void EveryControllerRoute_LiesUnderApi()
    {
        var outside = s_endpoints
            .Where(row => row.Controller is not null && !row.Route.StartsWith("/api/", StringComparison.Ordinal))
            .Select(Describe)
            .ToList();

        Assert.IsTrue(s_endpoints.Any(row => row.Controller is not null));
        Assert.IsEmpty(outside, "Controller routes outside /api: " + string.Join(", ", outside));
    }

    /// <summary>
    /// The administrator's area is /api/admin, plus /api/users from before that convention. All of
    /// it, and nothing else, demands the policy Admin; the session can be older than a withdrawn
    /// right, so every such endpoint also checks the right against the database, and a controller
    /// there derives from <see cref="AdminApiController"/>, which carries both.
    /// </summary>
    [TestMethod]
    public void AdministratorArea_DemandsTheAdminPolicy_AndChecksTheRightAgainstTheDatabase()
    {
        var wrong = s_endpoints
            .Where(row => IsAdministratorArea(row) != row.Access.Contains("policy:Admin")
                || (row.Access.Contains("policy:Admin") && !row.Checks.Contains("admin-recheck"))
                || (IsAdministratorArea(row) && row.Controller is { } controller && !controller.IsSubclassOf(typeof(AdminApiController))))
            .Select(Describe)
            .ToList();

        Assert.IsTrue(s_endpoints.Any(IsAdministratorArea));
        Assert.IsEmpty(wrong, "Administrator area, policy Admin, admin-recheck and AdminApiController do not match: " + string.Join(", ", wrong));
    }

    /// <summary>
    /// Mandantentrennung: every route below /api/mandanten/{…} names its Mandant "mandantId", and
    /// the access check runs exactly where a route names a Mandant. Elsewhere there is no Mandant
    /// to check, and a check without one would always refuse.
    /// </summary>
    [TestMethod]
    public void MandantAccessCheck_RunsExactlyWhereTheRouteNamesAMandant()
    {
        var wrong = s_endpoints
            .Where(row => (IsBelowAMandant(row.Pattern) && row.Pattern.GetParameter("mandantId") is null)
                || (row.Pattern.GetParameter("mandantId") is not null) != row.Checks.Contains("mandant-access"))
            .Select(Describe)
            .ToList();

        Assert.IsTrue(s_endpoints.Any(row => row.Checks.Contains("mandant-access")));
        Assert.IsEmpty(wrong, "Mandant route and mandant-access check do not match: " + string.Join(", ", wrong));
    }

    private static bool IsAdministratorArea(EndpointInventory.EndpointRow row) =>
        new PathString(row.Route).StartsWithSegments("/api/admin") || new PathString(row.Route).StartsWithSegments("/api/users");

    /// <summary>/api/mandanten/{something}/…: the third segment is a parameter, which can only be a Mandant.</summary>
    private static bool IsBelowAMandant(RoutePattern pattern) =>
        pattern.PathSegments is [var api, var mandanten, var mandant, ..]
        && api.Parts is [RoutePatternLiteralPart { Content: "api" }]
        && mandanten.Parts is [RoutePatternLiteralPart { Content: "mandanten" }]
        && mandant.IsSimple && mandant.Parts[0].IsParameter;

    private static string Describe(EndpointInventory.EndpointRow row) => $"{row.Method} {row.Route}";

    /// <summary>
    /// The forbidden types the assembly refers to in another assembly, by namespace and name.
    /// Types an assembly defines itself are definitions, not references; that is why the guard
    /// test looks for the Identity managers, which Infrastructure uses but does not define.
    /// </summary>
    private static IReadOnlyList<string> ForbiddenReferences(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        return
        [
            .. metadata.TypeReferences
                .Select(handle => metadata.GetTypeReference(handle))
                .Select(reference => (metadata.GetString(reference.Namespace), metadata.GetString(reference.Name)))
                .Where(Forbidden.Contains)
                .Select(type => $"{type.Item1}.{type.Item2}")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }
}
