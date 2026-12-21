using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class UvaVergleichTests
{
    private static readonly Confirmation ByTester = new(Guid.Parse("0193a5f0-0000-7000-8000-00000000c0de"), new DateTimeOffset(2026, 11, 10, 17, 0, 0, TimeSpan.Zero));

    private static UvaAuswertung Calculate(params UvaPosition[] positions) => Regelwerke.ForJahr(2026).CalculateUva(positions);

    private static UvaPosition Position(string schluessel, decimal netto, decimal steuer, decimal privat = 0m) => new(Guid.NewGuid(), schluessel, netto, steuer, privat);

    private static UvaMeldung Report(UvaAuswertung auswertung) =>
        UvaMeldung.Create(Guid.NewGuid(), Guid.NewGuid(), 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10), UvaVergleich.Snapshot(auswertung), auswertung.Ergebnis.SignedAmount, "Regelwerk 2026", ByTester);

    [TestMethod]
    public void Snapshot_KeepsEveryKennzahlOfTheForm_WithTheTaxColumnAndTheSignedResult()
    {
        var auswertung = Calculate(Position("USt20", 150.00m, 30.00m), Position("VSt20", 380.00m, 76.00m));

        var snapshot = UvaVergleich.Snapshot(auswertung).Select(wert => wert.ToString()).ToArray();

        CollectionAssert.AreEqual(
            new[] { "000: 150.00", "001: 0.00", "021: 0.00", "022: 150.00 (Steuer 30.00)", "029: 0.00 (Steuer 0.00)", "070: 0.00", "072: 0.00 (Steuer 0.00)", "060: 76.00", "065: 0.00", "067: 0.00", "090: 0.00", "095: -46.00" },
            snapshot);
    }

    [TestMethod]
    public void Compare_SameData_FindsNothing()
    {
        var positions = new[] { Position("RC", 245.76m, 0m), Position("VSt20", 59.85m, 11.97m, 40m) };

        Assert.IsEmpty(UvaVergleich.Compare(Report(Calculate(positions)), Calculate(positions)));
    }

    [TestMethod]
    public void Compare_LateVorsteuer_ShowsTheDifferenceIn060And095Only()
    {
        var reported = Report(Calculate(Position("RC", 245.76m, 0m), Position("VSt20", 380.00m, 76.00m)));
        var today = Calculate(Position("RC", 245.76m, 0m), Position("VSt20", 380.00m, 76.00m), Position("VSt20", 50.00m, 10.00m));

        var abweichungen = UvaVergleich.Compare(reported, today);

        CollectionAssert.AreEqual(new[] { "060", "095" }, abweichungen.Select(entry => entry.Kennzahl).ToArray());
        Assert.AreEqual(10.00m, abweichungen[0].Differenz);
        Assert.IsNull(abweichungen[0].SteuerDifferenz);
        Assert.AreEqual(-76.00m, abweichungen[1].Gemeldet);
        Assert.AreEqual(-86.00m, abweichungen[1].Heute);
        Assert.AreEqual(-10.00m, abweichungen[1].Differenz);
    }

    [TestMethod]
    public void Compare_ChangeInTheTaxColumnOnly_IsADifference()
    {
        var reported = Report(Calculate(Position("USt20", 150.00m, 30.00m)));
        var today = Calculate(Position("USt20", 150.00m, 30.01m));

        var abweichung = UvaVergleich.Compare(reported, today)[0];

        Assert.AreEqual("022", abweichung.Kennzahl);
        Assert.AreEqual(0m, abweichung.Differenz);
        Assert.AreEqual(0.01m, abweichung.SteuerDifferenz);
    }

    [TestMethod]
    public void Compare_KennzahlOnlyTheReportHas_CountsAsZeroToday()
    {
        var reported = UvaMeldung.Create(
            Guid.NewGuid(), Guid.NewGuid(), 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 10),
            [new("000", 0m), new("099", 12.00m), new("095", 0m)], 0m, "Regelwerk 2026", ByTester);

        var abweichung = UvaVergleich.Compare(reported, Calculate()).Single();

        Assert.AreEqual("099", abweichung.Kennzahl);
        Assert.AreEqual(-12.00m, abweichung.Differenz);
    }

    [TestMethod]
    public void Vergleichen_GivesEveryKennzahl_ReportedByTheBooksAndTheDifference_AndTheSignedResult()
    {
        var reported = Report(Calculate(Position("USt20", 150.00m, 30.00m), Position("VSt20", 380.00m, 76.00m)));
        var today = Calculate(Position("USt20", 150.00m, 30.00m), Position("VSt20", 430.00m, 86.00m));

        var vergleich = UvaVergleich.Vergleichen(reported, today);

        Assert.HasCount(12, vergleich.Kennzahlen, "Every Kennzahl of the form, also those without a difference.");
        var vorsteuer = vergleich.Kennzahlen.Single(entry => entry.Kennzahl == "060");
        Assert.AreEqual((76.00m, 86.00m, 10.00m), (vorsteuer.Gemeldet, vorsteuer.LautBuechern, vorsteuer.Differenz));
        var ust = vergleich.Kennzahlen.Single(entry => entry.Kennzahl == "022");
        Assert.AreEqual((30.00m, 30.00m, false), (ust.GemeldetSteuer, ust.LautBuechernSteuer, ust.HatUnterschied));
        Assert.AreEqual((-46.00m, -56.00m, -10.00m), (vergleich.Ergebnis.Gemeldet, vergleich.Ergebnis.LautBuechern, vergleich.Ergebnis.Differenz));
        Assert.IsTrue(vergleich.HatUnterschied);
    }

    [TestMethod]
    public void Vergleichen_SameData_HasNoDifference()
    {
        var positions = new[] { Position("RC", 245.76m, 0m), Position("VSt20", 59.85m, 11.97m, 40m) };

        var vergleich = UvaVergleich.Vergleichen(Report(Calculate(positions)), Calculate(positions));

        Assert.IsFalse(vergleich.HatUnterschied);
        Assert.IsTrue(vergleich.Kennzahlen.All(entry => entry.Differenz == 0m));
    }

    [TestMethod]
    public void Summe_AddsUpThePeriods_KennzahlByKennzahl_AndTheResults()
    {
        var q2 = UvaVergleich.Vergleichen(Report(Calculate(Position("VSt20", 100.00m, 20.00m))), Calculate(Position("VSt20", 150.00m, 30.00m)));
        var q3 = UvaVergleich.Vergleichen(Report(Calculate(Position("USt20", 150.00m, 30.00m))), Calculate(Position("USt20", 140.00m, 28.00m)));

        var jahr = UvaVergleich.Summe([q2, q3]);

        var vorsteuer = jahr.Kennzahlen.Single(entry => entry.Kennzahl == "060");
        Assert.AreEqual((20.00m, 30.00m, 10.00m), (vorsteuer.Gemeldet, vorsteuer.LautBuechern, vorsteuer.Differenz));
        var ust = jahr.Kennzahlen.Single(entry => entry.Kennzahl == "022");
        Assert.AreEqual((150.00m, 140.00m, 30.00m, 28.00m), (ust.Gemeldet, ust.LautBuechern, ust.GemeldetSteuer, ust.LautBuechernSteuer));
        Assert.AreEqual((10.00m, -2.00m, -12.00m), (jahr.Ergebnis.Gemeldet, jahr.Ergebnis.LautBuechern, jahr.Ergebnis.Differenz), "-20 + 30 reported, -30 + 28 by the books.");
        Assert.HasCount(12, jahr.Kennzahlen);
    }

    [TestMethod]
    public void Summe_OfNothing_IsZero()
    {
        var jahr = UvaVergleich.Summe([]);

        Assert.IsEmpty(jahr.Kennzahlen);
        Assert.IsFalse(jahr.HatUnterschied);
    }

    [TestMethod]
    public void ArtAndZeitraum_TranslateBetweenReportAndPeriod()
    {
        var quartal = Voranmeldungszeitraum.Create(2026, UvaZeitraum.Quartal, 3);
        var report = Report(Calculate());

        Assert.AreEqual(MeldezeitraumArt.Quartal, UvaVergleich.ArtOf(quartal));
        Assert.AreEqual(MeldezeitraumArt.Monat, UvaVergleich.ArtOf(Voranmeldungszeitraum.Create(2026, UvaZeitraum.Monat, 7)));
        Assert.AreEqual(quartal, UvaVergleich.ZeitraumOf(report));
    }
}
