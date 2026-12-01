using System.Globalization;
using System.Reflection;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>A workbook in the folder that is not read, and why.</summary>
/// <param name="QuartalFehlt">An old .xls that names a quarter of the year for which no .xlsx was read: that quarter is missing.</param>
internal sealed record SkippedFile(string Datei, string Grund, int? QuartalFehlt = null);

internal sealed record YearResult(UebernahmeDatei Datei, IReadOnlyList<SkippedFile> Skipped);

/// <summary>The workbooks cannot be taken over as they are; nothing is written.</summary>
internal sealed class TakeoverException(string message) : Exception(message);

/// <summary>
/// Reads the quarterly workbooks of one year from a folder. Which quarter a workbook holds is
/// decided by its file name ("2.Quartal 26") and checked against the dates inside; the heading is
/// only checked. The one date column of the workbooks is the day of payment: the family books by
/// payment (Einnahmen-Ausgaben-Rechnung, Istbesteuerung), and the dates are those of the bank.
/// </summary>
internal static class YearReader
{
    public const string Datumsrolle = "Zahlungsdatum";

    /// <summary>Why an old binary workbook is not read: it is saved anew by hand first.</summary>
    public const string SaveAsXlsx = "old .xls format – bitte in Excel als .xlsx speichern";

    private static readonly string[] Extensions = [".xls", ".xlsx"];

