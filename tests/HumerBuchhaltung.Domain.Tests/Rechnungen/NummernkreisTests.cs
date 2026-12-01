using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

[TestClass]
public sealed class NummernkreisTests
{
    [TestMethod]
    [DataRow("{Jahr}-{Nummer}", 3, 2027, 1, "2027-001")]
    [DataRow("{Jahr}-{Nummer}", 3, 2027, 1234, "2027-1234")]
    [DataRow("{Jahr}{Nummer}", 2, 2027, 7, "202707")]
    [DataRow("RE {Jahr}/{Nummer}", 4, 2026, 42, "RE 2026/0042")]
    [DataRow("{Nummer}/{Jahr}", 1, 2026, 5, "5/2026")]
    public void Formatieren_WritesYearAndPaddedNumber(string muster, int stellen, int jahr, int laufend, string erwartet)
    {
        var kreis = new Nummernkreis(muster, stellen);

        Assert.AreEqual(erwartet, kreis.Formatieren(jahr, laufend));
        Assert.IsTrue(kreis.TryLesen(erwartet, out var gelesenesJahr, out var gelesen), "What the pattern writes, it reads back.");
        Assert.AreEqual((jahr, laufend), (gelesenesJahr, gelesen));
    }

    [TestMethod]
    public void Standard_IsYearDashThreeDigits()
    {
        Assert.AreEqual("2027-001", Nummernkreis.Standard.Formatieren(2027, 1));
    }

    [TestMethod]
    [DataRow("{Jahr}-{Nummer}", 3, "2027-0001")]
    [DataRow("{Jahr}-{Nummer}", 3, "R-2026/1")]
    [DataRow("{Jahr}-{Nummer}", 3, "2027-000")]
    [DataRow("{Jahr}-{Nummer}", 3, "1999-001")]
    [DataRow("{Jahr}{Nummer}", 2, "20271")]
    [DataRow("{Jahr}{Nummer}", 2, "")]
    public void TryLesen_ANumberInAnotherForm_IsNoRunningNumber(string muster, int stellen, string nummer)
    {
        var kreis = new Nummernkreis(muster, stellen);

        Assert.IsFalse(kreis.TryLesen(nummer, out _, out _));
    }

    [TestMethod]
    [DataRow("{Nummer}")]
    [DataRow("{Jahr}")]
    [DataRow("{Jahr}-{Nummer}-{Nummer}")]
    [DataRow("{Jahr}-{Monat}-{Nummer}")]
    [DataRow("{Jahr}0{Nummer}")]
    [DataRow("{Jahr}-{Nummer")]
    [DataRow("{Jahr}#{Nummer}")]
    public void Pruefen_APatternWithoutExactlyYearAndNumberOrWithDigits_IsRefused(string muster)
    {
        var errors = Nummernkreis.Pruefen("nummernmuster", muster, 3);

        Assert.AreEqual(new FieldError("nummernmuster", FieldErrorCode.InvalidValue), errors.Single());
        Assert.ThrowsExactly<ArgumentException>(() => new Nummernkreis(muster, 3));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(7)]
    public void Pruefen_DigitsOutsideOneToSix_AreRefused(int stellen)
    {
        Assert.AreEqual(new FieldError("mindeststellen", FieldErrorCode.OutOfRange), Nummernkreis.Pruefen("nummernmuster", "{Jahr}-{Nummer}", stellen).Single());
    }

    [TestMethod]
    public void Naechste_IsOneAboveTheHighest_WhateverLiesBetween()
    {
        Assert.AreEqual(1, Nummernkreis.Naechste([]));
        Assert.AreEqual(4, Nummernkreis.Naechste([1, 2, 3]));
        Assert.AreEqual(6, Nummernkreis.Naechste([1, 5, 2]), "A number taken over high up continues the range above it.");
    }
}
