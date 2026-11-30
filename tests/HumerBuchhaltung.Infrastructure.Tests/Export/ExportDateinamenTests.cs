using HumerBuchhaltung.Application.Export;

namespace HumerBuchhaltung.Infrastructure.Tests.Export;

/// <summary>Names of exported files and of the entries of a Jahresmappe: valid on Windows, bounded, plain ASCII where asked.</summary>
[TestClass]
public sealed class ExportDateinamenTests
{
    [TestMethod]
    [DataRow("Muster GesbR 2026 Auswertungen.xlsx", "Muster GesbR 2026 Auswertungen.xlsx")]
    [DataRow("A/B: C*D?\"E<F>G|H\\I.pdf", "A B C D E F G H I.pdf")]
    [DataRow("  Viel   Platz  ", "Viel Platz")]
    [DataRow("Ende mit Punkt. ", "Ende mit Punkt")]
    [DataRow("CON", "_CON")]
    [DataRow("nul.txt", "_nul.txt")]
    [DataRow("***", "Export")]
    [DataRow("Größe Übersicht", "Größe Übersicht")]
    public void Windows_ReplacesWhatWindowsForbids_AndKeepsUmlauts(string name, string expected) =>
        Assert.AreEqual(expected, ExportDateinamen.Windows(name));

    [TestMethod]
    [DataRow("Größe Übersicht ß", "Groesse Uebersicht ss")]
    [DataRow("Café Šťastný", "Cafe Stastny")]
    [DataRow("Begründungen – Jahr", "Begruendungen - Jahr")]
    [DataRow("Ölkännchen 東京", "Oelkaennchen __")]
    public void Ascii_SpellsOutUmlauts_DropsAccents_AndReplacesTheRest(string name, string expected) =>
        Assert.AreEqual(expected, ExportDateinamen.Ascii(name));

    [TestMethod]
    public void Names_AreCutToTheirLimit()
    {
        var lang = new string('x', 300);

        Assert.AreEqual(120, ExportDateinamen.Windows(lang).Length);
        Assert.AreEqual(60, ExportDateinamen.Ascii(lang, 60).Length);
        Assert.AreEqual(30, ExportDateinamen.Teil(lang, 30).Length);
    }

    [TestMethod]
    [DataRow("RE/26:17 Ä", "RE-26-17-Ae")]
    [DataRow("Elektro Probe", "Elektro-Probe")]
    [DataRow(" - Muster_GmbH . ", "Muster-GmbH")]
    [DataRow(null, "")]
    [DataRow("   ", "")]
    [DataRow("???", "")]
    [DataRow("Beteiligte (privat bezahlt)", "Beteiligte-privat-bezahlt")]
    [DataRow("Müller & Söhne KG", "Mueller-Soehne-KG")]
    [DataRow("***...", "")]
    public void Teil_IsOneWordOfPlainAscii(string? value, string expected) =>
        Assert.AreEqual(expected, ExportDateinamen.Teil(value, 30));
}
