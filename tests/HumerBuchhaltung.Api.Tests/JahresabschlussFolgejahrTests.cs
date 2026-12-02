using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Two years closed one after the other, with a fixed clock on 20 February 2028: the Buchungen that count in both years at
/// the turn of the year are reported with the next year's UVA and festgeschrieben with its closing.
/// </summary>
[TestClass]
public sealed class JahresabschlussFolgejahrTests
{
    private static readonly DateTimeOffset Heute = new(2028, 2, 20, 9, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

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
    public async Task JanuaryPaymentAssignedToTheClosedYear_IsReportedWithTheNextYear_AndFestgeschriebenWithItsClosing()
    {
        // Arrange: 2026 booked, reported and closed. J1 (paid 5.1.2027, assigned to 2026) stays confirmed; J2 (paid
        // 28.12.2026, reported in the fourth quarter 2026, assigned to 2027) stays reported.
        using var jahr = await JahresabschlussTests.NeuesJahrAsync(s_factory);
        await AbschliessenAsync(jahr, 2026);
        Assert.AreEqual(("Geprueft", "Gemeldet"), (await JahresabschlussTests.StatusAsync(jahr, "J1"), await JahresabschlussTests.StatusAsync(jahr, "J2")));

        // Act: the first quarter of 2027 is reported – it contains J1 – then the rest, then 2027 is closed.
        using var q1 = await jahr.Client.PostAsJsonAsync($"{jahr.Path}/uva/2027-Q1/meldung", new { gemeldetAm = "2027-04-14" });
        var nachQ1 = await JahresabschlussTests.StatusAsync(jahr, "J1");
        foreach (var (quartal, am) in new[] { (2, "2027-07-14"), (3, "2027-10-14"), (4, "2028-02-14") })
        {
            await jahr.Books.PostOkAsync($"{jahr.Path}/uva/2027-Q{quartal}/meldung", new { gemeldetAm = am });
        }

        var stand2027 = await jahr.Client.GetFromJsonAsync<JsonElement>(jahr.Abschluss(2027));
        var abgeschlossen = await AbschliessenAsync(jahr, 2027);

        // Assert
        Assert.AreEqual(HttpStatusCode.OK, q1.StatusCode, await q1.Content.ReadAsStringAsync());
        Assert.AreEqual("Gemeldet", nachQ1, "The report of the open period marks it, though its Einnahmen-Ausgaben-Rechnung is closed.");
        Assert.AreEqual(2, stand2027.GetProperty("festzuschreiben").GetInt32(), "J1 and J2, each with the later of its years.");
        Assert.AreEqual(2, abgeschlossen.GetProperty("abschluss").GetProperty("festgeschrieben").GetInt32());
        Assert.AreEqual(("Festgeschrieben", "Festgeschrieben"), (await JahresabschlussTests.StatusAsync(jahr, "J1"), await JahresabschlussTests.StatusAsync(jahr, "J2")));
    }

    private static async Task<JsonElement> AbschliessenAsync(JahresabschlussTests.Jahr jahr, int year)
    {
        var stand = await jahr.Client.GetFromJsonAsync<JsonElement>(jahr.Abschluss(year));
        Assert.IsTrue(stand.GetProperty("abschliessbar").GetBoolean(), stand.ToString());
        return await jahr.Books.PostOkAsync(jahr.Abschluss(year), new { bestaetigt = true, stand = stand.GetProperty("stand").GetString() });
    }
}
