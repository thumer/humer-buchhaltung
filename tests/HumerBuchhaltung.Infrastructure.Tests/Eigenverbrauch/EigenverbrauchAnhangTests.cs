using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Domain.Eigenverbrauch;

namespace HumerBuchhaltung.Infrastructure.Tests.Eigenverbrauch;

/// <summary>The annex „Berechnung Eigenverbrauch“ with an own value per kWh. Fictitious figures of a house.</summary>
[TestClass]
public sealed class EigenverbrauchAnhangTests
{
    private static EigenverbrauchQuelleSnapshot Quelle(EigenverbrauchMenge menge, decimal kwh) =>
        new(Guid.CreateVersion7(), menge, EigenverbrauchQuellenArt.Wechselrichterportal, kwh, null, null, null, null, true, null);

    [TestMethod]
    public void Anhang_WithAnOwnValueOfThreeDecimals_PrintsItAsEntered_AndTheRuleThatOnlyTheAmountIsRounded()
    {
        // Arrange: 8.945 kWh self-consumed at 5,853 Cent, the feed-in price of the year (invented).
        var grundlagen = new EigenverbrauchGrundlagen(
            2026,
            EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer,
            0m,
            [Quelle(EigenverbrauchMenge.Zukauf, 3_900m), Quelle(EigenverbrauchMenge.Erzeugung, 12_405m), Quelle(EigenverbrauchMenge.Verkauf, 3_460m)],
            [],
            [],
            null,
            new DateOnly(2027, 2, 20),
            Methode: Bewertungsmethode.EigenerWert,
            EigenerWert: new EigenverbrauchEigenerWert(5.853m, "Durchschnittlicher Einspeisepreis laut Portal"));
        var berechnung = EigenverbrauchRechner.Berechnen(grundlagen);
        var daten = new EigenverbrauchAnhangDaten(
            "Sonnenstrom Muster GesbR", "Wohnhaus", EigenverbrauchJahrData.Standard, berechnung, "Eigenverbrauch 2026", new DateOnly(2026, 12, 31),
            "Eigenverbrauch", "Beteiligte Muster", "Eigenverbrauch ohne Umsatzsteuer", new DateTimeOffset(2027, 2, 20, 9, 0, 0, TimeSpan.Zero), "Anna Muster");

        // Act
        var texte = EigenverbrauchAnhangInhalt.Erstellen(daten, TimeZoneInfo.Utc).Texte().ToList();

        // Assert
        CollectionAssert.Contains(texte, "Wert: 5,853 Cent je kWh");
        CollectionAssert.Contains(texte, "Eigener Wert: 5,853 Cent je kWh");
        CollectionAssert.Contains(texte, "Betrag netto: 523,55 €", "8.945 × 0,05853 = 523,54785 → 523,55 €.");
        CollectionAssert.Contains(texte, EigenverbrauchRechner.RundungsregelEigenerWert);
        Assert.IsFalse(texte.Any(text => text.StartsWith("Gerundet", StringComparison.Ordinal) || text.Contains("ungerundet", StringComparison.Ordinal)), "Nothing is rounded but the amount.");
    }
}
