using System.Globalization;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// The report on the console. By default it shows counts, sums and row references only, never
/// names or texts from the workbooks: the console may be visible to others. <c>--details</c> adds
/// every transaction and the contents of every row that was not mapped.
/// </summary>
internal static class ConsoleReport
{
    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    public static bool HasFindings(YearResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Skipped.Any(file => file.QuartalFehlt is not null)
            || result.Datei.Quartale.Any(quarter => quarter.NichtZugeordnet.Count > 0 || quarter.Kontrollsummen.Any(total => total.Stimmt == false));
    }

    public static void Write(YearResult result, TextWriter output, bool details)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(output);
        var datei = result.Datei;
        foreach (var file in result.Skipped)
        {
            output.WriteLine($"Skipped   {file.Datei}: {file.Grund}");
        }

        foreach (var file in result.Skipped.Where(file => file.QuartalFehlt is not null))
        {
            output.WriteLine($"MISSING   Q{file.QuartalFehlt} {datei.Jahr}: only the old {file.Datei} is there, so this quarter is NOT in the transfer file. Bitte in Excel als .xlsx speichern und noch einmal lesen.");
        }

        foreach (var quarter in datei.Quartale)
        {
            output.WriteLine();
            WriteQuarter(quarter, output, details);
        }

        output.WriteLine();
        var transactions = datei.Quartale.Sum(quarter => quarter.Buchungen.Count);
        var unmapped = datei.Quartale.Sum(quarter => quarter.NichtZugeordnet.Count);
        var totals = datei.Quartale.SelectMany(quarter => quarter.Kontrollsummen).ToList();
        var compared = totals.Count(total => total.Stimmt is not null);
        var differing = totals.Count(total => total.Stimmt == false);
        output.WriteLine(
            $"Result    {datei.Jahr}: {datei.Quartale.Count} quarters ({string.Join(", ", datei.Quartale.Select(quarter => "Q" + quarter.Quartal))}), "
            + $"{transactions} transactions, {unmapped} rows not mapped, "
            + (differing == 0 ? $"all {compared} compared totals match." : $"{differing} of {compared} compared totals differ."));
    }

    private static void WriteQuarter(UebernahmeQuartal quarter, TextWriter output, bool details)
    {
        var summen = quarter.Berechnet;
        var recognised = quarter.ErkannteZeilen.Count;
        var rows = summen.Buchungen + recognised + quarter.NichtZugeordnet.Count + quarter.LeereZeilen;
        output.WriteLine($"{quarter.Zeitraum}   {quarter.Quelle.Datei}   sheets: {string.Join(", ", quarter.Quelle.Blaetter)}");
        if (quarter.Ueberschrift is { } heading)
        {
            var named = heading.Quartal is null ? "no quarter" : $"Q{heading.Quartal} {heading.Jahr?.ToString(CultureInfo.InvariantCulture) ?? "(no year)"}";
            output.WriteLine($"  Heading       {heading.Quelle} names {named}: {(heading.PasstZurDatei ? "matches" : "DOES NOT MATCH file name and dates")}");
        }
        else
        {
            output.WriteLine("  Heading       none found");
        }

        output.WriteLine($"  Rows          {rows}: {summen.Buchungen} transactions, {recognised} recognised, {quarter.NichtZugeordnet.Count} not mapped, {quarter.LeereZeilen} blank");
        output.WriteLine($"  Transactions  {summen.Einnahmen} Einnahmen, {summen.Ausgaben} Ausgaben, {summen.Eigenleistungen} Eigenleistung");
        output.WriteLine($"  Computed      Einnahmen netto {Money(summen.EinnahmenNetto)} | Ausgaben netto {Money(summen.AusgabenNetto)} | Vorsteuer {Money(summen.Vorsteuer)} | Eigenleistung {Money(summen.EigenleistungNetto)}");

        output.WriteLine("  Totals of the workbook");
        if (quarter.Kontrollsummen.Count == 0)
        {
            output.WriteLine("    none found");
        }

        foreach (var total in quarter.Kontrollsummen)
        {
            var verdict = total.Stimmt switch
            {
                true => "ok",
                false => $"DIFFERS by {Money(total.Differenz!.Value)}",
                null => "not compared",
            };
            var art = total.Art == Summenart.Quartalssumme ? "quarter total" : "sub-total";
            var label = details && total.Bezeichnung is not null ? $" \"{total.Bezeichnung}\"" : string.Empty;
            output.WriteLine($"    {total.Quelle.Blatt}!{total.Zelle,-6} {total.Bedeutung,-15} {art,-14} workbook {Money(total.Wert),12}  computed {(total.Berechnet is { } berechnet ? Money(berechnet) : "-"),12}  {verdict}{label}");
            foreach (var hint in total.Hinweise.Where(hint => hint.Code != HinweisCode.SummeWeichtAb))
            {
                output.WriteLine($"      {hint.Code}{Refs(hint.Bezug)}");
            }
        }

        if (quarter.NichtZugeordnet.Count == 0)
        {
            output.WriteLine("  Not mapped    none");
        }
        else
        {
            output.WriteLine("  Not mapped");
            foreach (var group in quarter.NichtZugeordnet.GroupBy(row => row.Grund))
            {
                output.WriteLine($"    {group.Key} ({group.Count()}): {string.Join(", ", group.Select(row => row.Quelle.ToString()))}");
                if (details)
                {
                    foreach (var row in group)
                    {
                        output.WriteLine($"      {row.Quelle}: {string.Join("  ", row.Zellen.Select(cell => $"{cell.Key}={cell.Value}"))}");
                    }
                }
            }
        }

        WriteHints(quarter, output);
        if (details)
        {
            output.WriteLine("  Transactions (details)");
            foreach (var buchung in quarter.Buchungen)
            {
                var position = buchung.Positionen[0];
                var leistung = buchung.Leistungszeitraum is { } period ? $" Leistung {period.Von:yyyy-MM}..{period.Bis:yyyy-MM}" : string.Empty;
                output.WriteLine(
                    $"    {buchung.Quelle,-14} {buchung.Zahlungsdatum:yyyy-MM-dd} {buchung.Art,-8} {position.Steuerschluessel ?? "?",-5} "
                    + $"netto {Money(position.Netto),10} USt {Money(position.Umsatzsteuer),8}  {buchung.Partner?.Name ?? "-"} | {position.Bezeichnung ?? "-"}{leistung}"
                    + (buchung.Anlage is null ? string.Empty : $" [{buchung.Anlage}]"));
            }
        }
    }

    private static void WriteHints(UebernahmeQuartal quarter, TextWriter output)
    {
        var all = quarter.Hinweise.Select(hint => (hint, Where: hint.Bezug is { Count: > 0 } refs ? string.Join(", ", refs) : quarter.Zeitraum))
            .Concat(quarter.Buchungen.SelectMany(buchung => buchung.Hinweise.Select(hint => (hint, Where: buchung.Quelle.ToString()))))
            .ToList();
        if (all.Count == 0)
        {
            output.WriteLine("  Notes         none");
            return;
        }

        output.WriteLine("  Notes");
        foreach (var stufe in new[] { Stufe.Pruefen, Stufe.Info })
        {
            foreach (var group in all.Where(item => item.hint.Stufe == stufe).GroupBy(item => item.hint.Code))
            {
                output.WriteLine($"    {(stufe == Stufe.Pruefen ? "check" : "info "),-5} {group.Key} ({group.Count()}): {string.Join(", ", group.Select(item => item.Where).Distinct())}");
            }
        }
    }

    private static string Refs(IReadOnlyList<string>? refs) => refs is { Count: > 0 } ? ": " + string.Join(", ", refs) : string.Empty;

    private static string Money(decimal amount) => amount.ToString("N2", Austrian);
}
