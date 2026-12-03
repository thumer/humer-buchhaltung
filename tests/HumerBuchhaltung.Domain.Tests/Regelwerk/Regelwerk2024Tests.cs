using System.Globalization;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>
/// The rule set of 2024 (see <c>Regelwerk2024</c>): the values checked at the source, calculations to the cent with fictitious
/// figures, the due dates of the periods of 2024, and what is deliberately not modelled (the Kleinunternehmerregelung and the
/// GSVG limits of 2024).
/// </summary>
[TestClass]
public sealed class Regelwerk2024Tests
{
    private static readonly Jahresregelwerk R2024 = Regelwerke.ForJahr(2024);

    [TestMethod]
    public void Regelwerk2024_HasTheValuesOf2024()
    {
        Assert.AreEqual((0.42m, 0.05m, 30_000), (R2024.Kilometergeld.RatePerKm, R2024.Kilometergeld.MitfahrerSurchargePerKm, R2024.Kilometergeld.MaxKmPerJahr), "§ 10 RGV 1955 until 31.12.2024.");
        Assert.AreEqual(1_000m, R2024.GeringwertigeWirtschaftsgueter.Grenze);
        Assert.AreEqual(new GrundfreibetragRegel(15m, 33_000m), R2024.Grundfreibetrag);
        Assert.AreSame(Abschreibungsregeln.Standard, R2024.Abschreibung);
        Assert.AreEqual((400m, 10_000m), (R2024.Rechnungen.Kleinbetragsgrenze, R2024.Rechnungen.EmpfaengerUidAb));
        CollectionAssert.AreEqual(
            new[] { "USt20", "USt10", "USt0", "RC", "KU", "EVohneUSt", "EVUSt20", "VSt20", "VSt10", "VSt0", "IGE20" },
            R2024.Steuerschluessel.Select(key => key.Code).ToArray());
    }

    [TestMethod]
    public void Regelwerk2024_KleinunternehmerAndGsvgLimits_AreNotModelled()
    {
        Assert.IsNull(R2024.Rechnungen.Kleinunternehmer, "35.000 € net with a tolerance once in five years does not fit the rule of 2025.");
        Assert.IsNull(R2024.GsvgAusnahme);
        Assert.IsFalse(R2024.IstVorlaeufig, "Every modelled value of 2024 is enacted and checked.");
    }

    [TestMethod]
    public void UvaFormular2024_ListsTheKennzahlenOfTheU30_2024_With015()
    {
        CollectionAssert.AreEqual(
            new[] { "000", "001", "021", "015", "022", "029", "070", "072", "060", "065", "067", "090", "095" },
            R2024.Uva.Kennzahlen.Select(kennzahl => kennzahl.Nummer).ToArray());
        Assert.IsFalse(Regelwerke.ForJahr(2025).Uva.Kennzahlen.Any(kennzahl => kennzahl.Nummer == "015"), "Only 2024 has 015.");
    }

    [TestMethod]
    public void CalculateUva_AQuarterOf2024WithPhotovoltaikmodule_Puts0PercentInto000And015()
    {
        // Arrange: a fictitious first quarter 2024 of the PV-Firma with modules sold at 0 %.
        IReadOnlyList<UvaPosition> positionen =
        [
            new(Guid.NewGuid(), "USt0", 5_400.00m, 0m),
            new(Guid.NewGuid(), "USt20", 1_234.57m, 246.91m),
            new(Guid.NewGuid(), "RC", 245.76m, 0m),
            new(Guid.NewGuid(), "VSt20", 2_000.00m, 400.00m),
        ];

        // Act
        var uva = R2024.CalculateUva(positionen);

        // Assert
        Assert.AreEqual(6_880.33m, uva.Get("000").Amount, "5.400,00 + 1.234,57 + 245,76.");
        Assert.AreEqual(5_400.00m, uva.Get("015").Amount);
        Assert.AreEqual(245.76m, uva.Get("021").Amount);
        Assert.AreEqual((1_234.57m, 246.91m), (uva.Get("022").Amount, uva.Get("022").Steuer!.Value));
        Assert.AreEqual(400.00m, uva.Get("060").Amount);
        Assert.AreEqual(-153.09m, uva.Get("095").Amount, "246,91 − 400,00.");
        Assert.AreEqual(new UvaErgebnis(UvaErgebnisArt.Guthaben, 153.09m), uva.Ergebnis);
    }

    [TestMethod]
    public void Kilometergeld2024_ATripWithAPassenger_IsRoundedOnceToTheCent()
    {
        Assert.AreEqual(17.53m, R2024.Kilometergeld.CalculateFahrt(37.3m, 1), "37,3 km × 0,47 € = 17,531 € → 17,53 €.");
        Assert.AreEqual(15.67m, R2024.Kilometergeld.CalculateFahrt(37.3m, 0), "37,3 km × 0,42 € = 15,666 € → 15,67 €.");
    }

    [TestMethod]
    public void Grundfreibetrag2024_IsFifteenPercentOfAProfitUpTo33000()
    {
        Assert.AreEqual(1_851.85m, R2024.Grundfreibetrag.Betrag(12_345.67m), "12.345,67 × 15 % = 1.851,8505 → 1.851,85 €.");
        Assert.AreEqual(4_950.00m, R2024.Grundfreibetrag.Betrag(50_000.00m));
    }

    [TestMethod]
    [DataRow(2023, UvaZeitraum.Quartal, 4, "2024-02-15")]
    [DataRow(2024, UvaZeitraum.Quartal, 1, "2024-05-15")]
    [DataRow(2024, UvaZeitraum.Quartal, 2, "2024-08-16")] // 15.8. Mariä Himmelfahrt
    [DataRow(2024, UvaZeitraum.Quartal, 3, "2024-11-15")]
    [DataRow(2024, UvaZeitraum.Quartal, 4, "2025-02-17")] // 15.2.2025 is a Saturday
    [DataRow(2024, UvaZeitraum.Monat, 4, "2024-06-17")] // 15.6. Saturday
    [DataRow(2024, UvaZeitraum.Monat, 7, "2024-09-16")] // 15.9. Sunday
    [DataRow(2024, UvaZeitraum.Monat, 12, "2025-02-17")]
    public void Faelligkeit_OfThePeriodsOf2024_IsMovedPastWeekendsAndHolidays(int jahr, UvaZeitraum art, int nummer, string faellig)
    {
        Assert.AreEqual(DateOnly.Parse(faellig, CultureInfo.InvariantCulture), Voranmeldungszeitraum.Create(jahr, art, nummer).Faelligkeit);
    }
}
