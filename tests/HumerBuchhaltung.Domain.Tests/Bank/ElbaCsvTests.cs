using System.Text;
using HumerBuchhaltung.Domain.Bank;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>The reader of the ELBA CSV export, with invented lines in its format.</summary>
[TestClass]
public sealed class ElbaCsvTests
{
    internal const string Gutschrift =
        "12.10.2026;\"Auftraggeber: Stromabnehmer Muster AG     Verwendungszweck: Gutschrift GS-2026-0901 IBAN Auftraggeber: AT320000000000000815 BIC Auftraggeber: BSPLATW1XXX Auftraggeberreferenz: 2026-09\";12.10.2026;158,59;EUR;12.10.2026 07:01:45:220";

    internal const string Lastschrift =
        "17.10.2026;\"Zahlungsempfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: NB-2026-109 IBAN Zahlungsempfänger: DE89370400440532013000 BIC Zahlungsempfänger: BSPLDEF1XXX Empfänger-Kennung: DE98ZZZ09999999999 Auftraggeberreferenz: NB-2026-109 Mandat: NB-0042, 02.01.2024\";18.10.2026;-1.212,19;EUR;17.10.2026 06:05:59:003";

    internal static byte[] Datei(params string[] zeilen) =>
        [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(string.Join("\n", zeilen) + "\n")];

    [TestMethod]
    public void Lesen_ElbaExport_ReadsEveryLineWithItsParts()
    {
        var auszug = ElbaCsv.Lesen(Datei(Gutschrift, Lastschrift));

        Assert.IsTrue(auszug.Gelesen);
        Assert.HasCount(2, auszug.Zeilen);
        var gutschrift = auszug.Zeilen[0];
        Assert.AreEqual(new DateOnly(2026, 10, 12), gutschrift.Buchungsdatum);
        Assert.AreEqual(158.59m, gutschrift.Betrag);
        Assert.AreEqual("12.10.2026 07:01:45:220", gutschrift.BankZeitstempel);
        Assert.AreEqual("Stromabnehmer Muster AG", gutschrift.Teile.Gegenpartei);
        Assert.AreEqual("AT320000000000000815", gutschrift.Teile.GegenIban);
        Assert.AreEqual("Gutschrift GS-2026-0901", gutschrift.Teile.Verwendungszweck);
        Assert.DoesNotContain("  ", gutschrift.Text, "Blanks are collapsed.");

        var lastschrift = auszug.Zeilen[1];
        Assert.AreEqual(-1212.19m, lastschrift.Betrag);
        Assert.AreEqual(new DateOnly(2026, 10, 18), lastschrift.Valuta);
        Assert.AreEqual("Netzbetreiber Beispiel GmbH", lastschrift.Teile.Gegenpartei);
        Assert.AreEqual("NB-2026-109", lastschrift.Teile.Zahlungsreferenz);
        Assert.AreEqual("NB-0042, 02.01.2024", lastschrift.Teile.Mandat);
        Assert.AreEqual("DE98ZZZ09999999999", lastschrift.Teile.CreditorId);
    }

    [TestMethod]
    public void Lesen_QuotesSemicolonsAndLineBreaksInsideTheText_StayPartOfTheText()
    {
        var auszug = ElbaCsv.Lesen(Datei(
            "02.11.2026;\"Zahlungsreferenz: Miete \"\"Halle\"\"; November\r\nzweite Zeile\";02.11.2026;-500,00;EUR;02.11.2026 06:00:00:000",
            string.Empty,
            Gutschrift));

        Assert.IsTrue(auszug.Gelesen, string.Join(", ", auszug.Fehler));
        Assert.HasCount(2, auszug.Zeilen);
        Assert.AreEqual("Zahlungsreferenz: Miete \"Halle\"; November zweite Zeile", auszug.Zeilen[0].Text);
    }

    [TestMethod]
    public void Lesen_WithoutBomAndWithWindowsLineEnds_ReadsTheSame()
    {
        var auszug = ElbaCsv.Lesen(Encoding.UTF8.GetBytes(Gutschrift + "\r\n" + Lastschrift + "\r\n"));

        Assert.IsTrue(auszug.Gelesen);
        Assert.HasCount(2, auszug.Zeilen);
    }

