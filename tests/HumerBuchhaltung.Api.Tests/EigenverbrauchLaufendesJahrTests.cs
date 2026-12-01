using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>The Eigenverbrauch of a year that has not ended on the Austrian clock: shown, but not taken over.</summary>
[TestClass]
public sealed class EigenverbrauchLaufendesJahrTests
{
    private static ApiFactory s_factory = null!;

    /// <summary>The last day of November 2026: the year is still running.</summary>
    private static readonly DateTimeOffset Heute = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new EigenverbrauchTests.FixedTime(Heute));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task RunningYear_ShowsTheCalculation_ButSaysItIsMissingTheEndOfTheYear_AndIsNotTakenOver()
    {
        using var books = await EigenverbrauchTests.NewBooksAsync(factory: s_factory);
        var jahr = await EigenverbrauchTests.WorkedYearAsync(books);

        using var transfer = await books.Client.PostAsJsonAsync(books.Uebernahme(), new { geschaeftspartnerId = books.Beteiligte, version = EigenverbrauchTests.Version(jahr) });

        CollectionAssert.AreEqual(new[] { "JahrLaeuftNoch" }, jahr.GetProperty("berechnung").GetProperty("fehlt").EnumerateArray().Select(entry => entry.GetString()).ToArray());
        Assert.AreEqual(198.83m, jahr.GetProperty("berechnung").GetProperty("ergebnis").GetProperty("betragNetto").GetDecimal(), "The figures so far are shown for checking.");
        var problem = await EigenverbrauchTests.ProblemAsync(transfer);
        Assert.AreEqual("Noch kein Ergebnis", problem.Title);
        Assert.Contains("das Ende des Jahres", problem.Detail!);
        Assert.AreEqual(JsonValueKind.Null, (await EigenverbrauchTests.JahrAsync(books)).GetProperty("uebernahme").ValueKind);
    }
}
