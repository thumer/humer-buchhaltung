using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class VoranmeldungszeitraumTests
{
    [TestMethod]
    [DataRow(1, "2026-01-01", "2026-03-31", "2026-05-15", "1. Quartal 2026")]
    [DataRow(2, "2026-04-01", "2026-06-30", "2026-08-17", "2. Quartal 2026")] // 15.08. Saturday and Mariä Himmelfahrt, 16.08. Sunday
    [DataRow(3, "2026-07-01", "2026-09-30", "2026-11-16", "3. Quartal 2026")] // 15.11. Sunday
    [DataRow(4, "2026-10-01", "2026-12-31", "2027-02-15", "4. Quartal 2026")]
    public void Quartal_HasItsDatesAndIsDueOnThe15thOfTheSecondMonthAfter_OrTheNextWorkingDay(int quartal, string von, string bis, string faellig, string label)
    {
        var zeitraum = Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, quartal);

        Assert.AreEqual(D(von), zeitraum.Von);
        Assert.AreEqual(D(bis), zeitraum.Bis);
        Assert.AreEqual(D(faellig), zeitraum.Faelligkeit);
        Assert.AreEqual(label, zeitraum.Label);
    }

    [TestMethod]
    [DataRow(2025, 12, "2025-12-31", "2026-02-16", "Dezember 2025", "2025-12")] // 15.02.2026 Sunday
    [DataRow(2026, 1, "2026-01-31", "2026-03-16", "Jänner 2026", "2026-01")] // 15.03.2026 Sunday
    [DataRow(2024, 2, "2024-02-29", "2024-04-15", "Februar 2024", "2024-02")]
    [DataRow(2026, 11, "2026-11-30", "2027-01-15", "November 2026", "2026-11")]
    public void Monat_HasItsDatesAndIsDueOnThe15thOfTheSecondMonthAfter_OrTheNextWorkingDay(int jahr, int monat, string bis, string faellig, string label, string kennung)
    {
        var zeitraum = Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Monat, monat);

        Assert.AreEqual(new DateOnly(jahr, monat, 1), zeitraum.Von);
        Assert.AreEqual(D(bis), zeitraum.Bis);
        Assert.AreEqual(D(faellig), zeitraum.Faelligkeit);
        Assert.AreEqual(label, zeitraum.Label);
        Assert.AreEqual(kennung, zeitraum.Kennung);
    }

    [TestMethod]
    public void Faelligkeit_OnKarfreitag_MovesPastEasterMonday()
    {
        // February 2022 was due on 15.04.2022: Karfreitag, then Saturday, Sunday and Ostermontag (§ 108 Abs. 3 BAO).
        var zeitraum = Voranmeldungszeitraum.Create(2022, UvaZeitraum.Monat, 2);

        Assert.AreEqual(D("2022-04-15"), zeitraum.FaelligkeitLautKalender);
        Assert.AreEqual(D("2022-04-19"), zeitraum.Faelligkeit);
    }

    [TestMethod]
    public void MeldbarAb_IsTheDayAfterThePeriodEnded()
    {
        var zeitraum = Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 4);

        Assert.AreEqual(D("2027-01-01"), zeitraum.MeldbarAb);
        Assert.IsFalse(zeitraum.IstMeldbar(D("2026-12-31")), "On the last day it is still running.");
        Assert.IsTrue(zeitraum.IstMeldbar(D("2027-01-01")));
    }

    [TestMethod]
    [DataRow("2025-12-31", "2025-Q4", "2025-12")]
    [DataRow("2026-01-01", "2026-Q1", "2026-01")]
    [DataRow("2026-06-30", "2026-Q2", "2026-06")]
    [DataRow("2026-07-01", "2026-Q3", "2026-07")]
    public void Containing_FindsThePeriodOfADay(string day, string quartal, string monat)
    {
        Assert.AreEqual(quartal, Voranmeldungszeitraum.Containing(D(day), UvaZeitraum.Quartal).Kennung);
        Assert.AreEqual(monat, Voranmeldungszeitraum.Containing(D(day), UvaZeitraum.Monat).Kennung);
        Assert.IsTrue(Voranmeldungszeitraum.Containing(D(day), UvaZeitraum.Quartal).Contains(D(day)));
    }

    [TestMethod]
    public void OfJahr_ListsAllPeriodsInOrderWithoutGaps()
    {
        var quartale = Voranmeldungszeitraum.OfJahr(2026, UvaZeitraum.Quartal);
        var monate = Voranmeldungszeitraum.OfJahr(2026, UvaZeitraum.Monat);

        Assert.HasCount(4, quartale);
        Assert.HasCount(12, monate);
        foreach (var list in new[] { quartale, monate })
        {
            Assert.AreEqual(new DateOnly(2026, 1, 1), list[0].Von);
            Assert.AreEqual(new DateOnly(2026, 12, 31), list[^1].Bis);
            for (var index = 1; index < list.Count; index++)
            {
                Assert.AreEqual(list[index - 1].Bis.AddDays(1), list[index].Von);
            }
        }
    }

    [TestMethod]
    public void Create_RejectsAMandantWithoutUva()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Voranmeldungszeitraum.Create(2026, UvaZeitraum.Keiner, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Voranmeldungszeitraum.Containing(new DateOnly(2026, 5, 1), UvaZeitraum.Keiner));
    }

    [TestMethod]
    [DataRow(UvaZeitraum.Quartal, 0)]
    [DataRow(UvaZeitraum.Quartal, 5)]
    [DataRow(UvaZeitraum.Monat, 13)]
    public void Create_RejectsANumberOutsideTheYear(UvaZeitraum art, int nummer)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Voranmeldungszeitraum.Create(2026, art, nummer));
    }

    [TestMethod]
    public void Create_IsEqualForTheSamePeriod()
    {
        Assert.AreEqual(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 4), Voranmeldungszeitraum.Containing(new DateOnly(2026, 11, 29), UvaZeitraum.Quartal));
    }

    [TestMethod]
    [DataRow("2026-Q4")]
    [DataRow("2026-Q1")]
    [DataRow("2026-01")]
    [DataRow("2025-12")]
    public void TryParse_ReadsItsOwnKennung(string kennung)
    {
        Assert.IsTrue(Voranmeldungszeitraum.TryParse(kennung, out var zeitraum));
        Assert.AreEqual(kennung, zeitraum.Kennung);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("2026-Q5")]
    [DataRow("2026-Q0")]
    [DataRow("2026-13")]
    [DataRow("2026-00")]
    [DataRow("2026-q4")]
    [DataRow("1999-Q1")]
    [DataRow("2026/Q4")]
    [DataRow("2026-Q4 ")]
    [DataRow("+026-01")]
    public void TryParse_RefusesEverythingElse(string? kennung)
    {
        Assert.IsFalse(Voranmeldungszeitraum.TryParse(kennung, out var zeitraum));
        Assert.IsNull(zeitraum);
    }

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
