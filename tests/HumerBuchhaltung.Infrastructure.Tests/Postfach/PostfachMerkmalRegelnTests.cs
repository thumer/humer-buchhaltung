using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// Whether the text of a document confirms a Mandant by its marks: spelling, spacing, umlauts and case do not matter,
/// a mark is found only as whole words, short marks are ignored, a mark of another Mandant blocks, and of two marks where
/// one contains the other the longer one found wins.
/// </summary>
[TestClass]
public sealed class PostfachMerkmalRegelnTests
{
    private static readonly PostfachFirma Pv = new(Guid.Parse("20000000-0000-0000-0000-000000000001"), "Sonnenstrom Muster GesbR", "PV-Anlage", ["Sonnenstrom Muster GesbR", "ATU12345678", "Hannes Müller"]);

    private static readonly PostfachFirma Vermittlung = new(Guid.Parse("20000000-0000-0000-0000-000000000002"), "Bernd Beispiel Vermittlung", "Einzelunternehmen", ["Bernd Beispiel Vermittlung", "ATU 8765 4321"]);

    private static readonly PostfachFirma Privat = new(Guid.Parse("20000000-0000-0000-0000-000000000003"), "Bernd Beispiel", "Privatperson", ["Bernd Beispiel"]);

    private static readonly PostfachFirma[] Alle = [Pv, Vermittlung, Privat];

    private static PostfachFirma? Bestaetigt(string? text, params PostfachFirma[] firmen) =>
        PostfachMerkmalRegeln.BestaetigteFirma(text, firmen.Length == 0 ? Alle : firmen);

    [TestMethod]
    [DataRow("Rechnungsempfänger: Sonnenstrom Muster GesbR, Sonnenweg 1")]
    [DataRow("RECHNUNG AN SONNENSTROM MUSTER GESBR")]
    [DataRow("sonnenstrom   muster\n gesbr")]
    [DataRow("Sonnenstrom-Muster-GesbR")]
    [DataRow("Sonnenstrom Muster G.e.s.b.R.")]
    public void Name_IsFound_WhateverTheCaseSpacingAndPunctuation(string text)
    {
        Assert.AreEqual(Pv, Bestaetigt(text));
    }

    [TestMethod]
    [DataRow("UID: ATU12345678")]
    [DataRow("UID-Nr. ATU 1234 5678")]
    [DataRow("atu 12 34 56 78.")]
    [DataRow("UID\nATU1234\n5678")]
    public void Uid_IsFound_WithOrWithoutSpaces(string text)
    {
        Assert.AreEqual(Pv, Bestaetigt(text));
    }

    [TestMethod]
    public void Uid_WrittenWithSpacesInTheMark_IsFoundWithout()
    {
        Assert.AreEqual(Vermittlung, Bestaetigt("Leistungsempfänger UID ATU87654321"));
    }

    [TestMethod]
    [DataRow("Zu Handen Hannes Müller")]
    [DataRow("Zu Handen Hannes Mueller")]
    [DataRow("ZU HANDEN HANNES MÜLLER")]
    public void Umlauts_AreTheSame_AsTheirSpelling(string text)
    {
        Assert.AreEqual(Pv, Bestaetigt(text));
    }

    [TestMethod]
    public void Umlauts_InTheMark_AreFoldedToo()
    {
        var firma = new PostfachFirma(Guid.NewGuid(), "Gärtnerei Straß", "Einzelunternehmen", ["Gaertnerei Strass"]);

        Assert.AreEqual(firma, PostfachMerkmalRegeln.BestaetigteFirma("Gärtnerei Straß, Hauptplatz 3", [firma]));
        Assert.AreEqual(firma, PostfachMerkmalRegeln.BestaetigteFirma("Gartnérei? nein: Gärtnerei STRASS", [firma]));
    }

    [TestMethod]
    [DataRow("Sonnenstrom Muster GesbRx", DisplayName = "Longer word at the end")]
    [DataRow("XSonnenstrom Muster GesbR", DisplayName = "Longer word at the start")]
    [DataRow("ATU123456789", DisplayName = "Another UID that starts the same")]
    [DataRow("9ATU12345678", DisplayName = "Another UID that ends the same")]
    public void Mark_IsFoundOnlyAsWholeWords(string text)
    {
        Assert.IsNull(Bestaetigt(text));
    }

