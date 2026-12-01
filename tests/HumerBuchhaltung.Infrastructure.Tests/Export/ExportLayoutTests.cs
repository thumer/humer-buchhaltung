using ClosedXML.Excel;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Export;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Infrastructure.Tests.Export;

/// <summary>
/// The layout of exported files for cases the books of the API tests do not reach: a form with two
/// Kennzahlen of Vorsteuer, monthly periods, depreciation plans longer than a page, long words without
/// spaces in narrow columns. The figures are built here; they are fictitious and only have to be shown.
/// </summary>
[TestClass]
public sealed class ExportLayoutTests
{
    private static readonly ExportKopf Kopf = new("Muster Probe GesbR", "00 000/0000", 2026, new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.FromHours(1)), "Testperson", "0.1.0", "Muster Probe GesbR");

    [TestMethod]
    public void Uva_TwoKennzahlenOfVorsteuer_EachGetsItsOwnSum_AndTheCoverSheetComparesEach()
    {
        var periode = Periode(Zeitraum(UvaZeitraum.Quartal, 3), Kennzahl("060", 30.00m, 10.00m, 20.00m), Kennzahl("065", 7.50m, 2.50m, 5.00m));

        using var workbook = Workbook(Daten(periode));

        var blatt = workbook.Worksheet("UVA 3. Quartal");
        Assert.AreEqual(30.00m, Amount(Row(blatt, 1, "Vorsteuer (Kennzahl 060)").Cell(6)));
        Assert.AreEqual(7.50m, Amount(Row(blatt, 1, "Vorsteuer (Kennzahl 065)").Cell(6)));
        foreach (var nummer in new[] { "060", "065" })
        {
            var zeile = blatt.RowsUsed().Last(row => row.Cell(1).GetString() == nummer);
            Assert.AreEqual(Amount(zeile.Cell(4)), Amount(zeile.Cell(7)), $"Kennzahl {nummer} is compared with its own items.");
            Assert.AreEqual(0m, Amount(zeile.Cell(8)), nummer);
        }

        var uebersicht = workbook.Worksheet("Übersicht");
        var vorsteuer = uebersicht.RowsUsed().Where(row => row.Cell(1).GetString().Contains("Vorsteuer (Kz", StringComparison.Ordinal)).ToList();
        CollectionAssert.AreEqual(new[] { "UVA 3. Quartal 2026: Vorsteuer (Kz 060)", "UVA 3. Quartal 2026: Vorsteuer (Kz 065)" }, vorsteuer.Select(row => row.Cell(1).GetString()).ToArray());
        Assert.IsTrue(vorsteuer.All(row => Amount(row.Cell(4)) == 0m));
    }

    [TestMethod]
    public void Uva_MonthlyPeriods_AreSheetsNamedByTheMonth()
    {
        var perioden = Enumerable.Range(1, 11).Select(monat => Periode(Zeitraum(UvaZeitraum.Monat, monat), Kennzahl("060", 0m))).ToArray();

        using var workbook = Workbook(Daten(perioden));

        CollectionAssert.AreEqual(
            new[] { "UVA Jänner", "UVA Februar", "UVA März", "UVA April", "UVA Mai", "UVA Juni", "UVA Juli", "UVA August", "UVA September", "UVA Oktober", "UVA November" },
            workbook.Worksheets.Select(sheet => sheet.Name).Where(name => name.StartsWith("UVA", StringComparison.Ordinal)).ToArray());
        Assert.AreEqual("Umsatzsteuervoranmeldung März 2026", workbook.Worksheet("UVA März").Cell(1, 1).GetString());
    }

    [TestMethod]
    [DataRow(50, 2001)]
    [DataRow(25, 2020)]
    public void Anlagenverzeichnis_PlanLongerThanAPage_RunsOnOverThePages(int nutzungsdauer, int inbetriebnahme)
    {
        var plan = Abschreibungsplan.Berechnen(new AbschreibungInput(100_000.00m, new DateOnly(inbetriebnahme, 8, 1), nutzungsdauer));
        Assert.IsGreaterThanOrEqualTo(26, plan.Jahre.Count, "With the half-year rule a plan of 25 years has 26 rows.");

        var pdf = PdfAuswertungen.Anlagenverzeichnis(Kopf, Verzeichnis(plan), [Anlage(plan, nutzungsdauer)]);

        using var document = PdfDocument.Open(pdf);
        var text = string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
        Assert.IsGreaterThanOrEqualTo(3, document.NumberOfPages, "Register, and the plan over more than one page.");
        Assert.Contains(plan.Jahre[^1].Jahr.ToString(System.Globalization.CultureInfo.InvariantCulture), text);
        Assert.Contains("dieses Verzeichnis", text);
        Assert.IsGreaterThanOrEqualTo(2, text.Split("Buchwert 01.01.").Length - 1, "The header of the plan repeats on the next page.");
    }

    [TestMethod]
    public void Pdfs_LongWordsWithoutSpaces_BreakInsideNarrowColumns()
    {
        var partner = string.Concat(Enumerable.Repeat("Langername", 8));
        var belegnummer = string.Concat(Enumerable.Repeat("RE2026X", 7));
        var posten = Posten(partner, belegnummer, 12.34m);
        var rechnung = Rechnung(posten);
        var periode = Periode(Zeitraum(UvaZeitraum.Quartal, 3), Kennzahl("060", 12.34m, 12.34m) with
        {
            Posten = [new UvaPostenView(Guid.NewGuid(), 1, new DateOnly(2026, 8, 1), belegnummer, partner, string.Concat(Enumerable.Repeat("Bezeichnung", 9)), 12.34m)],
        });

        var ea = PdfAuswertungen.EinnahmenAusgaben(Kopf, rechnung, mitBegruendungen: false, _ => string.Empty);
        var eaMit = PdfAuswertungen.EinnahmenAusgaben(Kopf, rechnung, mitBegruendungen: true, _ => string.Concat(Enumerable.Repeat("Begruendung", 12)));
        var uva = PdfAuswertungen.Uva(Kopf, periode, new Dictionary<(Guid BuchungId, int Nr), PositionAngaben>());

        foreach (var (pdf, mitBelegnummer) in new[] { (ea, true), (eaMit, false), (uva, true) })
        {
            using var document = PdfDocument.Open(pdf);
            var text = string.Concat(document.GetPages().Select(page => page.Text));
            Assert.Contains("LangernameLangername", text);
            if (mitBelegnummer)
            {
                Assert.Contains("RE2026XRE2026X", text);
            }
        }
    }

    // --- Built figures ---------------------------------------------------------------------------

    private static XLWorkbook Workbook(Jahresdaten daten) => new(new MemoryStream(ExcelMappe.Auswertungen(daten)));

    private static Jahresdaten Daten(params UvaAuswertungView[] perioden) =>
        new(Kopf, false, Rechnung(), new Dictionary<Guid, string>(), perioden, new Dictionary<(Guid BuchungId, int Nr), PositionAngaben>(), Verzeichnis(null), []);

    private static EinnahmenAusgabenPostenView Posten(string partner, string belegnummer, decimal betrag) =>
        new(PostenQuelle.Buchung, KategorieKind.Ausgabe, Guid.NewGuid(), 1, null, new DateOnly(2026, 8, 1), new DateOnly(2026, 7, 30), belegnummer, partner, "Material", "Material", null, null, betrag, null, betrag, false, []);

    private static EinnahmenAusgabenView Rechnung(params EinnahmenAusgabenPostenView[] posten)
    {
        var summe = posten.Sum(entry => entry.Betrag);
        return new EinnahmenAusgabenView(
            2026,
            true,
            0m,
            summe,
            0m,
            -summe,
            [new EinnahmenAusgabenZeileView("Material", KategorieKind.Ausgabe, "Wareneinsatz und Material", "Material.", summe, posten, [])],
            [],
            [],
            [],
            [],
            [],
            new GewinnverteilungView(365, 365, false, [], [], null),
            new GrundfreibetragView(15m, 33000m, 0m, 0m),
            -summe,
            [],
            [],
            Vorsteuerabzug.Ja);
    }

    private static UvaZeitraumView Zeitraum(UvaZeitraum art, int nummer)
    {
        var zeitraum = Voranmeldungszeitraum.Create(2026, art, nummer);
        return new UvaZeitraumView(zeitraum.Kennung, art, nummer, zeitraum.Label, zeitraum.Von, zeitraum.Bis, zeitraum.Faelligkeit, UvaLage.Abgeschlossen, UvaZeitraumStatus.Offen, null, new UvaErgebnisView(UvaErgebnisArt.Guthaben, 0m), false, zeitraum.MeldbarAb);
    }

    /// <summary>A Kennzahl of Vorsteuer with one item per amount given.</summary>
    private static UvaKennzahlView Kennzahl(string nummer, decimal betrag, params decimal[] posten) =>
        new(
            nummer,
            UvaKennzahlRole.Vorsteuer,
            $"Vorsteuer {nummer}",
            "Vorsteuer.",
            betrag,
            null,
            [.. posten.Select((amount, index) => new UvaPostenView(Guid.NewGuid(), 1, new DateOnly(2026, 8, 1).AddDays(index), $"RE-{index}", "Elektro Probe", "Material", amount))],
            []);

    private static UvaAuswertungView Periode(UvaZeitraumView zeitraum, params UvaKennzahlView[] kennzahlen) =>
        new(zeitraum, Versteuerungsart.Istbesteuerung, "Regelwerk 2026", kennzahlen, zeitraum.Ergebnis, [], [], [], [], new UvaNochOffen(0, 0, [], []));

    private static AnlagenverzeichnisJahr Verzeichnis(Abschreibungsplan? plan)
    {
        var zeilen = plan is null ? [] : new[] { Eintrag(plan, plan.Input.NutzungsdauerJahre) };
        return new AnlagenverzeichnisJahr(2026, false, zeilen, AnlagenverzeichnisSummen.Von(2026, zeilen.Select(eintrag => eintrag.Zeile)), []);
    }

    private static AnlagenverzeichnisEintrag Eintrag(Abschreibungsplan plan, int nutzungsdauer) =>
        new(Guid.NewGuid(), "Trafostation", "Elektro Probe", plan.Input.Inbetriebnahme, nutzungsdauer, plan.ZeileIm(2026), plan.LetztesJahr, false, null, false);

    private static AnlageExport Anlage(Abschreibungsplan plan, int nutzungsdauer)
    {
        var eintrag = Eintrag(plan, nutzungsdauer);
        var input = new WirtschaftsgutInput("Trafostation", null, null, null, plan.Input.Inbetriebnahme, plan.Input.Anschaffungskosten, nutzungsdauer, null, null, null);
        var detail = new WirtschaftsgutDetail(
            new WirtschaftsgutStand(eintrag.Id, 0, input, null),
            null,
            null,
            null,
            null,
            new WirtschaftsgutPlan(2026, plan.Jahresbetrag, plan.HalbeAbschreibungImErstenJahr, plan.ErstesJahr, plan.LetztesJahr, false, plan.Jahre, plan.Jahre.Sum(jahr => jahr.Abschreibung), null, null, plan.ZeileIm(2026)));
        return new AnlageExport(eintrag, detail, "Elektro Probe, Werkstattgasse 2, 4600 Wels");
    }

    private static IXLRow Row(IXLWorksheet sheet, int column, string text) =>
        sheet.RowsUsed().FirstOrDefault(row => row.Cell(column).GetString() == text)
        ?? throw new AssertFailedException($"Sheet {sheet.Name} has no row with '{text}'.");

    private static decimal Amount(IXLCell cell) => MoneyRounding.ToCents((decimal)cell.Value.GetNumber());
}
