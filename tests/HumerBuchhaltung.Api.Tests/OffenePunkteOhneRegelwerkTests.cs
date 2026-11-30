using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The start page early in a year that has no rule set yet: today is fixed to Wednesday, 10 March 2027,
/// and only 2025 and 2026 have one. The running quarter cannot be calculated; everything else still shows.
/// </summary>
[TestClass]
public sealed class OffenePunkteOhneRegelwerkTests
{
    private static readonly DateTimeOffset Today = new(2027, 3, 10, 9, 0, 0, TimeSpan.Zero);
    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new OffenePunkteTests.FixedTime(Today));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task OffenePunkte_InAYearWithoutRuleSet_ReportTheRunningResultAsNotCalculated_AndShowTheRest()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");

        // The books were kept last year. The form refuses a Steuerschlüssel of a year without rule set;
        // an import could still bring such a Buchung.
        await AddAusgabeAsync(books, "WR-2026-088", new DateOnly(2026, 8, 10));
        await AddAusgabeAsync(books, "WR-2027-012", new DateOnly(2027, 2, 20));

        var offen = await books.OffenePunkteAsync(2027);

        var uva = offen.GetProperty("laufend").GetProperty("uva");
        Assert.AreEqual("2027-Q1", uva.GetProperty("kennung").GetString());
        Assert.AreEqual(JsonValueKind.Null, uva.GetProperty("ergebnis").ValueKind, "Without rule set there is no result, and no failure either.");
        CollectionAssert.AreEqual(
            new[] { "2026-Q3", "2026-Q4", "2027-Q1" },
            offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()).ToArray(),
            "The quarters of last year are due as well.");
        Assert.AreEqual(-23, offen.GetProperty("fristen")[1].GetProperty("tageBis").GetInt32(), "15 February to 10 March.");
        Assert.AreEqual((1, 240.00m), (offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32(), offen.GetProperty("ohneBeleg").GetProperty("summe").GetDecimal()));
        Assert.AreEqual("Frist", offen.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task Fristen_OfLastYear_AreLeftOut_WhenTheBooksStartedThisYear()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await AddAusgabeAsync(books, "WR-2027-013", new DateOnly(2027, 2, 20));

        var offen = await books.OffenePunkteAsync(2027);

        CollectionAssert.AreEqual(
            new[] { "2027-Q1" },
            offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()).ToArray(),
            "Last year's UVA was filed outside these books.");
        Assert.AreEqual("OhneBeleg", offen.GetProperty("naechsterSchritt").GetString());
    }

    /// <summary>A repair of 240,00 € gross without Beleg, paid five days later, written straight into the database.</summary>
    private static async Task AddAusgabeAsync(StartBooks books, string belegnummer, DateOnly belegdatum)
    {
        var lieferant = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/geschaeftspartner");
        var kategorien = await StartBooks.GetOkAsync(books.Client, $"{books.Path}/kategorien");
        var data = new BuchungData(
            BuchungArt.Ausgabe,
            Id(lieferant, "Elektro Probe"),
            belegnummer,
            belegdatum,
            null,
            belegdatum.AddDays(5),
            Zahlungsweg.Bank,
            null,
            null,
            [new BuchungPositionData("Wartung", Id(kategorien, "Instandhaltung"), "VSt20", 200.00m, 40.00m, 240.00m, null)]);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        context.Add(Buchung.Record(Guid.CreateVersion7(), books.MandantId, data, Herkunft.Manuell, BuchhaltungSamples.ByTester));
        await context.SaveChangesAsync();
    }

    private static Guid Id(JsonElement records, string name) =>
        records.EnumerateArray().Single(record => record.GetProperty("data").GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
}
