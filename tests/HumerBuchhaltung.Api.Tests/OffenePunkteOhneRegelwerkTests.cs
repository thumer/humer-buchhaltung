using System.Globalization;
using System.Text.Json;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The start page early in a year that has no rule set yet: today is fixed to 10 March of the first year after the last
/// rule set (<see cref="Regelwerke.ErstesJahrOhne"/>), so the test follows when a new rule set is added. The running quarter
/// cannot be calculated; everything else still shows.
/// </summary>
[TestClass]
public sealed class OffenePunkteOhneRegelwerkTests
{
    private static readonly int Jahr = Regelwerke.ErstesJahrOhne;
    private static readonly int Vorjahr = Jahr - 1;
    private static readonly DateTimeOffset Today = new(Jahr, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private static string Q(int jahr, int quartal) => string.Create(CultureInfo.InvariantCulture, $"{jahr}-Q{quartal}");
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
        await AddAusgabeAsync(books, "WR-VORJAHR-088", new DateOnly(Vorjahr, 8, 10));
        await AddAusgabeAsync(books, "WR-JAHR-012", new DateOnly(Jahr, 2, 20));

        var offen = await books.OffenePunkteAsync(Jahr);

        var uva = offen.GetProperty("laufend").GetProperty("uva");
        Assert.AreEqual(Q(Jahr, 1), uva.GetProperty("kennung").GetString());
        Assert.AreEqual(JsonValueKind.Null, uva.GetProperty("ergebnis").ValueKind, "Without rule set there is no result, and no failure either.");
        CollectionAssert.AreEqual(
            new[] { Q(Vorjahr, 3), Q(Vorjahr, 4), Q(Jahr, 1) },
            offen.GetProperty("fristen").EnumerateArray().Select(frist => frist.GetProperty("zeitraum").GetString()).ToArray(),
            "The quarters of last year are due as well.");
        var faellig = Voranmeldungszeitraum.Create(Vorjahr, UvaZeitraum.Quartal, 4).Faelligkeit;
        Assert.AreEqual(faellig.DayNumber - DateOnly.FromDateTime(Today.DateTime).DayNumber, offen.GetProperty("fristen")[1].GetProperty("tageBis").GetInt32(), "Due in February, overdue on 10 March.");
        Assert.AreEqual((1, 240.00m), (offen.GetProperty("ohneBeleg").GetProperty("anzahl").GetInt32(), offen.GetProperty("ohneBeleg").GetProperty("summe").GetDecimal()));
        Assert.AreEqual("Frist", offen.GetProperty("naechsterSchritt").GetString());
    }

    [TestMethod]
    public async Task Fristen_OfLastYear_AreLeftOut_WhenTheBooksStartedThisYear()
    {
        using var books = await StartBooks.NewAsync(s_factory, uva: "Quartal");
        await AddAusgabeAsync(books, "WR-JAHR-013", new DateOnly(Jahr, 2, 20));

        var offen = await books.OffenePunkteAsync(Jahr);

        CollectionAssert.AreEqual(
            new[] { Q(Jahr, 1) },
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
