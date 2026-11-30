using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Uebernahme.Tests;

[TestClass]
public sealed class SheetLayoutTests
{
    [TestMethod]
    public void UniformSheet_EveryRowIsTransactionRecognisedOrBlank()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1));

        Assert.HasCount(9, quartal.Buchungen);
        Assert.IsEmpty(quartal.NichtZugeordnet);
        CollectionAssert.AreEquivalent(
            new[] { 1, 4, 6, 12, 16, 18, 21, 22, 30, 31 },
            quartal.ErkannteZeilen.Select(zeile => zeile.Quelle.Zeile).ToArray());
        Assert.AreEqual(31 - 9 - 10, quartal.LeereZeilen);
        Assert.AreEqual(ZeilenArt.Hilfsformel, quartal.ErkannteZeilen.Single(zeile => zeile.Quelle.Zeile == 16).Art);
        Assert.AreEqual(ZeilenArt.Kopfzeile, quartal.ErkannteZeilen.Single(zeile => zeile.Quelle.Zeile == 4).Art);
    }

    [TestMethod]
    public void UniformSheet_IncomeIsReverseChargeWithServicePeriodAndSite()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1));

        var first = quartal.At(7);
        Assert.AreEqual("2026-Q1/Tabelle1/7", first.Key);
        Assert.AreEqual(BuchungArt.Einnahme, first.Art);
        Assert.AreEqual(Abschnitt.Einnahmen, first.Abschnitt);
        Assert.AreEqual(Muster.Wiese, first.Anlage);
        Assert.AreEqual(Muster.Abnehmer, first.Partner!.Name);
        Assert.AreEqual("strom muster ag", first.Partner.Normalisiert);
        Assert.AreEqual(new DateOnly(2026, 1, 28), first.Zahlungsdatum);
        Assert.AreEqual(first.Zahlungsdatum, first.Belegdatum);
        Assert.IsTrue(first.BelegdatumAusZahlungsdatum);
        Assert.AreEqual(new DateOnly(2025, 12, 31), first.Leistungsdatum);
        Assert.IsNull(first.Belegnummer);
        Assert.AreEqual("Übernahme 1/2026 Z7", first.BelegnummerVorschlag);
        var position = first.Positionen.Single();
        Assert.AreEqual("RC", position.Steuerschluessel);
        Assert.AreEqual(120.40m, position.Netto);
        Assert.AreEqual(0m, position.Umsatzsteuer);
        Assert.AreEqual(120.40m, position.Brutto);

        var community = quartal.At(14);
        Assert.AreEqual(Muster.Hang, community.Anlage);
        Assert.AreEqual(new DateOnly(2025, 10, 1), community.Leistungszeitraum!.Von);
        Assert.AreEqual(new DateOnly(2025, 12, 31), community.Leistungsdatum);
    }

    [TestMethod]
    public void UniformSheet_ExpensesGetTheKeyTheirAmountsImply()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1));

        Assert.AreEqual("VSt20", quartal.At(23).Positionen[0].Steuerschluessel);
        Assert.AreEqual("VSt10", quartal.At(25).Positionen[0].Steuerschluessel);
        Assert.AreEqual("VSt0", quartal.At(26).Positionen[0].Steuerschluessel);
        var materials = quartal.At(24);
        Assert.AreEqual(BuchungArt.Ausgabe, materials.Art);
        Assert.IsNull(materials.Anlage);
        Assert.AreEqual(45.50m, materials.Positionen[0].Netto);
        Assert.AreEqual(9.10m, materials.Positionen[0].Umsatzsteuer);
        Assert.AreEqual(54.60m, materials.Positionen[0].Brutto);
        Assert.AreEqual(20m, materials.Positionen[0].SatzLautMappe);
        Assert.AreEqual(9.10m, materials.Positionen[0].UmsatzsteuerGerechnet);
        Assert.IsEmpty(materials.Hinweise);
    }

    [TestMethod]
    public void UniformSheet_ControlTotalsAreTiedToWhatTheyAddUp()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1));

        Assert.HasCount(3, quartal.Kontrollsummen);
        var einnahmen = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D18");
        Assert.AreEqual(Bedeutung.EinnahmenNetto, einnahmen.Bedeutung);
        Assert.AreEqual(Summenart.Quartalssumme, einnahmen.Art);
        Assert.AreEqual("Einnahmen netto", einnahmen.Bezeichnung);
        Assert.AreEqual(Muster.EinnahmenNetto, einnahmen.Wert);
        Assert.IsTrue(einnahmen.Stimmt);

        // The label says "Zahllast", the formula adds up the tax column of the expenses.
        var zahllast = quartal.Kontrollsummen.Single(summe => summe.Zelle == "B31");
        Assert.AreEqual(Bedeutung.Vorsteuer, zahllast.Bedeutung);
        Assert.AreEqual(Muster.Vorsteuer, zahllast.Berechnet);
        Assert.AreEqual(0m, zahllast.Differenz);
        Assert.AreEqual(Bedeutung.Vorsteuer, quartal.Kontrollsummen.Single(summe => summe.Zelle == "F30").Bedeutung);

        Assert.AreEqual(Muster.EinnahmenNetto, quartal.Berechnet.EinnahmenNetto);
        Assert.AreEqual(Muster.AusgabenNetto, quartal.Berechnet.AusgabenNetto);
        Assert.AreEqual(Muster.Vorsteuer, quartal.Berechnet.Vorsteuer);
    }

    [TestMethod]
    public void ShiftedLayout_IsFoundByContentNotByPosition()
    {
        // Everything starts further down and one column to the right; the expense header has its own order.
        var workbook = new TestWorkbook()
            .Text("C3", "Umsatzsteuervoranmeldung 2.Quartal 2026")
            .Text("B10", Muster.Wiese)
            .Date("B11", 2026, 4, 24).Text("C11", Muster.Abnehmer).Text("D11", "Stromerzeugung März 26").Number("E11", 210.00)
            .Text("B13", "Einnahmen netto").Formula("E13", "SUM(E10:E12)")
            .Text("B40", "Ausgaben")
            .Text("B41", "Datum").Text("C41", "Lieferant").Text("D41", "netto").Text("E41", "MWSt").Text("F41", "MWSt-Satz").Text("G41", "Art")
            .Date("B42", 2026, 5, 4).Text("C42", Muster.Baumarkt).Number("D42", 50.00).Number("E42", 10.00).Number("F42", 20).Text("G42", "Werkzeug")
            .Formula("E44", "SUM(E42:E43)");

        var quartal = Muster.ReadOne(workbook, quartal: 2);

        Assert.IsEmpty(quartal.NichtZugeordnet);
        Assert.AreEqual(210.00m, quartal.At(11).Positionen[0].Netto);
        var expense = quartal.At(42);
        Assert.AreEqual(Muster.Baumarkt, expense.Partner!.Name);
        Assert.AreEqual("Werkzeug", expense.Positionen[0].Bezeichnung);
        Assert.AreEqual(10.00m, expense.Positionen[0].Umsatzsteuer);
        Assert.AreEqual("VSt20", expense.Positionen[0].Steuerschluessel);
        Assert.IsTrue(quartal.Kontrollsummen.All(summe => summe.Stimmt == true));
        Assert.AreEqual(Bedeutung.Vorsteuer, quartal.Kontrollsummen.Single(summe => summe.Zelle == "E44").Bedeutung);
    }

    [TestMethod]
    public void SubTotals_AreComparedWithTheRowsTheyAddUp()
    {
        var workbook = new TestWorkbook()
            .Text("B1", "Umsatzsteuervoranmeldung 1.Quartal 2026")
            .Text("A3", Muster.Wiese)
            .Income(4, new DateOnly(2026, 1, 29), Muster.Abnehmer, "Stromerzeugung Dez 25", 100.00)
            .Income(5, new DateOnly(2026, 2, 25), Muster.Abnehmer, "Stromerzeugung Jän 26", 50.00)
            .Text("A6", "Summe").Formula("D6", "SUM(D4:D5)")
            .Text("A8", Muster.Hang)
            .Income(9, new DateOnly(2026, 1, 29), Muster.Abnehmer, "Stromerzeugung Dez 25", 20.00)
            .Text("A10", "Summe").Formula("D10", "SUM(D9:D9)")
            .Text("A12", "Einnahmen netto").Formula("D12", "D6+D10")
            .Text("A13", "Summe alles").Formula("D13", "SUM(D4:D11)");

        var quartal = Muster.ReadOne(workbook);

        var first = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D6");
        Assert.AreEqual(Summenart.Zwischensumme, first.Art);
        Assert.AreEqual(150.00m, first.Berechnet);
        Assert.IsTrue(first.Stimmt);
        var second = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D10");
        Assert.AreEqual(Summenart.Quartalssumme, second.Art);
        Assert.AreEqual(Bedeutung.EinnahmenNetto, second.Bedeutung);
        Assert.IsFalse(second.Stimmt, "The last block's sum stands after every income row but adds up one block only.");
        var total = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D12");
        Assert.AreEqual(Bedeutung.EinnahmenNetto, total.Bedeutung);
        Assert.IsTrue(total.Stimmt);

        // A sum over the sub-totals counts them twice: reported, not hidden.
        var doubled = quartal.Kontrollsummen.Single(summe => summe.Zelle == "D13");
        Assert.AreEqual(340.00m, doubled.Wert);
        Assert.IsFalse(doubled.Stimmt);
        Assert.AreEqual(170.00m, doubled.Differenz);
        CollectionAssert.AreEquivalent(
            new[] { "Tabelle1!6", "Tabelle1!10" },
            doubled.Hinweise.Single(hinweis => hinweis.Code == HinweisCode.BereichEnthaeltSumme).Bezug!.ToArray());
    }

    [TestMethod]
    public void MergedCells_HeadingIsRecognisedAndMergedDataRowIsFlagged()
    {
        var workbook = Muster.Quartal(1)
            .Merge("A12:C12")
            .Date("A27", 2026, 3, 21).Text("B27", "Baumarkt Beispiel KG Schrauben").Number("D27", 10.00).Number("E27", 20).Number("F27", 2.00)
            .Merge("B27:C27");

        var quartal = Muster.ReadOne(workbook);

        Assert.AreEqual(Muster.Hang, quartal.At(13).Anlage);
        var merged = quartal.At(27);
        Assert.IsTrue(merged.Has(HinweisCode.VerbundeneZelle));
        Assert.IsTrue(merged.Has(HinweisCode.TextFehlt));
        Assert.AreEqual("Baumarkt Beispiel KG Schrauben", merged.Partner!.Name);
        Assert.AreEqual(2.00m, merged.Positionen[0].Umsatzsteuer);
        Assert.IsFalse(quartal.At(23).Has(HinweisCode.VerbundeneZelle));
    }

    [TestMethod]
    public void TextInNumberCells_IsReadAndFlagged()
    {
        var workbook = Muster.Quartal(1)
            .Text("A27", "17.03.2026").Text("B27", Muster.Baumarkt).Text("C27", "Leiter").Text("D27", "1.234,56 €").Number("E27", 20).Text("F27", "246,91")
            .Date("A28", 2026, 3, 22).Text("B28", Muster.Baumarkt).Text("C28", "Rabatt").Text("D28", "ca. 5").Number("E28", 20).Number("F28", 1);

        var quartal = Muster.ReadOne(workbook);

        var ladder = quartal.At(27);
        Assert.AreEqual(new DateOnly(2026, 3, 17), ladder.Zahlungsdatum);
        Assert.AreEqual(1234.56m, ladder.Positionen[0].Netto);
        Assert.AreEqual(246.91m, ladder.Positionen[0].Umsatzsteuer);
        Assert.IsTrue(ladder.Has(HinweisCode.BetragAusText));
        Assert.IsTrue(ladder.Has(HinweisCode.DatumAusText));
        Assert.AreEqual("VSt20", ladder.Positionen[0].Steuerschluessel);

        var unreadable = quartal.NichtZugeordnet.Single();
        Assert.AreEqual(28, unreadable.Quelle.Zeile);
        Assert.AreEqual(Grund.BetragNichtLesbar, unreadable.Grund);
        Assert.AreEqual("ca. 5", unreadable.Zellen["D28"]);
    }

    [TestMethod]
    public void RowsThatFitNoLayout_AreListedWithReasonAndContents()
    {
        var workbook = Muster.Quartal(1)
            .Date("A2", 2026, 1, 5).Text("B2", "Notiz").Number("D2", 1.00)
            .Text("B10", Muster.Abnehmer).Text("C10", "Stromerzeugung Feb 26")
            .Date("A11", 2026, 3, 30).Text("B11", Muster.Abnehmer)
            .Text("B27", Muster.Baumarkt).Number("D27", 9.99);

        var quartal = Muster.ReadOne(workbook);

        Assert.HasCount(9, quartal.Buchungen);
        var reasons = quartal.NichtZugeordnet.ToDictionary(zeile => zeile.Quelle.Zeile, zeile => zeile.Grund);
        Assert.AreEqual(Grund.AusserhalbAbschnitt, reasons[2]);
        Assert.AreEqual(Grund.OhneDatumUndBetrag, reasons[10]);
        Assert.AreEqual(Grund.OhneBetrag, reasons[11]);
        Assert.AreEqual(Grund.OhneDatum, reasons[27]);
        var row = quartal.NichtZugeordnet.Single(zeile => zeile.Quelle.Zeile == 10);
        Assert.AreEqual(Muster.Abnehmer, row.Zellen["B10"]);
        Assert.IsFalse(string.IsNullOrWhiteSpace(row.Text));
    }

    [TestMethod]
    public void OwnWork_IsTakenOverAsEigenleistungWithoutPartner()
    {
        var workbook = Muster.Quartal(1)
            .Text("A34", "Eigenleistung").Merge("B34:C34")
            .Date("A35", 2026, 2, 1).Text("B35", "Wechselrichter tauschen").Text("C35", "2 Std a 40").Number("D35", 80.00);

        var quartal = Muster.ReadOne(workbook);

        var own = quartal.At(35);
        Assert.AreEqual(Abschnitt.Eigenleistung, own.Abschnitt);
        Assert.AreEqual(BuchungArt.Ausgabe, own.Art);
        Assert.IsNull(own.Partner);
        Assert.AreEqual("Wechselrichter tauschen", own.Positionen[0].Bezeichnung);
        Assert.AreEqual("2 Std a 40", own.Notiz);
        Assert.AreEqual("VSt0", own.Positionen[0].Steuerschluessel);
        Assert.IsTrue(own.Has(HinweisCode.Eigenleistung));
        Assert.IsFalse(own.Has(HinweisCode.PartnerFehlt));
        Assert.AreEqual(80.00m, quartal.Berechnet.EigenleistungNetto);
        Assert.AreEqual(Muster.AusgabenNetto, quartal.Berechnet.AusgabenNetto);
        Assert.IsTrue(quartal.Kontrollsummen.All(summe => summe.Stimmt == true));
    }

    [TestMethod]
    public void DateInMonthYearFormat_IsReadAsDate()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).MonthYearDate("A27", 2026, 3, 9).Text("B27", Muster.Baumarkt).Text("C27", "Kabel").Number("D27", 10.00).Number("E27", 20).Number("F27", 2.00));

        Assert.AreEqual(new DateOnly(2026, 3, 9), quartal.At(27).Zahlungsdatum);
    }

    [TestMethod]
    public void HiddenRow_IsTakenOverAndFlagged()
    {
        var quartal = Muster.ReadOne(Muster.Quartal(1).Hide(24));

        Assert.IsTrue(quartal.At(24).Has(HinweisCode.ZeileAusgeblendet));
    }

    [TestMethod]
    public void SeveralSheets_AreReadEachWithItsOwnRows()
    {
        var workbook = Muster.Quartal(1)
            .Sheet("Nachtrag")
            .Text("A2", "Ausgaben")
            .Expense(3, new DateOnly(2026, 3, 30), Muster.Baumarkt, "Nachtrag", 10.00, 20, 2.00);

        var quartal = Muster.ReadOne(workbook);

        CollectionAssert.AreEqual(new[] { "Tabelle1", "Nachtrag" }, quartal.Quelle.Blaetter.ToArray());
        var extra = quartal.Buchungen.Single(buchung => buchung.Quelle.Blatt == "Nachtrag");
        Assert.AreEqual("2026-Q1/Nachtrag/3", extra.Key);
        Assert.AreEqual("Übernahme 1/2026 Nachtrag Z3", extra.BelegnummerVorschlag);

        // The totals of the first sheet now miss the row of the second: a quarter total compares with the whole quarter.
        Assert.AreEqual(2.00m, quartal.Kontrollsummen.Single(summe => summe.Zelle == "B31").Differenz * -1);
    }
}
