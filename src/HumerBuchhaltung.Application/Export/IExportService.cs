namespace HumerBuchhaltung.Application.Export;

/// <summary>
/// What is exported and how: the year, whether the justification of each expense goes along
/// (requirement: the column appears only when wanted), and the version of the application, which
/// the cover sheet names so that a file can be traced back to the program that wrote it.
/// </summary>
public sealed record ExportAnfrage(int Jahr, bool Begruendungen, string Anwendungsversion);

/// <summary>A finished file: its name as offered for saving, its type and its content.</summary>
public sealed record ExportDatei(string FileName, string ContentType, byte[] Content);

public enum ExportFailure
{
    /// <summary>There is no rule set for the year, so nothing can be evaluated.</summary>
    KeinRegelwerk,

    /// <summary>The Mandant has no such Voranmeldungszeitraum.</summary>
    ZeitraumNotFound,

    /// <summary>The Jahresmappe would exceed the limits of <see cref="JahresmappeGrenzen"/>.</summary>
    ZuGross,

    /// <summary>A Jahresmappe of the same person is still being written; one at a time.</summary>
    LaeuftSchon,
}

public sealed record ExportResult(ExportDatei? Datei, ExportFailure? Failure)
{
    public static ExportResult Ok(ExportDatei datei) => new(datei, null);

    public static ExportResult Failed(ExportFailure failure) => new(null, failure);
}

/// <summary>
/// The evaluations of the Mandant open in the current request as files to keep or hand on: one
/// Excel workbook per year in the familiar layout, and one PDF per evaluation. Every figure is the
/// one the evaluation services give at this moment; nothing is calculated here.
/// </summary>
public interface IExportService
{
    /// <summary>
    /// The workbook of the year: cover sheet, Einnahmen-Ausgaben-Rechnung (with a sheet of the
    /// justifications when asked), one sheet per Voranmeldungszeitraum that has begun, and the
    /// Anlagenverzeichnis.
    /// </summary>
    Task<ExportResult> ExcelAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);

    /// <summary>The Einnahmen-Ausgaben-Rechnung as PDF; with the justification beside each expense when asked.</summary>
    Task<ExportResult> EinnahmenAusgabenPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);

    /// <summary>The UVA of one period (<c>2026-Q3</c>, <c>2026-07</c>) as PDF; a reported one with the figures as reported.</summary>
    Task<ExportResult> UvaPdfAsync(ExportAnfrage anfrage, string zeitraum, CancellationToken cancellationToken);

    /// <summary>The Anlagenverzeichnis of the year as PDF, with the depreciation plan of each Wirtschaftsgut as an annex.</summary>
    Task<ExportResult> AnlagenverzeichnisPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);

    /// <summary>The Ausfüllhilfe of the Arbeitnehmerveranlagung of the year as PDF (<see cref="Veranlagung.IVeranlagungService.GetAsync"/>).</summary>
    Task<ExportResult> VeranlagungPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken);
}
