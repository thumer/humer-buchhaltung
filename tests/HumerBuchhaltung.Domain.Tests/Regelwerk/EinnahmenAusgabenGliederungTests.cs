using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class EinnahmenAusgabenGliederungTests
{
    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void Zeilen_FollowTheFamiliarStructure(int jahr)
    {
        var codes = Regelwerke.ForJahr(jahr).Gliederung.Zeilen.Select(zeile => zeile.Code).ToArray();

        CollectionAssert.AreEqual(
            new[] { "Erloese", "Eigenverbrauch", "UebrigeErtraege", "Material", "Instandhaltung", "ReiseUndFahrtspesen", "VersicherungenGebuehrenZinsen", "GeringwertigeWirtschaftsgueter", "Abschreibung", "UebrigeAufwendungen" },
            codes);
    }

    [TestMethod]
    [DataRow("Erloese", KategorieKind.Einnahme, "Erlöse")]
    [DataRow("Eigenverbrauch", KategorieKind.Einnahme, "Eigenverbrauch")]
    [DataRow("UebrigeErtraege", KategorieKind.Einnahme, "Übrige Erträge")]
    [DataRow("Material", KategorieKind.Ausgabe, "Wareneinsatz und Material")]
    [DataRow("Instandhaltung", KategorieKind.Ausgabe, "Instandhaltung")]
    [DataRow("GeringwertigeWirtschaftsgueter", KategorieKind.Ausgabe, "Geringwertige Wirtschaftsgüter")]
    [DataRow("ReiseUndFahrtspesen", KategorieKind.Ausgabe, "Reise- und Fahrtspesen")]
    [DataRow("VersicherungenGebuehrenZinsen", KategorieKind.Ausgabe, "Versicherungen, Gebühren und Zinsen")]
    [DataRow("Abschreibung", KategorieKind.Ausgabe, "Abschreibung")]
    [DataRow("UebrigeAufwendungen", KategorieKind.Ausgabe, "Übrige Aufwendungen")]
    public void Zeile_SumsOneSideWithGermanWording(string code, KategorieKind kind, string label)
    {
        var zeile = Regelwerke.ForJahr(2026).Gliederung.Get(code);

        Assert.AreEqual(kind, zeile.Kind);
        Assert.AreEqual(label, zeile.Label);
        Assert.IsTrue(zeile.Explanation.EndsWith('.'), zeile.Explanation);
    }

    [TestMethod]
    [DataRow(KategorieKind.Ausgabe, "Instandhaltung", true)]
    [DataRow(KategorieKind.Einnahme, "Erloese", true)]
    [DataRow(KategorieKind.Einnahme, "Instandhaltung", false)]
    [DataRow(KategorieKind.Ausgabe, "Erloese", false)]
    [DataRow(KategorieKind.Ausgabe, "Netzkosten", false)]
    public void Accepts_OnlyAnExistingLineOfTheSameSide(KategorieKind kind, string code, bool expected)
    {
        Assert.AreEqual(expected, Regelwerke.ForJahr(2026).Gliederung.Accepts(kind, code));
    }

    [TestMethod]
    public void Get_FailsForAnUnknownLine()
    {
        Assert.ThrowsExactly<KeyNotFoundException>(() => Regelwerke.ForJahr(2026).Gliederung.Get("Netzkosten"));
    }

    [TestMethod]
    public void Constructor_RejectsTheSameLineTwice()
    {
        var zeile = new Auswertungszeile("Erloese", KategorieKind.Einnahme, "Erlöse", "Erfunden.");

        Assert.ThrowsExactly<ArgumentException>(() => new EinnahmenAusgabenGliederung([zeile, zeile]));
    }

    [TestMethod]
    [DataRow(2025)]
    [DataRow(2026)]
    public void NichtAnsetzbareKostenarten_ContainOwnWorkAndCostsOfTheLand(int jahr)
    {
        var regelwerk = Regelwerke.ForJahr(jahr);

        CollectionAssert.AreEqual(
            new[] { "EigeneArbeitsleistung", "Grundstueckskosten" },
            regelwerk.NichtAnsetzbareKostenarten.Select(kostenart => kostenart.Code).ToArray());
        Assert.IsTrue(regelwerk.TryGetNichtAnsetzbareKostenart("EigeneArbeitsleistung", out var eigeneArbeit));
        Assert.Contains("nicht angesetzt", eigeneArbeit.Hint);
        Assert.IsTrue(regelwerk.TryGetNichtAnsetzbareKostenart("Grundstueckskosten", out var grundstueck));
        Assert.Contains("nicht angesetzt", grundstueck.Hint);
        Assert.IsFalse(regelwerk.TryGetNichtAnsetzbareKostenart("Material", out _));
    }

    [TestMethod]
    public void Privatanteil_BusinessShare_RoundsPerPosition()
    {
        Assert.AreEqual(35.91m, Privatanteil.BusinessShare(59.85m, 40m));
        Assert.AreEqual(-35.91m, Privatanteil.BusinessShare(-59.85m, 40m));
        Assert.AreEqual(0m, Privatanteil.BusinessShare(59.85m, 100m));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Privatanteil.BusinessShare(10m, 100.5m));
    }
}
