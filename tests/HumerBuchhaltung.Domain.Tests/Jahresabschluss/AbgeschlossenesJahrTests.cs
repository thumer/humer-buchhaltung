using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Jahresabschluss;

[TestClass]
public sealed class AbgeschlossenesJahrTests
{
    private static readonly Confirmation Person = new(Guid.Parse("0193a5f0-0000-7000-8000-00000000abcd"), new DateTimeOffset(2027, 3, 2, 10, 0, 0, TimeSpan.Zero));

    [TestMethod]
    public void Create_FromFirstJanuaryOfTheNextYear_RecordsWhoAndWhen()
    {
        var jahr = AbgeschlossenesJahr.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 2026, "  Erklärungen abgegeben ", 12, Person, new DateOnly(2027, 1, 1));

        Assert.AreEqual((2026, Person.UserId, Person.At, "Erklärungen abgegeben", 12), (jahr.Jahr, jahr.AbgeschlossenVon, jahr.AbgeschlossenAm, jahr.Notiz, jahr.Festgeschrieben));
        Assert.AreEqual("Jahresabschluss 2026", jahr.DisplayLabel);
    }

    [TestMethod]
    public void Create_OnTheLastDayOfTheYear_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => AbgeschlossenesJahr.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 2026, null, 0, Person, new DateOnly(2026, 12, 31)));
    }

    [TestMethod]
    public void Create_WithoutAPerson_IsRefused()
    {
        Assert.ThrowsExactly<ArgumentException>(() => AbgeschlossenesJahr.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), 2026, null, 0, new Confirmation(Guid.Empty, Person.At), new DateOnly(2027, 2, 1)));
    }

    [TestMethod]
    public void Validate_ANoteTooLong_OrAYearOutOfRange_IsAnError()
    {
        CollectionAssert.AreEqual(
            new[] { new FieldError("jahr", FieldErrorCode.InvalidYear), new FieldError("notiz", FieldErrorCode.TooLong, Limits.Note) },
            AbgeschlossenesJahr.Validate(1999, new string('x', Limits.Note + 1)).ToArray());
    }

    [TestMethod]
    public void AufbewahrenBis_IsTheEndOfTheSeventhYearAfter()
    {
        Assert.AreEqual(new DateOnly(2033, 12, 31), AbgeschlossenesJahr.AufbewahrenBis(2026));
        Assert.AreEqual(new DateOnly(2027, 1, 1), AbgeschlossenesJahr.FruehestensAm(2026));
    }

    [TestMethod]
    public void EaJahrVon_TheAssignedYearWins_ElseThePayment_UnpaidIsNone()
    {
        Assert.AreEqual(2026, AbgeschlossenesJahr.EaJahrVon(2026, new DateOnly(2027, 1, 5)));
        Assert.AreEqual(2027, AbgeschlossenesJahr.EaJahrVon(null, new DateOnly(2027, 1, 5)));
        Assert.IsNull(AbgeschlossenesJahr.EaJahrVon(null, null));
    }

    [TestMethod]
    public void FestgeschriebenMit_IsTheLaterOfTheYearsItCountsIn()
    {
        // Paid and reported in the year.
        Assert.AreEqual(2026, AbgeschlossenesJahr.FestgeschriebenMit(2026, 2026));

        // Without UVA (no Kennzahl, no UVA for the Mandant): the Einnahmen-Ausgaben-Rechnung decides.
        Assert.AreEqual(2026, AbgeschlossenesJahr.FestgeschriebenMit(2026, null));

        // A January payment assigned to the old year, its Umsatzsteuer in the new one: closed with the new year.
        Assert.AreEqual(2027, AbgeschlossenesJahr.FestgeschriebenMit(2026, 2027));

        // Reported in December, assigned to the next year in the Einnahmen-Ausgaben-Rechnung: closed with the next year.
        Assert.AreEqual(2027, AbgeschlossenesJahr.FestgeschriebenMit(2027, 2026));

        // Unpaid, though reported (Sollbesteuerung): it stays open.
        Assert.IsNull(AbgeschlossenesJahr.FestgeschriebenMit(null, 2026));
    }

    [TestMethod]
    public void Jahre_AreTheDistinctYearsInOrder()
    {
        CollectionAssert.AreEqual(new[] { 2026, 2027 }, AbgeschlossenesJahr.Jahre(2027, 2026).ToArray());
        CollectionAssert.AreEqual(new[] { 2026 }, AbgeschlossenesJahr.Jahre(2026, 2026).ToArray());
        Assert.IsEmpty(AbgeschlossenesJahr.Jahre(null, null));
    }

    [TestMethod]
    public void ErstesBetroffenes_IsTheFirstClosedYearADatedEntryCovers()
    {
        int[] abgeschlossen = [2025, 2026];

        // Open-ended since 2012: it covers both closed years.
        Assert.AreEqual(2025, AbgeschlossenesJahr.ErstesBetroffenes(new DateOnly(2012, 4, 1), null, abgeschlossen));

        // From the middle of 2026 on: 2026.
        Assert.AreEqual(2026, AbgeschlossenesJahr.ErstesBetroffenes(new DateOnly(2026, 7, 1), null, abgeschlossen));

        // Superseded on 1 January 2025: none of them.
        Assert.IsNull(AbgeschlossenesJahr.ErstesBetroffenes(new DateOnly(2012, 4, 1), new DateOnly(2025, 1, 1), abgeschlossen));

        // From the open year on: none.
        Assert.IsNull(AbgeschlossenesJahr.ErstesBetroffenes(new DateOnly(2027, 1, 1), null, abgeschlossen));
    }

    [TestMethod]
    public void IstVorbei_FromFirstJanuary()
    {
        Assert.IsFalse(AbgeschlossenesJahr.IstVorbei(2026, new DateOnly(2026, 12, 31)));
        Assert.IsTrue(AbgeschlossenesJahr.IstVorbei(2026, new DateOnly(2027, 1, 1)));
    }
}
