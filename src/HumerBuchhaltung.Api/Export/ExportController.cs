using System.Globalization;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Export;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Export;

/// <summary>
/// The evaluations of a Mandant as files: the workbook of a year, a PDF per evaluation, and the
/// Jahresmappe with every Beleg. Downloads only; every answer is an attachment that no cache keeps
/// (<see cref="SecurityHeaders"/>), named with the Mandant and the year.
/// </summary>
[Route(MandantRoute + "/export")]
public sealed class ExportController(IExportService export, IJahresmappeService jahresmappe) : MandantScopedController
{
    private const int MinJahr = 2000;
    private const int MaxJahr = 2100;

    private static readonly NumberFormatInfo Austrian = new() { NumberGroupSeparator = "." };

    [HttpGet("excel", Name = "ExportExcel")]
    [EndpointSummary("Downloads the workbook of a year: cover sheet, Einnahmen-Ausgaben-Rechnung (optionally with the justifications), one sheet per UVA period, Anlagenverzeichnis.")]
    public async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> ExcelAsync(
        [FromQuery] int? jahr,
        [FromQuery] bool? begruendungen,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? Datei(await export.ExcelAsync(Anfrage(year, begruendungen), cancellationToken), year)
            : InvalidJahr();

    [HttpGet("pdf/einnahmen-ausgaben", Name = "ExportEinnahmenAusgabenPdf")]
    [EndpointSummary("Downloads the Einnahmen-Ausgaben-Rechnung of a year as PDF, optionally with the justification beside each expense.")]
    public async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> EinnahmenAusgabenPdfAsync(
        [FromQuery] int? jahr,
        [FromQuery] bool? begruendungen,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? Datei(await export.EinnahmenAusgabenPdfAsync(Anfrage(year, begruendungen), cancellationToken), year)
            : InvalidJahr();

    [HttpGet("pdf/uva", Name = "ExportUvaPdf")]
    [EndpointSummary("Downloads the UVA of one period as PDF; a reported period with the figures as reported.")]
    public async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> UvaPdfAsync(
        [FromQuery] int? jahr,
        [FromQuery] string? zeitraum,
        CancellationToken cancellationToken)
    {
        if (jahr is not ({ } year and >= MinJahr and <= MaxJahr))
        {
            return InvalidJahr();
        }

        if (string.IsNullOrWhiteSpace(zeitraum))
        {
            return InvalidInput.Field("zeitraum", "Bitte einen Voranmeldungszeitraum wählen.");
        }

        return Datei(await export.UvaPdfAsync(Anfrage(year, false), zeitraum, cancellationToken), year);
    }

    [HttpGet("pdf/anlagenverzeichnis", Name = "ExportAnlagenverzeichnisPdf")]
    [EndpointSummary("Downloads the Anlagenverzeichnis of a year as PDF, with the depreciation plan of each Wirtschaftsgut as an annex.")]
    public async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> AnlagenverzeichnisPdfAsync(
        [FromQuery] int? jahr,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? Datei(await export.AnlagenverzeichnisPdfAsync(Anfrage(year, false), cancellationToken), year)
            : InvalidJahr();

    [HttpGet("pdf/veranlagung", Name = "ExportVeranlagungPdf")]
    [EndpointSummary("Downloads the Ausfüllhilfe of the Arbeitnehmerveranlagung of a year as PDF: Kennzahlen, Herleitung with Belege, Lohnzettel, Telearbeit and furniture, deadlines and hints.")]
    public async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> VeranlagungPdfAsync(
        [FromQuery] int? jahr,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? Datei(await export.VeranlagungPdfAsync(Anfrage(year, false), cancellationToken), year)
            : InvalidJahr();

    [HttpGet("jahresmappe/umfang", Name = "GetJahresmappeUmfang")]
    [EndpointSummary("Returns what the Jahresmappe of a year would contain: Buchungen, Belege, those without Beleg or Buchung, the size, and whether it is within the limits.")]
    public async Task<Results<Ok<JahresmappeUmfang>, ValidationProblem, ProblemHttpResult>> UmfangAsync(
        [FromQuery] int? jahr,
        CancellationToken cancellationToken)
    {
        if (jahr is not ({ } year and >= MinJahr and <= MaxJahr))
        {
            return InvalidJahr();
        }

        return await jahresmappe.UmfangAsync(year, cancellationToken) is { } umfang ? TypedResults.Ok(umfang) : KeinRegelwerk(year);
    }

    /// <remarks>
    /// The archive is written to the response while it is built (<see cref="IJahresmappe.WriteAsync"/>).
    /// Once it has begun, a failure can no longer become an error answer; the connection is then cut,
    /// so that the browser reports a failed download instead of keeping a cut-off archive as complete.
    /// </remarks>
    [HttpGet("jahresmappe", Name = "ExportJahresmappe")]
    [EndpointSummary("Downloads the Jahresmappe of a year as ZIP: the evaluations as Excel and PDF, every Beleg by quarter, and an index of every Buchung with its Belege. Streamed.")]
    public async Task<Results<PushStreamHttpResult, ValidationProblem, ProblemHttpResult>> JahresmappeAsync(
        [FromQuery] int? jahr,
        [FromQuery] bool? begruendungen,
        CancellationToken cancellationToken)
    {
        if (jahr is not ({ } year and >= MinJahr and <= MaxJahr))
        {
            return InvalidJahr();
        }

        var result = await jahresmappe.PrepareAsync(Anfrage(year, begruendungen), cancellationToken);
        if (result.Mappe is not { } mappe)
        {
            return Problem(result.Failure!.Value, year, result.Umfang);
        }

        // Ends the one Mappe this person may have running once the response is over, however it ends.
        Response.RegisterForDisposeAsync(mappe);
        Attachment(mappe.FileName);
        return TypedResults.Stream(
            async stream =>
            {
                try
                {
                    await mappe.WriteAsync(stream, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The browser went away; there is nobody left to answer.
                }
                catch
                {
                    HttpContext.Abort();
                    throw;
                }
            },
            "application/zip");
    }

    private static ExportAnfrage Anfrage(int jahr, bool? begruendungen) => new(jahr, begruendungen == true, AppVersion.Current);

    private Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult> Datei(ExportResult result, int jahr)
    {
        if (result.Datei is not { } datei)
        {
            return Problem(result.Failure!.Value, jahr, umfang: null);
        }

        Attachment(datei.FileName);
        return TypedResults.File(datei.Content, datei.ContentType);
    }

    /// <summary>
    /// Saved, never shown in place: the full name in <c>filename*</c> (UTF-8), and the same name with
    /// umlauts spelt out in the plain <c>filename</c> for programs that know only that.
    /// </summary>
    private void Attachment(string fileName)
    {
        var disposition = new ContentDispositionHeaderValue("attachment")
        {
            FileName = ExportDateinamen.Ascii(fileName),
            FileNameStar = fileName,
        };
        Response.Headers.ContentDisposition = disposition.ToString();
    }

    private static string Zahl(long value) => value.ToString("#,##0", Austrian);

    private static string Groesse(long bytes) =>
        bytes >= 1024 * 1024 ? $"{Zahl(bytes / (1024 * 1024))} MB" : $"{Zahl(Math.Max(1, bytes / 1024))} KB";

    private static ValidationProblem InvalidJahr() => InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");

    private static ProblemHttpResult KeinRegelwerk(int jahr) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Kein Regelwerk",
            detail: $"Für {jahr} gibt es noch kein Regelwerk. Exportieren lässt sich das Jahr, sobald die Regeln dafür feststehen.");

    private static ProblemHttpResult Problem(ExportFailure failure, int jahr, JahresmappeUmfang? umfang) => failure switch
    {
        ExportFailure.KeinRegelwerk => KeinRegelwerk(jahr),
        ExportFailure.ZeitraumNotFound => TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Zeitraum nicht gefunden",
            detail: $"Diesen Voranmeldungszeitraum gibt es für diesen Mandanten {jahr} nicht. Bitte einen Zeitraum aus der Liste wählen."),
        ExportFailure.ZuGross => TypedResults.Problem(
            statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Zu groß für eine Mappe",
            detail: $"Die Jahresmappe hätte {Zahl(umfang?.Belege ?? 0)} Belege mit {Groesse(umfang?.Bytes ?? 0)}; eine Mappe fasst höchstens {Zahl(umfang?.MaxBelege ?? 0)} Belege und {Groesse(umfang?.MaxBytes ?? 0)}. " +
                "Bitte die Auswertungen einzeln als Excel oder PDF herunterladen; jeder Beleg lässt sich bei seiner Buchung oder in der Belegprüfung einzeln speichern."),
        ExportFailure.LaeuftSchon => TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Läuft schon",
            detail: "Für Sie wird gerade schon eine Jahresmappe erstellt. Bitte warten, bis dieser Download fertig ist, und es dann noch einmal versuchen."),
        _ => throw UnexpectedOutcome.Of(failure),
    };
}
