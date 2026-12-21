using System.Globalization;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Rechnungen;

/// <summary>
/// The outgoing invoices of a Mandant: drafts, issuing with number, Buchung and PDF, payment, Stornorechnung, invoices taken
/// over from before, open invoices with a reminder, and the Kleinunternehmer counter.
/// </summary>
[Route(MandantRoute + "/rechnungen")]
public sealed class RechnungenController(IRechnungService rechnungen) : MandantScopedController
{
    [HttpGet(Name = "ListRechnungen")]
    [EndpointSummary("Lists the invoices of a year (by number or date), newest first, and every draft with what it still lacks.")]
    public async Task<Results<Ok<IReadOnlyList<RechnungView>>, ValidationProblem>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await rechnungen.ListAsync(year, cancellationToken) is { } liste
            ? TypedResults.Ok(liste)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{id:guid}", Name = "GetRechnung")]
    [EndpointSummary("Returns one invoice; a draft as if issued on datum (default today): its figures, the number it would get and what it still lacks.")]
    public async Task<Results<Ok<RechnungView>, ProblemHttpResult>> GetAsync(Guid id, [FromQuery] DateOnly? datum, CancellationToken cancellationToken) =>
        await rechnungen.GetAsync(id, datum, cancellationToken) is { } rechnung ? TypedResults.Ok(rechnung) : Unbekannt();

