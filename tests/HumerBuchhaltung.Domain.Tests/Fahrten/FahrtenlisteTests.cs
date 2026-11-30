using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Tests.Fahrten;

/// <summary>The Kilometergeld of a year from its trips. Fictitious trips, built like a real year of the PV business.</summary>
[TestClass]
public sealed class FahrtenlisteTests
{
    private static readonly Kilometergeld Saetze2026 = Regelwerke.ForJahr(2026).Kilometergeld;

    private static FahrtPosten Trip(int monat, int tag, decimal km, int mitfahrer = 0) => new(Guid.CreateVersion7(), new DateOnly(2026, monat, tag), km, mitfahrer);

    /// <summary>
    /// Two dozen trips on two routes: 20 to the meadow (8,4 km each way, 16,8 km there and back), 4 to
    /// the electrician (21,7 km, 43,4 km there and back); six trips with a passenger, one with two.
    /// </summary>
    private static List<FahrtPosten> EinJahrWieBeiDerFamilie()
    {
        var fahrten = new List<FahrtPosten>();
        for (var index = 0; index < 20; index++)
        {
            var mitfahrer = index switch
            {
                < 15 => 0,
                < 19 => 1,
                _ => 2,
            };
            fahrten.Add(Trip((index % 11) + 1, (index % 27) + 1, 16.8m, mitfahrer));
        }

        fahrten.Add(Trip(6, 9, 43.4m));
        fahrten.Add(Trip(8, 11, 43.4m, 1));
        fahrten.Add(Trip(9, 2, 43.4m));
        fahrten.Add(Trip(11, 6, 43.4m));
        return fahrten;
    }

    [TestMethod]
    public void Year_LikeTheFamilys_AddsUpToTheCent()
    {
        var auswertung = Fahrtenliste.Auswerten(2026, Saetze2026, EinJahrWieBeiDerFamilie());

        // Meadow: 15 × 8,40 + 4 × 10,92 + 1 × 13,44 = 183,12; electrician: 3 × 21,70 + 1 × 28,21 = 93,31.
        Assert.AreEqual(24, auswertung.Summe.Anzahl);
        Assert.AreEqual(509.6m, auswertung.Summe.KmGefahren);
        Assert.AreEqual(509.6m, auswertung.Summe.KmAngesetzt);
        Assert.AreEqual(0m, auswertung.Summe.KmUeberGrenze);
        Assert.AreEqual(276.43m, auswertung.Summe.Betrag);

        // Passengers: 4 × 2,52 + 1 × 5,04 + 1 × 6,51.
        Assert.AreEqual(21.63m, auswertung.Summe.MitfahrerZuschlag);
        Assert.AreEqual(auswertung.Summe.Betrag, auswertung.Fahrten.Sum(fahrt => fahrt.Betrag));
    }

    [TestMethod]
    public void EachTrip_IsRoundedOnce_AndTheYearIsTheSumOfTheRoundedTrips()
    {
        // 12,3 km with one passenger: 12,3 × 0,65 = 7,995 → 8,00 per trip. Rounded only at the end it would be 15,99.
        var auswertung = Fahrtenliste.Auswerten(2026, Saetze2026, [Trip(3, 1, 12.3m, 1), Trip(3, 2, 12.3m, 1)]);

        CollectionAssert.AreEqual(new[] { 8.00m, 8.00m }, auswertung.Fahrten.Select(fahrt => fahrt.Betrag).ToArray());
        Assert.AreEqual(16.00m, auswertung.Summe.Betrag);

        // Without the passenger 12,3 × 0,50 = 6,15; the passenger adds 1,85 per trip.
        Assert.AreEqual(3.70m, auswertung.Summe.MitfahrerZuschlag);
    }

    [TestMethod]
    public void YearlyLimit_CountsTripsInTheOrderDriven_AndShowsWhatIsLeftOut()
    {
        var limit = new Kilometergeld(0.50m, 0.15m, maxKmPerJahr: 100);
        var spaeter = Trip(5, 1, 40m);
        var zuletzt = Trip(6, 1, 40m, 1);
        var frueh = Trip(1, 10, 40m);
        var amEnde = Trip(7, 1, 10m);

        // Given out of order: the earliest trips count first.
        var auswertung = Fahrtenliste.Auswerten(2026, limit, [zuletzt, amEnde, frueh, spaeter]);
        var byId = auswertung.Fahrten.ToDictionary(fahrt => fahrt.Id);

        Assert.AreEqual(40m, byId[frueh.Id].KmAngesetzt);
        Assert.AreEqual(40m, byId[spaeter.Id].KmAngesetzt);
        Assert.AreEqual(20m, byId[zuletzt.Id].KmAngesetzt, "The trip that crosses the limit counts up to it.");
        Assert.AreEqual(13.00m, byId[zuletzt.Id].Betrag, "20 km at 0,50 € plus 0,15 € for the passenger.");
        Assert.AreEqual(3.00m, byId[zuletzt.Id].MitfahrerZuschlag);
        Assert.AreEqual(0m, byId[amEnde.Id].KmAngesetzt);
        Assert.AreEqual(0m, byId[amEnde.Id].Betrag);
        Assert.AreEqual(130m, auswertung.Summe.KmGefahren);
        Assert.AreEqual(100m, auswertung.Summe.KmAngesetzt);
        Assert.AreEqual(30m, auswertung.Summe.KmUeberGrenze);
        Assert.AreEqual(53.00m, auswertung.Summe.Betrag);
    }

    [TestMethod]
    public void TripsOfTheSameDay_KeepTheOrderGiven_AtTheLimit()
    {
        var limit = new Kilometergeld(0.50m, 0.15m, maxKmPerJahr: 50);
        var erste = Trip(4, 1, 40m);
        var zweite = Trip(4, 1, 40m, 1);

        var auswertung = Fahrtenliste.Auswerten(2026, limit, [erste, zweite]);

        CollectionAssert.AreEqual(new[] { erste.Id, zweite.Id }, auswertung.Fahrten.Select(fahrt => fahrt.Id).ToArray());
        Assert.AreEqual(10m, auswertung.Fahrten[1].KmAngesetzt);
    }

    [TestMethod]
    public void EmptyYear_IsZero()
    {
        var auswertung = Fahrtenliste.Auswerten(2026, Saetze2026, []);

        Assert.AreEqual(FahrtenSumme.Leer, auswertung.Summe);
        Assert.AreSame(Saetze2026, auswertung.Saetze);
    }

    [TestMethod]
    public void TripOfAnotherYear_IsRefused()
    {
        var silvester = new FahrtPosten(Guid.CreateVersion7(), new DateOnly(2025, 12, 31), 16.8m, 0);

        Assert.ThrowsExactly<ArgumentException>(() => Fahrtenliste.Auswerten(2026, Saetze2026, [silvester]));
    }
}
