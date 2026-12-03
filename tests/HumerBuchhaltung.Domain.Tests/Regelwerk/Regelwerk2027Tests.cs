using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>
/// The rule set of 2027: the values checked for the new year (all those of 2026, see <c>Regelwerk2027</c>), calculations to the
/// cent with fictitious figures, the due dates of the first periods of 2027 and of the fourth quarter of 2026, and the one
/// provisional point (the form U 30 for 2027 is not published yet).
/// </summary>
[TestClass]
public sealed class Regelwerk2027Tests
{
    private static readonly Jahresregelwerk R2026 = Regelwerke.ForJahr(2026);
    private static readonly Jahresregelwerk R2027 = Regelwerke.ForJahr(2027);

    [TestMethod]
    public void Regelwerk2027_KeepsEveryValueOf2026()
    {
        CollectionAssert.AreEqual(
            R2026.Steuerschluessel.Select(key => (key.Code, key.Kind, key.RatePercent, key.ErwerbsteuerProzent, key.NurFuerZeile)).ToArray(),
            R2027.Steuerschluessel.Select(key => (key.Code, key.Kind, key.RatePercent, key.ErwerbsteuerProzent, key.NurFuerZeile)).ToArray());
        CollectionAssert.AreEqual(
            R2026.Uva.Kennzahlen.Select(kennzahl => (kennzahl.Nummer, kennzahl.Role)).ToArray(),
            R2027.Uva.Kennzahlen.Select(kennzahl => (kennzahl.Nummer, kennzahl.Role)).ToArray());
        CollectionAssert.AreEqual(R2026.Gliederung.Zeilen.Select(zeile => zeile.Code).ToArray(), R2027.Gliederung.Zeilen.Select(zeile => zeile.Code).ToArray());
        CollectionAssert.AreEqual(R2026.NichtAnsetzbareKostenarten.Select(art => art.Code).ToArray(), R2027.NichtAnsetzbareKostenarten.Select(art => art.Code).ToArray());
        Assert.AreEqual((0.50m, 0.15m, 30_000), (R2027.Kilometergeld.RatePerKm, R2027.Kilometergeld.MitfahrerSurchargePerKm, R2027.Kilometergeld.MaxKmPerJahr));
        Assert.AreEqual(1_000m, R2027.GeringwertigeWirtschaftsgueter.Grenze);
        Assert.AreEqual(new GrundfreibetragRegel(15m, 33_000m), R2027.Grundfreibetrag);
        Assert.AreSame(Abschreibungsregeln.Standard, R2027.Abschreibung);
    }

    [TestMethod]
    public void CalculateUva_AWorkedQuarterOf2027_GivesEveryKennzahlToTheCent()
    {
        // Arrange: a fictitious first quarter 2027 of the PV-Firma.
        IReadOnlyList<UvaPosition> positionen =
        [
            new(Guid.NewGuid(), "RC", 245.76m, 0m),
            new(Guid.NewGuid(), "USt20", 1_234.57m, 246.91m),
            new(Guid.NewGuid(), "USt10", 80.00m, 8.00m),
            new(Guid.NewGuid(), "VSt20", 380.00m, 76.00m),
            new(Guid.NewGuid(), "VSt20", 59.85m, 11.97m, 40m),
            new(Guid.NewGuid(), "IGE20", 640.00m, 0m),
        ];

        // Act
        var uva = R2027.CalculateUva(positionen);

        // Assert
        Assert.AreEqual(1_560.33m, uva.Get("000").Amount, "245,76 + 1.234,57 + 80,00.");
        Assert.AreEqual(245.76m, uva.Get("021").Amount);
        Assert.AreEqual((1_234.57m, 246.91m), (uva.Get("022").Amount, uva.Get("022").Steuer!.Value));
        Assert.AreEqual((80.00m, 8.00m), (uva.Get("029").Amount, uva.Get("029").Steuer!.Value));
        Assert.AreEqual((640.00m, 128.00m), (uva.Get("072").Amount, uva.Get("072").Steuer!.Value));
        Assert.AreEqual(83.18m, uva.Get("060").Amount, "76,00 and 60 % of 11,97 = 7,18.");
        Assert.AreEqual(128.00m, uva.Get("065").Amount);
        Assert.AreEqual(171.73m, uva.Get("095").Amount, "246,91 + 8,00 + 128,00 − 83,18 − 128,00.");
        Assert.AreEqual("Zahllast 171,73 €", uva.Ergebnis.Display);
    }

