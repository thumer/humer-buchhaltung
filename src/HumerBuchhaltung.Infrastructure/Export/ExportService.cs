using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Export;
using HumerBuchhaltung.Application.Uva;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <remarks>
/// Reads the figures from the evaluation services (<see cref="JahresdatenLeser"/>) and lays them out
/// (<see cref="ExcelMappe"/>, <see cref="PdfAuswertungen"/>). A file of a year is a few hundred
/// kilobytes and is built in memory; only the Jahresmappe with its Belege is streamed.
/// </remarks>
internal sealed partial class ExportService(
    JahresdatenLeser leser,
    IUvaService uva,
    IAnlagenverzeichnisService anlagenverzeichnis,
    Application.Veranlagung.IVeranlagungService veranlagung,
    IActorProvider actors,
    ILogger<ExportService> logger) : IExportService
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Pdf = "application/pdf";

    public async Task<ExportResult> ExcelAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (await leser.LoadAsync(anfrage, cancellationToken) is not { } daten)
        {
            return ExportResult.Failed(ExportFailure.KeinRegelwerk);
        }

        return Fertig("Excel", anfrage.Jahr, new ExportDatei(Dateiname(daten.Kopf, "Auswertungen", ".xlsx"), Xlsx, ExcelMappe.Auswertungen(daten)));
    }

    public async Task<ExportResult> EinnahmenAusgabenPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (await leser.RechnungAsync(anfrage, cancellationToken) is not { } teil)
        {
            return ExportResult.Failed(ExportFailure.KeinRegelwerk);
        }

        var kopf = await leser.KopfAsync(anfrage, cancellationToken);
        var pdf = PdfAuswertungen.EinnahmenAusgaben(kopf, teil.Rechnung, anfrage.Begruendungen, posten => Begruendung(teil.Begruendungen, posten.BuchungId ?? posten.WirtschaftsgutId));
        var name = Dateiname(kopf, anfrage.Begruendungen ? "Einnahmen-Ausgaben-Rechnung mit Begründungen" : "Einnahmen-Ausgaben-Rechnung", ".pdf");
        return Fertig("PDF Einnahmen-Ausgaben-Rechnung", anfrage.Jahr, new ExportDatei(name, Pdf, pdf));
    }

    public async Task<ExportResult> UvaPdfAsync(ExportAnfrage anfrage, string zeitraum, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (await uva.GetAsync(zeitraum, cancellationToken) is not { } periode || periode.Zeitraum.Von.Year != anfrage.Jahr)
        {
            return ExportResult.Failed(ExportFailure.ZeitraumNotFound);
        }

        var kopf = await leser.KopfAsync(anfrage, cancellationToken);
        var pdf = PdfAuswertungen.Uva(kopf, periode, await leser.PositionenAsync(anfrage.Jahr, cancellationToken));
        var name = ExportDateinamen.Windows($"{kopf.Dateiname} UVA {periode.Zeitraum.Bezeichnung}.pdf");
        return Fertig("PDF UVA", anfrage.Jahr, new ExportDatei(name, Pdf, pdf));
    }

    public async Task<ExportResult> AnlagenverzeichnisPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var register = await anlagenverzeichnis.GetVerzeichnisAsync(anfrage.Jahr, cancellationToken);
        if (register.Value is not { } verzeichnis)
        {
            return ExportResult.Failed(ExportFailure.KeinRegelwerk);
        }

        var kopf = await leser.KopfAsync(anfrage, cancellationToken);
        var pdf = PdfAuswertungen.Anlagenverzeichnis(kopf, verzeichnis, await leser.AnlagenAsync(verzeichnis, anfrage.Jahr, cancellationToken));
        return Fertig("PDF Anlagenverzeichnis", anfrage.Jahr, new ExportDatei(Dateiname(kopf, "Anlagenverzeichnis", ".pdf"), Pdf, pdf));
    }

    public async Task<ExportResult> VeranlagungPdfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (await veranlagung.GetAsync(anfrage.Jahr, cancellationToken) is not { RegelnVorhanden: true } view)
        {
            return ExportResult.Failed(ExportFailure.KeinRegelwerk);
        }

        var kopf = await leser.KopfAsync(anfrage, cancellationToken);
        var pdf = PdfVeranlagung.Ausfuellhilfe(kopf, view);
        return Fertig("PDF Arbeitnehmerveranlagung", anfrage.Jahr, new ExportDatei(Dateiname(kopf, "Arbeitnehmerveranlagung Ausfüllhilfe", ".pdf"), Pdf, pdf));
    }

    /// <summary>„Sonnenstrom Muster GesbR 2026 Anlagenverzeichnis.pdf“: Mandant and year first, so that the files of a year lie together.</summary>
    internal static string Dateiname(ExportKopf kopf, string was, string endung) =>
        ExportDateinamen.Windows($"{kopf.Dateiname} {kopf.Jahr} {was}{endung}");

    private static string Begruendung(IReadOnlyDictionary<Guid, string> begruendungen, Guid? id) =>
        id is { } key && begruendungen.TryGetValue(key, out var text) ? text : string.Empty;

    private ExportResult Fertig(string art, int jahr, ExportDatei datei)
    {
        LogExported(logger, art, jahr, datei.Content.Length, actors.Current.Id);
        return ExportResult.Ok(datei);
    }

    // Log lines carry the kind of export, the year, the size and the ID of the person; never a name or a figure.
    [LoggerMessage(Level = LogLevel.Information, Message = "Export {Art} of {Jahr} written for {ActorId} ({Bytes} bytes).")]
    private static partial void LogExported(ILogger logger, string art, int jahr, int bytes, Guid? actorId);
}