    [HttpPost(Name = "CreateRechnung")]
    [EndpointSummary("Creates a draft; lines with a Vermittlungsfall take its commission and order details.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> CreateAsync([FromBody] RechnungEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.CreateAsync(eingabe, cancellationToken));

    /// <remarks>A POST because the draft travels in the body; nothing is stored.</remarks>
    [HttpPost("vorschau", Name = "PreviewRechnung")]
    [EndpointSummary("Shows a draft as it would be with the input if issued on datum (default today): lines, figures, what it lacks and its number; stores nothing.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> VorschauAsync([FromBody] RechnungEingabe eingabe, [FromQuery] DateOnly? datum, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.VorschauAsync(eingabe, datum, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateRechnung")]
    [EndpointSummary("Changes a draft based on the version read; an issued invoice never changes.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(Guid id, [FromBody] RechnungEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.UpdateAsync(id, eingabe, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteRechnung")]
    [EndpointSummary("Deletes a draft and returns it; an issued invoice stays.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.DeleteAsync(id, version, cancellationToken));

    [HttpPost("{id:guid}/ausstellen", Name = "AusstellenRechnung")]
    [EndpointSummary("Issues a draft: next number of its year, Einnahme-Buchung and PDF as its Beleg, confirmed by the signed-in person.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> AusstellenAsync(Guid id, [FromBody] AusstellenEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.AusstellenAsync(id, eingabe, cancellationToken));

    [HttpPut("{id:guid}/zahlung", Name = "ConfirmRechnungZahlung")]
    [EndpointSummary("Confirms that the full amount was paid (for a Stornorechnung: paid back) and records it on the Buchung.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> ZahlungAsync(Guid id, [FromBody] ZahlungEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.ZahlungAsync(id, eingabe, cancellationToken));

    [HttpDelete("{id:guid}/zahlung", Name = "DeleteRechnungZahlung")]
    [EndpointSummary("Takes a confirmed payment back while its year is not closed, also when its period is reported.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> ZahlungZuruecknehmenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.ZahlungZuruecknehmenAsync(id, version, cancellationToken));

    [HttpPost("{id:guid}/storno", Name = "StornoRechnung")]
    [EndpointSummary("Cancels an issued invoice with a Stornorechnung of its own number; optionally prepares a corrected draft.")]
    public async Task<Results<Ok<StornoErgebnis>, ValidationProblem, ProblemHttpResult>> StornoAsync(Guid id, [FromBody] RechnungStornoEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.StornoAsync(id, eingabe, cancellationToken));

    /// <remarks>Shown inside the application like a Beleg (<see cref="SecurityHeaders.ForStoredDocument"/>).</remarks>
    [HttpGet("{id:guid}/pdf", Name = "GetRechnungPdf")]
    [EndpointSummary("Streams the PDF of an issued invoice, to show it (inline) or, with download=true, to save it.")]
    public async Task<IResult> PdfAsync(Guid id, bool? download, CancellationToken cancellationToken)
    {
        if (await rechnungen.PdfAsync(id, cancellationToken) is not { } datei)
        {
            return Unbekannt();
        }

        SecurityHeaders.ForStoredDocument(Response);
        return Datei(datei, download == true);
    }

    /// <remarks>
    /// Shown like the PDF of an issued invoice (<see cref="SecurityHeaders.ForStoredDocument"/>); never cached, like every
    /// answer under /api. A GET because it stores nothing: no number, no Buchung, no Beleg, no entry in the change log.
    /// </remarks>
    [HttpGet("{id:guid}/vorschau-pdf", Name = "GetRechnungVorschauPdf")]
    [EndpointSummary("Streams the PDF a draft would get if issued on datum (default its stored date, else today), marked as a preview; stores nothing and takes no number.")]
    public async Task<IResult> VorschauPdfAsync(Guid id, [FromQuery] DateOnly? datum, CancellationToken cancellationToken)
    {
        var result = await rechnungen.VorschauPdfAsync(id, datum, cancellationToken);
        if (result.Value is not { } datei)
        {
            return result.Failure == RechnungFailure.NotFound ? Unbekannt() : RechnungAnswers.From(result).Result;
        }

        SecurityHeaders.ForStoredDocument(Response);
        return Datei(datei, download: false);
    }

    [HttpPost("uebernahme", Name = "UebernehmenRechnung")]
    [EndpointSummary("Takes over an invoice written outside the application with its number; its uploaded PDF becomes its Beleg.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> UebernehmenAsync([FromBody] RechnungUebernahmeEingabe eingabe, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.UebernehmenAsync(eingabe, cancellationToken));

    [HttpDelete("{id:guid}/uebernahme", Name = "WithdrawRechnungUebernahme")]
    [EndpointSummary("Withdraws a taken-over invoice with its own Buchung while nothing was issued after it and its Buchung went into no report; otherwise it is cancelled with a Stornorechnung.")]
    public async Task<Results<Ok<RechnungView>, ValidationProblem, ProblemHttpResult>> UebernahmeZuruecknehmenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        RechnungAnswers.From(await rechnungen.UebernahmeZuruecknehmenAsync(id, version, cancellationToken));

    [HttpGet("offen", Name = "ListOffeneRechnungen")]
    [EndpointSummary("Lists the open invoices, the earliest due first, with the days overdue and the sums.")]
    public async Task<Ok<OffeneRechnungen>> OffeneAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await rechnungen.OffeneAsync(cancellationToken));

    [HttpGet("naechste-nummer", Name = "GetNaechsteRechnungsnummer")]
    [EndpointSummary("Returns the number the next invoice of a year would get, and the pattern of the numbers; optionally with a pattern being typed.")]
    public async Task<Results<Ok<NummerVorschau>, ValidationProblem, ProblemHttpResult>> NaechsteNummerAsync(
        [FromQuery] int? jahr,
        [FromQuery] string? muster,
        [FromQuery] int? mindeststellen,
        CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        if (await rechnungen.NaechsteNummerAsync(year, muster, mindeststellen, cancellationToken) is not { } result)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        return RechnungAnswers.From(result);
    }

    /// <remarks>A POST because it notes the day of the reminder on the invoices.</remarks>
    [HttpPost("zahlungserinnerung", Name = "CreateZahlungserinnerung")]
    [EndpointSummary("Writes a calm payment reminder as a PDF for the open invoices of one customer and notes its day on them.")]
    public async Task<IResult> ZahlungserinnerungAsync([FromBody] ZahlungserinnerungEingabe eingabe, CancellationToken cancellationToken)
    {
        var result = await rechnungen.ZahlungserinnerungAsync(eingabe, cancellationToken);
        return result.Value is { } datei ? Datei(datei, download: true) : RechnungAnswers.From(result).Result;
    }

    [HttpGet("kleinunternehmer", Name = "GetKleinunternehmerStand")]
    [EndpointSummary("Returns the turnover of a year against the Kleinunternehmer limit of its rule set, with the level and what follows.")]
    public async Task<Results<Ok<KleinunternehmerView>, ValidationProblem, ProblemHttpResult>> KleinunternehmerAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await rechnungen.KleinunternehmerAsync(year, cancellationToken) is { } stand
            ? TypedResults.Ok(stand)
            : Regelwerke.Exists(year)
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: KleinunternehmerNichtAbgebildet,
                detail: $"Die Kleinunternehmerregelung bis 2024 (35.000 € netto, einmal in fünf Jahren um bis zu 15 % überschreitbar) bildet die Anwendung nicht ab; für {year.ToString(CultureInfo.InvariantCulture)} zeigt sie deshalb keinen Stand der Umsatzgrenze.")
            : TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: "Für dieses Jahr gibt es noch kein Regelwerk und damit keine Umsatzgrenze für Kleinunternehmer.");
    }

    /// <summary>The title of the answer for a year whose Kleinunternehmerregelung the application does not model (2024); the page tells it apart by this.</summary>
    public const string KleinunternehmerNichtAbgebildet = "Kleinunternehmerregelung nicht abgebildet";

    private IResult Datei(RechnungDatei datei, bool download)
    {
        var disposition = new ContentDispositionHeaderValue(download ? "attachment" : "inline");
        disposition.SetHttpFileName(datei.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();
        return TypedResults.Stream(datei.Content, datei.MediaType);
    }

    private static ProblemHttpResult Unbekannt() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Rechnung nicht gefunden",
            detail: "Diese Rechnung gibt es in diesem Mandanten nicht, oder sie hat (noch) kein PDF.");
}
