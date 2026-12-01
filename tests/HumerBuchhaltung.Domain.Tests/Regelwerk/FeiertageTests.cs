using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>Austrian public holidays and the end of a deadline that falls on a day without business (§ 108 Abs. 3 BAO).</summary>
[TestClass]
public sealed class FeiertageTests
{
    [TestMethod]
    [DataRow(2024, "2024-03-31")]
    [DataRow(2025, "2025-04-20")]
    [DataRow(2026, "2026-04-05")]
    [DataRow(2027, "2027-03-28")]
    [DataRow(2038, "2038-04-25")]
    public void Ostersonntag_IsTheKnownDate(int jahr, string ostern)
    {
        Assert.AreEqual(D(ostern), Feiertage.Ostersonntag(jahr));
    }

    [TestMethod]
    public void Of2026_HasTheThirteenHolidays_WithTheMovableOnesFromEaster()
    {
        var feiertage = Feiertage.Of(2026);

        CollectionAssert.AreEqual(
            new[]
            {
                D("2026-01-01"), D("2026-01-06"), D("2026-04-06"), D("2026-05-01"), D("2026-05-14"), D("2026-05-25"), D("2026-06-04"),
                D("2026-08-15"), D("2026-10-26"), D("2026-11-01"), D("2026-12-08"), D("2026-12-25"), D("2026-12-26"),
            },
            feiertage.Select(entry => entry.Tag).ToArray());
        Assert.AreEqual("Fronleichnam", feiertage.Single(entry => entry.Tag == D("2026-06-04")).Name);
    }

    [TestMethod]
    [DataRow("2026-04-03")] // Karfreitag
    [DataRow("2026-12-24")]
    [DataRow("2026-12-31")]
    public void KarfreitagAndTheLastDaysOfTheYear_AreNoPublicHolidays(string tag)
    {
        Assert.IsFalse(Feiertage.IsGesetzlicherFeiertag(D(tag)));
    }

    [TestMethod]
    [DataRow("2026-05-15", "2026-05-15")] // Friday
    [DataRow("2026-11-15", "2026-11-16")] // Sunday
    [DataRow("2026-08-15", "2026-08-17")] // Saturday and holiday, then Sunday
    [DataRow("2026-04-03", "2026-04-07")] // Karfreitag, weekend, Ostermontag
    [DataRow("2026-12-24", "2026-12-28")] // 24.12., Christtag, Stefanitag, Sunday
    [DataRow("2026-12-31", "2026-12-31")] // a Thursday: 31.12. moves nothing
    [DataRow("2027-01-01", "2027-01-04")] // Neujahr, then the weekend
    [DataRow("2026-06-04", "2026-06-05")] // Fronleichnam
    public void Fristende_IsTheDayOrTheNextDayADeadlineCanEndOn(string kalender, string ende)
    {
        Assert.AreEqual(D(ende), Feiertage.Fristende(D(kalender)));
    }

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
