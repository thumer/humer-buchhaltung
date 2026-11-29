using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Pins down which endpoints exist and how each is protected, so that rebuilding one in another
/// way (another controller, another base class, another filter) provably changes nothing a caller sees.
/// The expected listings are the text files in the folder EndpointInventory next to this test.
/// </summary>
/// <remarks>
/// Updating a listing on purpose: run the test, check the differing lines in the failure message,
/// then copy the actual listing it wrote (path in the message, under the test binaries) over the
/// checked-in file and let the review of the commit look at that difference. Never edit the
/// expected file to make a red test green without understanding why the endpoint changed.
/// </remarks>
[TestClass]
public sealed class EndpointInventoryTests
{
    private const string Folder = "tests/HumerBuchhaltung.Api.Tests/EndpointInventory";

    private static ApiFactory s_normal = null!;
    private static ApiFactory s_demo = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_normal = new ApiFactory();
        s_demo = ApiFactory.Demo();
        await Task.WhenAll(s_normal.InitializeAsync(), s_demo.InitializeAsync());
    }

    [ClassCleanup]
    public static async Task StopAsync()
    {
        await s_normal.DisposeAsync();
        await s_demo.DisposeAsync();
    }

    [TestMethod]
    public void NormalMode_Endpoints_MatchTheExpectedListing()
    {
        var actual = EndpointInventory.Describe(s_normal.Services);

        AssertMatches("Endpoints.Normal.txt", "Endpoints in normal operation (environment Development).", actual);
    }

    [TestMethod]
    public void DemoMode_Endpoints_MatchTheExpectedListing()
    {
        var actual = EndpointInventory.Describe(s_demo.Services);

        AssertMatches("Endpoints.Demo.txt", "Endpoints in demo mode (environment Development): no way to sign in.", actual);
    }

    /// <summary>The listings show policy names; this is what the names stand for.</summary>
    [TestMethod]
    public async Task Policies_DemandWhatTheyDemandToday()
    {
        var policies = s_normal.Services.GetRequiredService<IAuthorizationPolicyProvider>();

        var fallback = Demands(await policies.GetFallbackPolicyAsync());
        var @default = Demands(await policies.GetDefaultPolicyAsync());
        var anySession = Demands(await policies.GetPolicyAsync("AnySession"));
        var admin = Demands(await policies.GetPolicyAsync("Admin"));
        var backup = Demands(await policies.GetPolicyAsync("Backup"));

        string[] fullSession = ["authenticated user", "claim:amr=mfa"];
        CollectionAssert.AreEqual(fullSession, fallback, "Fallback: " + string.Join(", ", fallback));
        CollectionAssert.AreEqual(fullSession, @default, "Default: " + string.Join(", ", @default));
        CollectionAssert.AreEqual(new[] { "authenticated user" }, anySession, "AnySession: " + string.Join(", ", anySession));
        CollectionAssert.AreEqual(
            new[] { "authenticated user", "claim:amr=mfa", "claim:hb:admin=true" },
            admin,
            "Admin: " + string.Join(", ", admin));
        CollectionAssert.AreEqual(new[] { "claim:hb:backup=*", "scheme:BackupToken" }, backup, "Backup: " + string.Join(", ", backup));
    }

    /// <summary>Requirements and schemes of a policy as sorted text; "*" means any value of the claim.</summary>
    private static string[] Demands(AuthorizationPolicy? policy)
    {
        Assert.IsNotNull(policy, "The policy does not exist.");
        return
        [
            .. policy.Requirements
                .Select(requirement => requirement switch
                {
                    DenyAnonymousAuthorizationRequirement => "authenticated user",
                    ClaimsAuthorizationRequirement claim =>
                        $"claim:{claim.ClaimType}={(claim.AllowedValues is { } values && values.Any() ? string.Join(',', values) : "*")}",
                    _ => $"requirement:{requirement.GetType().Name}",
                })
                .Concat(policy.AuthenticationSchemes.Select(scheme => $"scheme:{scheme}"))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static void AssertMatches(string file, string title, IReadOnlyList<string> actual)
    {
        var expected = EndpointInventory.Parse(ReadExpected(file));

        // Compared as sorted sequences, so that an endpoint mapped twice shows as an extra line.
        var missing = Subtract(expected, actual);
        var unexpected = Subtract(actual, expected);

        // Two endpoints with the same method and route are ambiguous at runtime, whatever else differs.
        var ambiguous = actual.GroupBy(EndpointInventory.RouteKey, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key} ({group.Count()} times)")
            .ToList();
        if (missing.Count == 0 && unexpected.Count == 0 && ambiguous.Count == 0)
        {
            return;
        }

        // Written next to the test binaries, ready to replace the checked-in file after review.
        var actualPath = Path.Combine(AppContext.BaseDirectory, "EndpointInventory", "actual", file);
        Directory.CreateDirectory(Path.GetDirectoryName(actualPath)!);
        File.WriteAllText(actualPath, EndpointInventory.Render(actual, title));

        var message = new StringBuilder();
        message.AppendLine($"The endpoints differ from the expected listing {file}.");
        message.AppendLine($"Expected but not found ({missing.Count}):");
        missing.ForEach(line => message.AppendLine($"  - {line}"));
        message.AppendLine($"Found but not expected ({unexpected.Count}):");
        unexpected.ForEach(line => message.AppendLine($"  + {line}"));
        if (ambiguous.Count > 0)
        {
            message.AppendLine($"Mapped more than once ({ambiguous.Count}):");
            ambiguous.ForEach(line => message.AppendLine($"  ! {line}"));
        }

        message.AppendLine("Columns: " + EndpointInventory.Header);
        message.Append($"If the change is intended, replace {Folder}/{file} with {actualPath} and review the difference in the commit.");
        Assert.Fail(message.ToString());
    }

    /// <summary>The lines of <paramref name="from"/> left over after removing each line of <paramref name="lines"/> once.</summary>
    private static List<string> Subtract(IReadOnlyList<string> from, IReadOnlyList<string> lines)
    {
        var rest = from.Order(StringComparer.Ordinal).ToList();
        foreach (var line in lines)
        {
            rest.Remove(line);
        }

        return rest;
    }

    private static string ReadExpected(string file)
    {
        using var stream = typeof(EndpointInventoryTests).Assembly.GetManifestResourceStream($"EndpointInventory.{file}")
            ?? throw new InvalidOperationException($"The expected listing {file} is not embedded in the test assembly.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