    public static YearResult Read(string folder, int year, DateTimeOffset now)
    {
        if (!Regelwerke.Exists(year))
        {
            throw new ArgumentException($"There is no rule set for {year}; the tool reads {string.Join(", ", Regelwerke.Jahre)}.");
        }

        if (!Directory.Exists(folder))
        {
            throw new ArgumentException($"The folder '{folder}' does not exist.");
        }

        var regelwerk = Regelwerke.ForJahr(year);
        var skipped = new List<SkippedFile>();
        var workbooks = new List<(int Quartal, WorkbookContent Content, IReadOnlyList<SheetResult> Sheets)>();
        var files = Directory.EnumerateFiles(folder)
            .Where(path => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(path => !Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal))
            .Order(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            if (string.Equals(Path.GetExtension(path), ".xls", StringComparison.OrdinalIgnoreCase))
            {
                // Only .xlsx is read; an .xls next to the .xlsx of the same quarter is just the old copy.
                skipped.Add(new SkippedFile(name, SaveAsXlsx));
                continue;
            }

            if (SheetParser.QuarterIn(Path.GetFileNameWithoutExtension(path)) is not { } named)
            {
                skipped.Add(new SkippedFile(name, "the name names no quarter"));
                continue;
            }

            if (named.Jahr != year)
            {
                skipped.Add(new SkippedFile(name, named.Jahr is null ? "the name names no year" : $"the name names {named.Jahr}"));
                continue;
            }

            if (workbooks.Any(workbook => workbook.Quartal == named.Quartal))
            {
                throw new TakeoverException($"Two workbooks name quarter {named.Quartal} {year}: '{workbooks.First(workbook => workbook.Quartal == named.Quartal).Content.FileName}' and '{name}'.");
            }

            var content = WorkbookReader.Read(path);
            var sheets = content.Sheets.Select((sheet, index) => SheetParser.Parse(sheet, index, regelwerk)).ToList();
            workbooks.Add((named.Quartal, content, sheets));
        }

        // An .xls next to the .xlsx of its quarter is the old copy; an .xls alone means its quarter is missing from the file.
        for (var index = 0; index < skipped.Count; index++)
        {
            if (skipped[index].Grund == SaveAsXlsx
                && SheetParser.QuarterIn(Path.GetFileNameWithoutExtension(skipped[index].Datei)) is { } alt
                && alt.Jahr == year
                && workbooks.All(workbook => workbook.Quartal != alt.Quartal))
            {
                skipped[index] = skipped[index] with { QuartalFehlt = alt.Quartal };
            }
        }

        var quarters = workbooks.OrderBy(workbook => workbook.Quartal)
            .Select(workbook => Prepare(year, workbook.Quartal, workbook.Content, workbook.Sheets))
            .ToList();

        YearChecks.Run([.. quarters.SelectMany(quarter => quarter.Transactions)]);

        var datei = new UebernahmeDatei(
            UebernahmeDatei.FormatName,
            UebernahmeDatei.CurrentVersion,
            year,
            now,
            "hb-uebernahme " + (typeof(YearReader).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?"),
            Datumsrolle,
            [.. quarters.Select(Build)]);
        return new YearResult(datei, skipped);
    }

    private static Prepared Prepare(int year, int quartal, WorkbookContent content, IReadOnlyList<SheetResult> sheets)
    {
        var zeitraum = Voranmeldungszeitraum.Create(year, UvaZeitraum.Quartal, quartal);
        var transactions = sheets.SelectMany(sheet => sheet.Transactions).ToList();

        // The dates decide together with the name: a workbook whose rows lie mostly in another quarter is not guessed at.
        var byDates = transactions.Where(transaction => transaction.Abschnitt != Abschnitt.Eigenleistung && transaction.Datum.Year == year)
            .GroupBy(transaction => Voranmeldungszeitraum.Containing(transaction.Datum, UvaZeitraum.Quartal).Nummer)
            .Select(group => (Quartal: group.Key, Count: group.Count()))
            .ToList();
        if (byDates.Count > 0)
        {
            var most = byDates.Max(item => item.Count);
            if (byDates.Where(item => item.Count == most).All(item => item.Quartal != quartal))
            {
                var dated = byDates.First(item => item.Count == most).Quartal;
                throw new TakeoverException($"'{content.FileName}': the name says quarter {quartal}, but most dates inside lie in quarter {dated}. Rename the file or check the workbook.");
            }
        }

        foreach (var transaction in transactions)
        {
            transaction.Key = string.Create(CultureInfo.InvariantCulture, $"{zeitraum.Kennung}/{transaction.Quelle.Blatt}/{transaction.Quelle.Zeile}");
            if (!zeitraum.Contains(transaction.Datum))
            {
                transaction.Note(HinweisCode.DatumAusserhalbQuartal);
            }
        }

        var hinweise = new List<Hinweis>();
        Ueberschrift? ueberschrift = null;
        if (sheets.Select(sheet => sheet.Title).FirstOrDefault(title => title is not null) is { } title)
        {
            var passt = title.Quartal == quartal && (title.Jahr is null || title.Jahr == year);
            ueberschrift = new Ueberschrift(title.Quelle, title.Text, title.Quartal, title.Jahr, passt);
            if (!passt)
            {
                hinweise.Add(Hinweis.Of(HinweisCode.UeberschriftFalsch, [title.Quelle.ToString()]));
            }
        }
        else
        {
            hinweise.Add(Hinweis.Of(HinweisCode.UeberschriftFehlt));
        }

        return new Prepared(zeitraum, content, sheets, transactions, ueberschrift, hinweise);
    }

    private static UebernahmeQuartal Build(Prepared quarter)
    {
        var kontrollsummen = TotalsCheck.Compare(quarter.Transactions, [.. quarter.Sheets.SelectMany(sheet => sheet.Totals)]);
        var multipleSheets = quarter.Sheets.Count(sheet => sheet.Transactions.Count > 0) > 1;
        return new UebernahmeQuartal(
            quarter.Zeitraum.Nummer,
            quarter.Zeitraum.Kennung,
            quarter.Zeitraum.Von,
            quarter.Zeitraum.Bis,
            new Quelle(quarter.Content.FileName, quarter.Content.Sha256, [.. quarter.Content.Sheets.Where(sheet => sheet.Rows.Count > 0).Select(sheet => sheet.Name)]),
            quarter.Ueberschrift,
            [.. quarter.Transactions.Select(transaction => ToBuchung(transaction, quarter.Zeitraum, multipleSheets))],
            kontrollsummen,
            TotalsCheck.Sum(quarter.Transactions),
            [.. quarter.Sheets.SelectMany(sheet => sheet.Recognized)],
            [.. quarter.Sheets.SelectMany(sheet => sheet.Unmapped)],
            quarter.Sheets.Sum(sheet => sheet.BlankRows),
            quarter.Hinweise);
    }

    private static UebernahmeBuchung ToBuchung(RowTransaction transaction, Voranmeldungszeitraum zeitraum, bool multipleSheets)
    {
        var sheetPart = multipleSheets ? transaction.Quelle.Blatt + " " : string.Empty;
        var vorschlag = string.Create(CultureInfo.InvariantCulture, $"Übernahme {zeitraum.Nummer}/{zeitraum.Jahr} {sheetPart}Z{transaction.Quelle.Zeile}");
        var storno = transaction.StornoVon ?? transaction.StorniertDurch ?? transaction.Ersetzt ?? transaction.ErsetztDurch;
        return new UebernahmeBuchung(
            transaction.Key,
            transaction.Quelle,
            transaction.Abschnitt,
            transaction.Anlage,
            transaction.Art,
            transaction.PartnerName is null ? null : new Partner(transaction.PartnerName, transaction.PartnerKey!),
            Belegnummer: null,
            vorschlag.Length <= 40 ? vorschlag : vorschlag[..40],
            transaction.Datum,
            BelegdatumAusZahlungsdatum: true,
            transaction.Leistung?.Bis,
            transaction.Leistung,
            transaction.Datum,
            transaction.Notiz,
            [new UebernahmePosition(
                transaction.Text,
                transaction.Steuerschluessel,
                transaction.Netto,
                transaction.Umsatzsteuer,
                transaction.Netto + transaction.Umsatzsteuer,
                transaction.Satz,
                transaction.UmsatzsteuerGerechnet,
                transaction.BruttoLautMappe)],
            storno is null ? null : new StornoBezug(transaction.StornoVon, transaction.StorniertDurch, transaction.Ersetzt, transaction.ErsetztDurch),
            [.. transaction.Hinweise]);
    }

    private sealed record Prepared(
        Voranmeldungszeitraum Zeitraum,
        WorkbookContent Content,
        IReadOnlyList<SheetResult> Sheets,
        List<RowTransaction> Transactions,
        Ueberschrift? Ueberschrift,
        List<Hinweis> Hinweise);
}
