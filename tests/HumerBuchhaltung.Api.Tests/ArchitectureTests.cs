using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HumerBuchhaltung.Infrastructure.Identity;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Api reads requests, calls a service and maps its outcome to an answer. Accounts, sign-in,
/// account e-mails and the database are handled behind the services in Infrastructure; the Api
/// must not reach for them directly. Checked on the compiled assembly's metadata: whenever IL
/// mentions a type of another assembly, in whatever construct (parameter, local, generic argument,
/// <c>GetRequiredService&lt;T&gt;()</c>, cast, <c>typeof</c>), the assembly carries a type reference
/// to it. That holds in Debug and Release alike, unlike what reflection over members can see.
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
