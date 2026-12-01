using ClosedXML.Excel;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>A Buchung of the year with the paths of its Belege in the Mappe, relative to the index.</summary>
/// <param name="BelegErwartet">False for a Storno, which is proved by the Beleg of what it cancels.</param>
internal sealed record IndexBuchung(BuchungView Buchung, IReadOnlyList<string> Dateien, bool BelegErwartet);

/// <summary>A Beleg of the year that proves no confirmed Buchung yet, with its path in the Mappe and where it waits.</summary>
/// <param name="Wartet">„in der Belegprüfung“, or „an einem Vorschlag im Eingang“ for one laid to a Vorschlag.</param>
internal sealed record IndexBeleg(string Datei, DateTimeOffset EingegangenAm, string? FileName, Herkunft Herkunft, string Wartet);

/// <summary>
/// The index of a Jahresmappe: every Buchung of the year with the files of its Belege (linked, so
/// that a click in Excel opens the Beleg next to it), the Buchungen without a Beleg marked, and the
/// Belege that wait without a Buchung.
/// </summary>
internal static class Belegverzeichnis
{
    public const string BlattBuchungen = "Buchungen";
    public const string BlattOhneBuchung = "Belege ohne Buchung";

    public static byte[] Erstellen(ExportKopf kopf, IReadOnlyList<IndexBuchung> buchungen, IReadOnlyList<IndexBeleg> ohneBuchung, int verworfen)
    {
        using var workbook = new XLWorkbook();
        ExcelMappe.Eigenschaften(workbook, kopf, $"Belegverzeichnis {kopf.Jahr}");

        var blatt = new ExcelBlatt(
            workbook.AddWorksheet(BlattBuchungen),
            ("Stichtag", 11),
            ("Belegdatum", 11),
            ("Beleg-Nr.", 16),
            ("Partner", 28),
            ("Art", 10),
            ("Status", 16),
            ("Beleg-Dateien in dieser Mappe", 58),
            ("Hinweis", 30));
        var fehlend = buchungen.Count(buchung => buchung.BelegErwartet && buchung.Dateien.Count == 0);
        blatt.Kopf(
            $"Belegverzeichnis {kopf.Jahr}",
            kopf,
            $"{ExportText.Anzahl(buchungen.Count, "Buchung", "Buchungen")}, davon {ExportText.Anzahl(fehlend, "ohne Beleg", "ohne Beleg")}; {ExportText.Anzahl(ohneBuchung.Count, "Beleg", "Belege")} ohne Buchung (eigenes Blatt).",
            verworfen > 0 ? $"{ExportText.Anzahl(verworfen, "verworfener Beleg ist", "verworfene Belege sind")} nicht in der Mappe." : string.Empty);
        blatt.Leerzeile();
        var kopfzeile = blatt.Spaltenkopf();
        blatt.Sheet.Column(7).Style.Alignment.WrapText = true;
        foreach (var eintrag in buchungen)
        {
            var buchung = eintrag.Buchung;
            blatt.Datum(1, buchung.Stichtag);
            blatt.Datum(2, buchung.Belegdatum);
            blatt.Text(3, buchung.Belegnummer);
            blatt.Text(4, buchung.PartnerName);
            blatt.Text(5, ExportText.Art(buchung.Art));
            blatt.Text(6, ExportText.Status(buchung.Status));
            if (eintrag.Dateien.Count > 0)
            {
                var cell = blatt.Cell(7);
                cell.Value = string.Join('\n', eintrag.Dateien);
                cell.Style.Alignment.WrapText = true;

                // Excel opens the first file with a click; the folder lies next to this index.
                cell.SetHyperlink(new XLHyperlink(new Uri(eintrag.Dateien[0], UriKind.Relative)));
            }

            var hinweise = new List<string>();
            if (eintrag.BelegErwartet && eintrag.Dateien.Count == 0)
            {
                hinweise.Add("ohne Beleg");
            }

            if (buchung.Original is { } original)
            {
                hinweise.Add($"Storno von {original.Belegnummer}");
            }

            if (buchung.StichtagVorlaeufig)
            {
                hinweise.Add("noch nicht bezahlt");
            }

            blatt.Text(8, string.Join("; ", hinweise), fett: eintrag.BelegErwartet && eintrag.Dateien.Count == 0);
            blatt.Weiter();
        }

        blatt.Druck(kopf, $"Belegverzeichnis {kopf.Jahr}", quer: true, kopfzeile);

        var ohne = new ExcelBlatt(
            workbook.AddWorksheet(BlattOhneBuchung),
            ("Eingegangen am", 14),
            ("Datei in dieser Mappe", 58),
            ("Ursprünglicher Dateiname", 36),
            ("Herkunft", 12),
            ("Wartet", 30));
        ohne.Kopf($"Belege ohne Buchung {kopf.Jahr}", kopf, "Diese Belege sind im Jahr eingegangen und noch keiner bestätigten Buchung zugeordnet. Die Spalte „Wartet“ sagt, wo: in der Belegprüfung, oder an einem Vorschlag im Eingang, der noch bestätigt werden muss.");
        ohne.Leerzeile();
        var ohneKopf = ohne.Spaltenkopf();
        foreach (var beleg in ohneBuchung)
        {
            ohne.Zeitpunkt(1, Buchhaltung.BuchungenQuery.InAustria(beleg.EingegangenAm));
            ohne.Text(2, beleg.Datei);
            ohne.Cell(2).SetHyperlink(new XLHyperlink(new Uri(beleg.Datei, UriKind.Relative)));
            ohne.Text(3, beleg.FileName);
            ohne.Text(4, beleg.Herkunft.ToString());
            ohne.Text(5, beleg.Wartet);
            ohne.Weiter();
        }

        ohne.Druck(kopf, $"Belege ohne Buchung {kopf.Jahr}", quer: true, ohneKopf);
        return ExcelMappe.Speichern(workbook);
    }
}
