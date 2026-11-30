using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Regelwerk;
using static HumerBuchhaltung.Domain.Tests.Auswertung.Musterjahr;

namespace HumerBuchhaltung.Domain.Tests.Auswertung;

/// <summary>How the result is divided: by the key of the year, by days when it changes, always adding up to the cent.</summary>
[TestClass]
public sealed class GewinnverteilungTests
{
    private static readonly Guid Clara = Id("f3");
    private static readonly GrundfreibetragRegel Regel = new(15m, 33_000m);

    [TestMethod]
    [DataRow("1234.57", "617.29", "617.28")]
    [DataRow("-1234.57", "-617.29", "-617.28")]
    [DataRow("1234.56", "617.28", "617.28")]
    [DataRow("0.01", "0.01", "0.00")]
    [DataRow("-0.01", "-0.01", "0.00")]
    [DataRow("0", "0", "0")]
    public void HalfAndHalf_TheOddCentGoesToTheFirstNamed_AndTheSharesAddUp(string ergebnis, string erste, string zweite)
    {
        var result = decimal.Parse(ergebnis, System.Globalization.CultureInfo.InvariantCulture);

        var verteilung = Gewinnverteilung.Berechnen(2026, result, Beteiligungen);

        CollectionAssert.AreEqual(
            new[] { decimal.Parse(erste, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(zweite, System.Globalization.CultureInfo.InvariantCulture) },
            verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
        Assert.AreEqual(result, verteilung.Anteile.Sum(anteil => anteil.Betrag));
    }

    [TestMethod]
    public void Thirds_TheCentGoesToTheLargestRemainder()
    {
        BeteiligungsAnteil[] dritteln = [new(Anna, D(2020, 1, 1), 33.3333m), new(Bernd, D(2020, 1, 1), 33.3333m), new(Clara, D(2020, 1, 1), 33.3334m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 100.00m, dritteln);

        CollectionAssert.AreEqual(new[] { 33.33m, 33.33m, 33.34m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
    }

    [TestMethod]
    public void ChangeDuringTheYear_IsAppliedByDays()
    {
        // 50 : 50 until 30 June (181 days), then 75 : 25 (184 days) – fictitious.
        BeteiligungsAnteil[] wechsel = [.. Beteiligungen, new(Anna, D(2026, 7, 1), 75m), new(Bernd, D(2026, 7, 1), 25m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 3_650.00m, wechsel);

        Assert.IsTrue(verteilung.Unterjaehrig);
        CollectionAssert.AreEqual(
            new[] { (D(2026, 1, 1), D(2026, 6, 30), 181), (D(2026, 7, 1), D(2026, 12, 31), 184) },
            verteilung.Abschnitte.Select(abschnitt => (abschnitt.Von, abschnitt.Bis, abschnitt.Tage)).ToArray());

        // Anna: 3.650 × (181 × 50 % + 184 × 75 %) / 365 = 905,00 + 1.380,00 = 2.285,00
        CollectionAssert.AreEqual(new[] { 2_285.00m, 1_365.00m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
    }

    [TestMethod]
    public void ChangeDuringTheYear_WithCents_StillAddsUpToTheResult()
    {
        BeteiligungsAnteil[] wechsel = [.. Beteiligungen, new(Anna, D(2026, 3, 17), 60m), new(Bernd, D(2026, 3, 17), 40m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 1_553.31m, wechsel);

        // 75 days 50 : 50, then 290 days 60 : 40. Anna exactly 1.553,31 × (75 × 50 + 290 × 60) / 36.500 = 900,0687…,
        // Bernd 1.553,31 × (75 × 50 + 290 × 40) / 36.500 = 653,2413…; cut: 900,06 + 653,24, one cent short, Anna's remainder is larger.
        CollectionAssert.AreEqual(new[] { 900.07m, 653.24m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
    }

    [TestMethod]
    public void NewPartnerDuringTheYear_IsNamedFromTheDayTheKeyNamesHer()
    {
        BeteiligungsAnteil[] neu = [.. Beteiligungen, new(Anna, D(2026, 10, 1), 40m), new(Bernd, D(2026, 10, 1), 40m), new(Clara, D(2026, 10, 1), 20m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 3_650.00m, neu);

        // Clara: 3.650 × 92 × 20 % / 365 = 184,00
        CollectionAssert.AreEqual(new[] { Anna, Bernd, Clara }, verteilung.Anteile.Select(anteil => anteil.PersonId).ToArray());
        CollectionAssert.AreEqual(new[] { 1_733.00m, 1_733.00m, 184.00m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
    }

    [TestMethod]
    public void BusinessStartingDuringTheYear_DividesByTheDaysFromItsStart()
    {
        BeteiligungsAnteil[] ab = [new(Anna, D(2026, 12, 1), 100m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 500.00m, ab, Regel);

        Assert.AreEqual(31, verteilung.TageVerteilt);
        Assert.AreEqual(365, verteilung.TageImJahr);
        CollectionAssert.AreEqual(new[] { new Gewinnanteil(Anna, 500.00m, 75.00m) }, verteilung.Anteile.ToArray());
    }

    [TestMethod]
    public void KeysOfOtherYears_DoNotCount_AndAKeyNotAddingUpIsRefused()
    {
        BeteiligungsAnteil[] spaeter = [.. Beteiligungen, new(Anna, D(2027, 1, 1), 100m)];
        BeteiligungsAnteil[] kaputt = [new(Anna, D(2026, 1, 1), 50m), new(Bernd, D(2026, 1, 1), 40m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 10.00m, spaeter);

        Assert.HasCount(1, verteilung.Abschnitte);
        CollectionAssert.AreEqual(new[] { 5.00m, 5.00m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
        Assert.ThrowsExactly<ArgumentException>(() => Gewinnverteilung.Berechnen(2026, 10.00m, kaputt));
    }

    [TestMethod]
    public void Grundfreibetrag_BelowTheCap_IsFifteenPercentOfTheProfit_DividedByTheShares()
    {
        // Arrange: a fictitious profit of 8.000 € at 50 : 50.
        // Act
        var verteilung = Gewinnverteilung.Berechnen(2026, 8_000.00m, Beteiligungen, Regel);

        // Assert: 15 % of 8.000 = 1.200 for the business, 600 each; after it 3.400 each.
        Assert.AreEqual(1_200.00m, verteilung.GrundfreibetragGesamt);
        CollectionAssert.AreEqual(new[] { 600.00m, 600.00m }, verteilung.Anteile.Select(anteil => anteil.Grundfreibetrag).ToArray());
        CollectionAssert.AreEqual(new[] { 3_400.00m, 3_400.00m }, verteilung.Anteile.Select(anteil => anteil.NachGrundfreibetrag).ToArray());
    }

    [TestMethod]
    public void Grundfreibetrag_AboveTheCap_IsLimitedForTheWholeBusiness()
    {
        // Arrange: 50.000 € profit; the base of 33.000 € applies once for the partnership, not per partner.
        // Act
        var verteilung = Gewinnverteilung.Berechnen(2026, 50_000.00m, Beteiligungen, Regel);

        // Assert: 15 % of 33.000 = 4.950, 2.475 each – not 4.950 each.
        Assert.AreEqual(4_950.00m, verteilung.GrundfreibetragGesamt);
        CollectionAssert.AreEqual(new[] { 2_475.00m, 2_475.00m }, verteilung.Anteile.Select(anteil => anteil.Grundfreibetrag).ToArray());
    }

    [TestMethod]
    public void Grundfreibetrag_ForALoss_IsNothing()
    {
        var verteilung = Gewinnverteilung.Berechnen(2026, -1_250.00m, Beteiligungen, Regel);

        Assert.AreEqual(0m, verteilung.GrundfreibetragGesamt);
        Assert.IsTrue(verteilung.Anteile.All(anteil => anteil.Grundfreibetrag == 0m));
        CollectionAssert.AreEqual(new[] { -625.00m, -625.00m }, verteilung.Anteile.Select(anteil => anteil.NachGrundfreibetrag).ToArray());
    }

    [TestMethod]
    public void Grundfreibetrag_WithAShareChangeDuringTheYear_FollowsTheSharesOfTheProfit()
    {
        // Arrange: 50 : 50 until 30 June (181 days), then 75 : 25 (184 days); profit 36.500 € above the cap – fictitious.
        BeteiligungsAnteil[] wechsel = [.. Beteiligungen, new(Anna, D(2026, 7, 1), 75m), new(Bernd, D(2026, 7, 1), 25m)];

        // Act
        var verteilung = Gewinnverteilung.Berechnen(2026, 36_500.00m, wechsel, Regel);

        // Assert: Anna 36.500 × (181 × 50 + 184 × 75) / 36.500 = 22.850, Bernd 13.650. The 4.950 of the business go by these
        // shares: Anna 4.950 × 22.850 / 36.500 = 3.098,8356…, Bernd 1.851,164…; cut 3.098,83 + 1.851,16, the missing cent to Anna's larger remainder (0,0056 against 0,0044).
        CollectionAssert.AreEqual(new[] { 22_850.00m, 13_650.00m }, verteilung.Anteile.Select(anteil => anteil.Betrag).ToArray());
        CollectionAssert.AreEqual(new[] { 3_098.84m, 1_851.16m }, verteilung.Anteile.Select(anteil => anteil.Grundfreibetrag).ToArray());
        Assert.AreEqual(4_950.00m, verteilung.Anteile.Sum(anteil => anteil.Grundfreibetrag));
    }

    [TestMethod]
    public void Grundfreibetrag_InThirds_AddsUpToTheBusinessToTheCent()
    {
        BeteiligungsAnteil[] dritteln = [new(Anna, D(2020, 1, 1), 33.3333m), new(Bernd, D(2020, 1, 1), 33.3333m), new(Clara, D(2020, 1, 1), 33.3334m)];

        var verteilung = Gewinnverteilung.Berechnen(2026, 10_000.01m, dritteln, Regel);

        Assert.AreEqual(1_500.00m, verteilung.GrundfreibetragGesamt);
        Assert.AreEqual(1_500.00m, verteilung.Anteile.Sum(anteil => anteil.Grundfreibetrag));
    }

    [TestMethod]
    public void Grundfreibetrag_WithoutRule_IsNotGiven()
    {
        var verteilung = Gewinnverteilung.Berechnen(2026, 1_000m, Beteiligungen);

        Assert.IsNull(verteilung.Grundfreibetrag);
        Assert.IsTrue(verteilung.Anteile.All(anteil => anteil.Grundfreibetrag == 0m));
    }
}