    [TestMethod]
    public void Lesen_Windows1252_ReadsTheUmlauts()
    {
        var bytes = Encoding.Latin1.GetBytes(Lastschrift);

        var auszug = ElbaCsv.Lesen(bytes);

        Assert.IsTrue(auszug.Gelesen);
        Assert.AreEqual("Netzbetreiber Beispiel GmbH", auszug.Zeilen[0].Teile.Gegenpartei, "„Zahlungsempfänger:“ is recognised, so the ä was read.");
    }

    [TestMethod]
    public void Lesen_ColumnTitles_AreSkipped()
    {
        var auszug = ElbaCsv.Lesen(Datei("Buchungsdatum;Buchungstext;Valuta;Betrag;Währung;Zeitstempel", Gutschrift));

        Assert.IsTrue(auszug.Gelesen);
        Assert.HasCount(1, auszug.Zeilen);
    }

    [TestMethod]
    public void Lesen_LineWithFourColumns_IsRefusedWithItsNumberAndCount()
    {
        var auszug = ElbaCsv.Lesen(Datei(Gutschrift, "13.10.2026;\"Text\";13.10.2026;5,00"));

        Assert.IsFalse(auszug.Gelesen);
        Assert.IsEmpty(auszug.Zeilen, "Nothing is read halfway.");
        Assert.AreEqual(new BankauszugFehler(LesefehlerGrund.Spaltenzahl, 2, Gefunden: 4), auszug.Fehler.Single());
    }

    [TestMethod]
    [DataRow("2026-10-12;\"T\";12.10.2026;5,00;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.Buchungsdatum)]
    [DataRow("12.10.2026;\"T\";12/10/2026;5,00;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.Valuta)]
    [DataRow("12.10.2026;\"T\";12.10.2026;5.00;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.Betrag)]
    [DataRow("12.10.2026;\"T\";12.10.2026;5,0;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.Betrag)]
    [DataRow("12.10.2026;\"T\";12.10.2026;99999999999999999999999999999999,00;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.Betrag)]
    [DataRow("12.10.2026;\"T\";12.10.2026;5,00;CHF;12.10.2026 07:01:45:220", LesefehlerGrund.Waehrung)]
    [DataRow("12.10.2026;\"T\";12.10.2026;5,00;EUR;12.10.2026 07:01", LesefehlerGrund.Zeitstempel)]
    [DataRow("12.10.2026;\"T;12.10.2026;5,00;EUR;12.10.2026 07:01:45:220", LesefehlerGrund.OffenesAnfuehrungszeichen)]
    public void Lesen_LineOfWrongForm_IsRefusedWithTheReason(string zeile, LesefehlerGrund grund)
    {
        var auszug = ElbaCsv.Lesen(Datei(zeile));

        Assert.IsFalse(auszug.Gelesen);
        Assert.AreEqual(grund, auszug.Fehler[0].Grund);
        Assert.AreEqual(1, auszug.Fehler[0].Zeile);
    }

    [TestMethod]
    public void Lesen_BinaryOrEmpty_IsNoStatement()
    {
        Assert.AreEqual(LesefehlerGrund.KeinText, ElbaCsv.Lesen([0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]).Fehler[0].Grund);
        Assert.AreEqual(LesefehlerGrund.Leer, ElbaCsv.Lesen([]).Fehler[0].Grund);
        Assert.AreEqual(LesefehlerGrund.Leer, ElbaCsv.Lesen(Datei(string.Empty)).Fehler[0].Grund);
    }

    [TestMethod]
    public void Lesen_ManyWrongLines_NamesTheFirstFive()
    {
        var auszug = ElbaCsv.Lesen(Datei([.. Enumerable.Repeat("x;y", 9)]));

        Assert.HasCount(Bankauszug.MaxFehler, auszug.Fehler);
    }

    [TestMethod]
    [DataRow("-1.234,56", "-1234.56")]
    [DataRow("1234,56", "1234.56")]
    [DataRow("+7,00", "7.00")]
    [DataRow("0,01", "0.01")]
    public void Betrag_ElbaForms_AreRead(string text, string erwartet) =>
        Assert.AreEqual(decimal.Parse(erwartet, System.Globalization.CultureInfo.InvariantCulture), ElbaCsv.Betrag(text));

    [TestMethod]
    [DataRow("1.23,45")]
    [DataRow("12,345")]
    [DataRow("12")]
    [DataRow("")]
    [DataRow("100000000000,00")]
    [DataRow("-99999999999999999999999999999999,99")]
    [DataRow("1.000.000.000.000.000.000.000.000.000.000,00")]
    public void Betrag_OtherForms_AreNot(string text) => Assert.IsNull(ElbaCsv.Betrag(text));
}