    [TestMethod]
    [DataRow("Rechnung an Sonnenstrom Muster GesbR", true)]
    [DataRow("Sonnenstrom Muster GesbR an Bernd Beispiel Vermittlung", true, DisplayName = "Marks of two do not tell which, but name one")]
    [DataRow("Jahresbericht des Vereins Beispielhausen", false)]
    [DataRow("", false)]
    [DataRow(null, false)]
    public void NenntEineFirma_ForAnyMarkOfAnyMandant(string? text, bool erwartet)
    {
        Assert.AreEqual(erwartet, PostfachMerkmalRegeln.NenntEineFirma(text, Alle));
    }

    [TestMethod]
    public void ShortMarks_AreIgnored()
    {
        var firma = new PostfachFirma(Guid.NewGuid(), "A&B OG", "OG", ["A&B", "OG", " B.O.G ", ""]);

        Assert.IsNull(PostfachMerkmalRegeln.BestaetigteFirma("Rechnung an A&B OG", [firma]), "„AB“, „OG“ and „BOG“ are shorter than four letters.");
    }

    [TestMethod]
    public void MarkOfFourLetters_IsUsed()
    {
        var firma = new PostfachFirma(Guid.NewGuid(), "Abcd", "GmbH", ["A-B-C-D"]);

        Assert.AreEqual(firma, PostfachMerkmalRegeln.BestaetigteFirma("Kunde: ABCD", [firma]));
    }

    [TestMethod]
    public void MarkOfAnotherMandant_Blocks()
    {
        Assert.IsNull(Bestaetigt("Sonnenstrom Muster GesbR an Bernd Beispiel Vermittlung"), "Both stand in the text: the text does not tell.");
        Assert.IsNull(Bestaetigt("Rechnung an Sonnenstrom Muster GesbR, UID ATU 8765 4321"), "The UID of the other Mandant.");
    }

    [TestMethod]
    public void ContainedMarks_TheLongerFound_Wins()
    {
        Assert.AreEqual(Vermittlung, Bestaetigt("Rechnung an Bernd Beispiel Vermittlung, Hauptplatz 1"), "„Bernd Beispiel“ inside the longer mark does not count.");
        Assert.AreEqual(Privat, Bestaetigt("Rechnung an Bernd Beispiel, Hauptplatz 1"), "Only the shorter mark stands in the text.");
        Assert.IsNull(Bestaetigt("Bernd Beispiel Vermittlung – Rechnung an Bernd Beispiel privat"), "Both stand in the text apart.");
    }

    [TestMethod]
    public void AMarkBothMandantenShare_CountsForNeither()
    {
        var eins = new PostfachFirma(Guid.NewGuid(), "Muster Eins", "GesbR", ["Erika Muster", "Muster Eins"]);
        var zwei = new PostfachFirma(Guid.NewGuid(), "Muster Zwei", "Einzelunternehmen", ["Erika Muster"]);

        Assert.IsNull(PostfachMerkmalRegeln.BestaetigteFirma("Zu Handen Erika Muster", [eins, zwei]));
        Assert.AreEqual(eins, PostfachMerkmalRegeln.BestaetigteFirma("Muster Eins, zu Handen Erika Muster", [eins, zwei]));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  \n ")]
    [DataRow("Rechnung Nr. 42 – Summe 120,00 €")]
    public void NoTextOrNoMark_ConfirmsNothing(string? text)
    {
        Assert.IsNull(Bestaetigt(text));
        Assert.IsFalse(PostfachMerkmalRegeln.Bestaetigt(text, Alle, Pv.MandantId));
    }

    [TestMethod]
    public void NoFirms_ConfirmNothing()
    {
        Assert.IsNull(PostfachMerkmalRegeln.BestaetigteFirma("Sonnenstrom Muster GesbR", []));
    }

    [TestMethod]
    public void Bestaetigt_OnlyTheMandantTheTextConfirms()
    {
        const string Text = "Gutschrift für Sonnenstrom Muster GesbR";

        Assert.IsTrue(PostfachMerkmalRegeln.Bestaetigt(Text, Alle, Pv.MandantId));
        Assert.IsFalse(PostfachMerkmalRegeln.Bestaetigt(Text, Alle, Vermittlung.MandantId));
        Assert.IsFalse(PostfachMerkmalRegeln.Bestaetigt(Text, Alle, Guid.NewGuid()));
    }

    [TestMethod]
    public void AMandantWithoutMarks_IsNeverConfirmed()
    {
        var ohne = new PostfachFirma(Guid.NewGuid(), "Ohne Merkmal", "GmbH", []);

        Assert.IsNull(PostfachMerkmalRegeln.BestaetigteFirma("Ohne Merkmal GmbH", [ohne]));
    }
}
