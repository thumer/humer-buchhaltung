using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class RegelwerkeTests
{
    [TestMethod]
    public void Jahre_Contain2024To2027_WithoutGaps_AndTheNextMissingYearIsTheOneAfterTheLast()
    {
        CollectionAssert.AreEqual(new[] { 2024, 2025, 2026, 2027 }, Regelwerke.Jahre.ToArray());
        Assert.AreEqual(2028, Regelwerke.ErstesJahrOhne);
    }

    [TestMethod]
    [DataRow(2024)]
    [DataRow(2025)]
    [DataRow(2026)]
    [DataRow(2027)]
    public void ForJahr_ReturnsTheRuleSetOfThatYear(int jahr)
    {
        var regelwerk = Regelwerke.ForJahr(jahr);

        Assert.AreEqual(jahr, regelwerk.Jahr);
        Assert.IsTrue(Regelwerke.Exists(jahr));
    }

    [TestMethod]
    [DataRow(2023)]
    [DataRow(0)]
    public void ForJahr_FailsClearlyForAYearWithoutRuleSet(int jahr)
    {
        // 0 stands for the first year after the last rule set, whichever that is when the test runs.
        jahr = jahr == 0 ? Regelwerke.ErstesJahrOhne : jahr;
        var exception = Assert.ThrowsExactly<RegelwerkNotFoundException>(() => Regelwerke.ForJahr(jahr));

        Assert.AreEqual(jahr, exception.Jahr);
        Assert.Contains(jahr.ToString(System.Globalization.CultureInfo.InvariantCulture), exception.Message);
        Assert.IsFalse(Regelwerke.Exists(jahr));
    }

    [TestMethod]
    public void ForJahr_ReturnsTheSameImmutableInstance()
    {
        Assert.AreSame(Regelwerke.ForJahr(2026), Regelwerke.ForJahr(2026));
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    [DataRow(2027)]
    public void UvaFormular_ListsTheKennzahlenInTheOrderOfTheForm(int jahr)
    {
        var nummern = Regelwerke.ForJahr(jahr).Uva.Kennzahlen.Select(kennzahl => kennzahl.Nummer).ToArray();

        CollectionAssert.AreEqual(new[] { "000", "001", "021", "022", "029", "070", "072", "060", "065", "067", "090", "095" }, nummern);
    }

    [TestMethod]
    [DataRow(2025, "000", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2025, "001", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2025, "021", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2025, "022", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2025, "029", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2025, "060", UvaKennzahlRole.Vorsteuer)]
    [DataRow(2025, "095", UvaKennzahlRole.Ergebnis)]
    [DataRow(2026, "000", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2026, "021", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2026, "022", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2026, "029", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2026, "060", UvaKennzahlRole.Vorsteuer)]
    [DataRow(2026, "095", UvaKennzahlRole.Ergebnis)]
    [DataRow(2027, "000", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2027, "001", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2027, "021", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2027, "022", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2027, "029", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2027, "070", UvaKennzahlRole.Bemessungsgrundlage)]
    [DataRow(2027, "072", UvaKennzahlRole.BemessungsgrundlageMitSteuer)]
    [DataRow(2027, "060", UvaKennzahlRole.Vorsteuer)]
    [DataRow(2027, "065", UvaKennzahlRole.Vorsteuer)]
    [DataRow(2027, "095", UvaKennzahlRole.Ergebnis)]
    public void UvaKennzahl_HasItsRoleAndGermanWording(int jahr, string nummer, UvaKennzahlRole role)
    {
        var kennzahl = Regelwerke.ForJahr(jahr).Uva.Get(nummer);

        Assert.AreEqual(role, kennzahl.Role);
        Assert.IsFalse(string.IsNullOrWhiteSpace(kennzahl.Label));
        Assert.IsTrue(kennzahl.Explanation.EndsWith('.'), kennzahl.Explanation);
    }

    [TestMethod]
    public void UvaFormular_Get_FailsForAnUnknownKennzahl()
    {
        Assert.ThrowsExactly<KeyNotFoundException>(() => Regelwerke.ForJahr(2026).Uva.Get("073"));
    }

    [TestMethod]
    public void Constructor_RejectsTheSameSteuerschluesselTwice()
    {
        var key = Key("X", KategorieKind.Einnahme, 20m, new UvaZuordnung("000", UvaQuelle.Net));

        Assert.ThrowsExactly<ArgumentException>(() => Build([key, key]));
    }

    [TestMethod]
    public void Constructor_RejectsAKennzahlTheFormDoesNotHave()
    {
        var key = Key("X", KategorieKind.Einnahme, 20m, new UvaZuordnung("099", UvaQuelle.Net));

        var exception = Assert.ThrowsExactly<ArgumentException>(() => Build([key]));

        Assert.Contains("099", exception.Message);
    }

    [TestMethod]
    public void Constructor_RejectsVorsteuerInABemessungsgrundlage()
    {
        var key = Key("X", KategorieKind.Ausgabe, 20m, new UvaZuordnung("000", UvaQuelle.AbziehbareVorsteuer));

        Assert.ThrowsExactly<ArgumentException>(() => Build([key]));
    }

    [TestMethod]
    public void Constructor_RejectsAnAssignmentToTheResult()
    {
        var key = Key("X", KategorieKind.Einnahme, 20m, new UvaZuordnung("095", UvaQuelle.Umsatzsteuer));

        Assert.ThrowsExactly<ArgumentException>(() => Build([key]));
    }

    [TestMethod]
    public void Constructor_RejectsVorsteuerOnAKeyForEinnahmen()
    {
        var key = Key("X", KategorieKind.Einnahme, 20m, new UvaZuordnung("060", UvaQuelle.AbziehbareVorsteuer));

        Assert.ThrowsExactly<ArgumentException>(() => Build([key]));
    }

    [TestMethod]
    public void Constructor_RejectsTheSameAssignmentTwiceInOneKey()
    {
        var key = Key("X", KategorieKind.Einnahme, 20m, new UvaZuordnung("000", UvaQuelle.Net), new UvaZuordnung("000", UvaQuelle.Net));

        Assert.ThrowsExactly<ArgumentException>(() => Build([key]));
    }

    [TestMethod]
    public void UvaFormular_RequiresExactlyOneResult()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new UvaFormular([Kennzahl("000", UvaKennzahlRole.Bemessungsgrundlage)]));
        Assert.ThrowsExactly<ArgumentException>(() => new UvaFormular(
            [Kennzahl("095", UvaKennzahlRole.Ergebnis), Kennzahl("096", UvaKennzahlRole.Ergebnis)]));
    }

    [TestMethod]
    public void UvaFormular_RejectsAKennzahlTwice()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new UvaFormular(
            [Kennzahl("000", UvaKennzahlRole.Bemessungsgrundlage), Kennzahl("000", UvaKennzahlRole.Bemessungsgrundlage), Kennzahl("095", UvaKennzahlRole.Ergebnis)]));
    }

    [TestMethod]
    public void CalculateUva_TakesAKennzahlAddedToAYearWithoutAnyChangeToTheCaller()
    {
        // Arrange: a fictitious year that adds Eigenverbrauch (001) with its own key; the caller code below is the same as for 2026.
        var formular = new UvaFormular(
        [
            Kennzahl("000", UvaKennzahlRole.Bemessungsgrundlage),
            Kennzahl("001", UvaKennzahlRole.Bemessungsgrundlage),
            Kennzahl("022", UvaKennzahlRole.BemessungsgrundlageMitSteuer),
            Kennzahl("060", UvaKennzahlRole.Vorsteuer),
            Kennzahl("095", UvaKennzahlRole.Ergebnis),
        ]);
        var eigenverbrauch = Key("EV20", KategorieKind.Einnahme, 20m, new UvaZuordnung("001", UvaQuelle.Net), new UvaZuordnung("022", UvaQuelle.Net), new UvaZuordnung("022", UvaQuelle.Umsatzsteuer));
        var vorsteuer = Key("VSt20", KategorieKind.Ausgabe, 20m, new UvaZuordnung("060", UvaQuelle.AbziehbareVorsteuer));
        var regelwerk = Build([eigenverbrauch, vorsteuer], formular);

        // Act
        var uva = regelwerk.CalculateUva(
        [
            new UvaPosition(Guid.NewGuid(), "EV20", 300.00m, 60.00m),
            new UvaPosition(Guid.NewGuid(), "VSt20", 100.00m, 20.00m),
        ]);

        // Assert
        CollectionAssert.AreEqual(new[] { "000", "001", "022", "060", "095" }, uva.Kennzahlen.Select(wert => wert.Nummer).ToArray());
        Assert.AreEqual(300.00m, uva.Get("001").Amount);
        Assert.AreEqual(60.00m, uva.Get("022").Steuer);
        Assert.AreEqual(40.00m, uva.Get("095").Amount);
        Assert.AreEqual("Zahllast 40,00 €", uva.Ergebnis.Display);
    }

    private static UvaKennzahl Kennzahl(string nummer, UvaKennzahlRole role) => new(nummer, role, $"Kennzahl {nummer}", "Erfundene Kennzahl für einen Test.");

    private static Steuerschluessel Key(string code, KategorieKind kind, decimal rate, params UvaZuordnung[] zuordnungen) =>
        new(code, kind, rate, code, "Erfundener Steuerschlüssel für einen Test.", zuordnungen);

    private static Jahresregelwerk Build(IReadOnlyList<Steuerschluessel> keys, UvaFormular? formular = null)
    {
        var template = Regelwerke.ForJahr(2026);
        return new Jahresregelwerk(
            2030,
            keys,
            formular ?? template.Uva,
            template.Gliederung,
            template.NichtAnsetzbareKostenarten,
            template.Kilometergeld,
            template.Abschreibung,
            template.GeringwertigeWirtschaftsgueter,
            template.Grundfreibetrag,
            template.Rechnungen);
    }
}