    [TestMethod]
    public void Kilometergeld2027_ATripWithAPassenger_IsRoundedOnceToTheCent()
    {
        Assert.AreEqual(24.25m, R2027.Kilometergeld.CalculateFahrt(37.3m, 1), "37,3 km × 0,65 € = 24,245 € → 24,25 €.");
        Assert.AreEqual(18.65m, R2027.Kilometergeld.CalculateFahrt(37.3m, 0));
    }

    [TestMethod]
    public void Grundfreibetrag2027_IsFifteenPercentOfAProfitUpTo33000()
    {
        Assert.AreEqual(1_851.85m, R2027.Grundfreibetrag.Betrag(12_345.67m), "12.345,67 × 15 % = 1.851,8505 → 1.851,85 €.");
        Assert.AreEqual(4_950.00m, R2027.Grundfreibetrag.Betrag(50_000.00m));
        Assert.AreEqual(0m, R2027.Grundfreibetrag.Betrag(-1_200.00m));
    }

    [TestMethod]
    public void Vorlaeufig_Only2027_TheFormsU30AndL1AndTheGsvgIncomeLimit_AreProvisional()
    {
        var punkt = R2027.VorlaeufigFuer(RegelwerkBereich.Uva).Single();
        var gsvg = R2027.VorlaeufigFuer(RegelwerkBereich.Sozialversicherung).Single();
        var veranlagung = R2027.VorlaeufigFuer(RegelwerkBereich.Veranlagung).Single();

        Assert.HasCount(3, R2027.Vorlaeufig);
        Assert.Contains("6.613,20 €", gsvg.Text);
        Assert.Contains("L 1", veranlagung.Text);

        Assert.AreEqual(RegelwerkBereich.Uva, punkt.Bereich);
        Assert.StartsWith("Regelwerk 2027 vorläufig:", punkt.Text);
        Assert.Contains("U 30", punkt.Text);
        Assert.IsTrue(R2027.IstVorlaeufig);
        Assert.IsEmpty(R2027.VorlaeufigFuer(RegelwerkBereich.Fahrten));
        Assert.IsFalse(Regelwerke.ForJahr(2025).IstVorlaeufig);
        Assert.IsFalse(R2026.IstVorlaeufig, "Everything of 2026 is enacted and checked.");
    }

    [TestMethod]
    [DataRow(2026, UvaZeitraum.Quartal, 4, "2027-02-15")]
    [DataRow(2027, UvaZeitraum.Quartal, 1, "2027-05-18")] // 15.5. Saturday, 16.5. Sunday, 17.5. Pfingstmontag
    [DataRow(2027, UvaZeitraum.Quartal, 2, "2027-08-16")] // 15.8. Sunday and Mariä Himmelfahrt
    [DataRow(2027, UvaZeitraum.Quartal, 3, "2027-11-15")]
    [DataRow(2027, UvaZeitraum.Quartal, 4, "2028-02-15")]
    [DataRow(2027, UvaZeitraum.Monat, 1, "2027-03-15")]
    [DataRow(2027, UvaZeitraum.Monat, 3, "2027-05-18")]
    [DataRow(2027, UvaZeitraum.Monat, 6, "2027-08-16")]
    [DataRow(2027, UvaZeitraum.Monat, 11, "2028-01-17")] // 15.1.2028 is a Saturday
    [DataRow(2027, UvaZeitraum.Monat, 12, "2028-02-15")]
    public void Faelligkeit_OfThePeriodsDueIn2027_IsMovedPastWeekendsAndHolidays(int jahr, UvaZeitraum art, int nummer, string faellig)
    {
        Assert.AreEqual(DateOnly.Parse(faellig, System.Globalization.CultureInfo.InvariantCulture), Voranmeldungszeitraum.Create(jahr, art, nummer).Faelligkeit);
    }

    [TestMethod]
    public void Feiertage2027_TheMovableOnes_FollowEasterOn28March()
    {
        var feiertage = Feiertage.Of(2027).ToDictionary(entry => entry.Name, entry => entry.Tag);

        Assert.AreEqual(new DateOnly(2027, 3, 28), Feiertage.Ostersonntag(2027));
        Assert.AreEqual(new DateOnly(2027, 3, 29), feiertage["Ostermontag"]);
        Assert.AreEqual(new DateOnly(2027, 5, 6), feiertage["Christi Himmelfahrt"]);
        Assert.AreEqual(new DateOnly(2027, 5, 17), feiertage["Pfingstmontag"]);
        Assert.AreEqual(new DateOnly(2027, 5, 27), feiertage["Fronleichnam"]);
        Assert.IsTrue(Feiertage.IsFristfrei(new DateOnly(2027, 3, 26)), "Karfreitag ends no deadline.");
        Assert.AreEqual(new DateOnly(2028, 4, 16), Feiertage.Ostersonntag(2028));
    }
}
