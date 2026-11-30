using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

/// <summary>
/// The two treatments of the Eigenverbrauch the rule sets hold, without deciding between them: the
/// stated choice without Umsatzsteuer stays out of the UVA, the taxable one goes in with 20 %. Fictitious amounts.
/// </summary>
[TestClass]
public sealed class EigenverbrauchSteuerschluesselTests
{
    private static readonly Guid Eigenverbrauch = Guid.NewGuid();
    private static readonly Guid Einspeisung = Guid.NewGuid();

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void OhneUmsatzsteuer_IsAnIncomeKeyWithoutRate_ThatSaysItIsAChoice(int jahr)
    {
        var key = Regelwerke.ForJahr(jahr).GetSteuerschluessel("EVohneUSt");

        Assert.AreEqual(KategorieKind.Einnahme, key.Kind);
        Assert.AreEqual(0m, key.RatePercent);
        Assert.IsEmpty(key.UvaZuordnungen);
        Assert.Contains("gewählte Behandlung", key.Label);
        Assert.Contains("Steuerberater", key.Explanation);
        Assert.IsFalse(key.AllowsVorsteuerabzug);
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void OhneUmsatzsteuer_LeavesTheUvaUntouched(int jahr)
    {
        var regelwerk = Regelwerke.ForJahr(jahr);
        UvaPosition einspeisung = new(Einspeisung, "RC", 812.40m, 0m);

        var ohne = regelwerk.CalculateUva([einspeisung]);
        var mit = regelwerk.CalculateUva([einspeisung, new UvaPosition(Eigenverbrauch, "EVohneUSt", 477.30m, 0m)]);

        CollectionAssert.AreEqual(
            ohne.Kennzahlen.Select(wert => (wert.Nummer, wert.Amount, wert.Steuer)).ToArray(),
            mit.Kennzahlen.Select(wert => (wert.Nummer, wert.Amount, wert.Steuer)).ToArray());
        Assert.IsFalse(mit.Kennzahlen.SelectMany(wert => wert.Posten.Concat(wert.SteuerPosten)).Any(posten => posten.PositionId == Eigenverbrauch));
        Assert.ThrowsExactly<ArgumentException>(() => regelwerk.CalculateUva([new UvaPosition(Eigenverbrauch, "EVohneUSt", 477.30m, 95.46m)]), "No Umsatzsteuer can hide behind it.");
    }

    [TestMethod]
    public void Steuerpflichtig_GoesInWithTwentyPercent_AndRaisesTheZahllast()
    {
        var uva = Regelwerke.ForJahr(2026).CalculateUva([new UvaPosition(Eigenverbrauch, "USt20", 477.30m, 95.46m)]);

        Assert.AreEqual(477.30m, uva.Get("000").Amount);
        Assert.AreEqual(477.30m, uva.Get("022").Amount);
        Assert.AreEqual(95.46m, uva.Get("022").Steuer);
        Assert.AreEqual(95.46m, uva.Get("095").Amount);
    }
}
