using HumerBuchhaltung.Api.Bank;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Steuerwissen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Steuerwissen;

/// <summary>
/// Keeping the general Unterlagen: upload a PDF (a scan is read in the background) or paste a text, change the data of a
/// version, switch it off, replace it by a new version (the old one stays readable, no longer searched), prepare it again,
/// delete it for good with all its versions. Only administrators.
/// The general Unterlagen give no access to data of a Mandant.
/// </summary>
[Route("api/admin/unterlagen")]
public sealed class UnterlagenAdministrationController(ISteuerwissenService steuerwissen) : AdminApiController
{
    [HttpGet("verbrauch", Name = "GetAllgemeinerVerbrauch")]
    [EndpointSummary("Returns the use of the language model this month for preparing general Unterlagen, and its limit.")]
    public async Task<Ok<AllgemeinerVerbrauchView>> VerbrauchAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await steuerwissen.AllgemeinerVerbrauchAsync(cancellationToken));

    [HttpPost(Name = "UploadUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [StreamedUpload]
    [RequestSizeLimit(UnterlagenAnswers.BodyBytes)]
    [EndpointSummary("Stores a PDF as a general Unterlage (data as form fields before the file); a scan is read and its vectors are made in the background.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> HochladenAsync(CancellationToken cancellationToken) =>
        await HochladenAsync(null, cancellationToken);

    [HttpPost("text", Name = "CreateUnterlageText")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Stores a pasted text (Markdown) as a general Unterlage.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> TextAsync([FromBody] UnterlageTextEingabe eingabe, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.TextAsync(UnterlagenBereich.Allgemein, eingabe, null, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateUnterlage")]
    [EndpointSummary("Changes the data of a general Unterlage (never its text) or switches it off and on, based on the version read.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> AendernAsync(Guid id, [FromBody] UnterlageAenderung aenderung, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.AendernAsync(UnterlagenBereich.Allgemein, id, aenderung, cancellationToken));

    [HttpPost("{id:guid}/ersetzen", Name = "ReplaceUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [StreamedUpload]
    [RequestSizeLimit(UnterlagenAnswers.BodyBytes)]
    [EndpointSummary("Replaces a general Unterlage by a new version from a PDF; the old one stays readable and is no longer searched.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> ErsetzenAsync(Guid id, CancellationToken cancellationToken) =>
        await HochladenAsync(id, cancellationToken);

    [HttpPost("{id:guid}/ersetzen/text", Name = "ReplaceUnterlageText")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Replaces a general Unterlage by a new version from a pasted text.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> ErsetzenTextAsync(Guid id, [FromBody] UnterlageTextEingabe eingabe, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.TextAsync(UnterlagenBereich.Allgemein, eingabe, id, cancellationToken));

    [HttpPost("{id:guid}/vorbereitung", Name = "PrepareUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Makes the vectors of a general Unterlage anew in the background, after a failure or a wait too long.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> VorbereitenAsync(Guid id, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.VorbereitenAsync(UnterlagenBereich.Allgemein, id, cancellationToken));

    /// <remarks>Irreversible, so the page confirms first. <c>version</c> is that of the newest version as read.</remarks>
    [HttpDelete("{id:guid}", Name = "DeleteUnterlage")]
    [EndpointSummary("Deletes a general Unterlage for good from its newest version, based on the version read: all its versions, their sections and files. Old answers keep their citation, shown as no longer there.")]
    public async Task<Results<Ok<UnterlageLoeschung>, ValidationProblem, ProblemHttpResult>> LoeschenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        UnterlagenAnswers.Geloescht(await steuerwissen.LoeschenAsync(UnterlagenBereich.Allgemein, id, version, cancellationToken));

    private async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> HochladenAsync(Guid? ersetzt, CancellationToken cancellationToken)
    {
        if (await BankUpload.ReadAsync(Request, cancellationToken) is not { } upload)
        {
            return UnterlagenAnswers.KeineDatei();
        }

        return UnterlagenAnswers.From(await steuerwissen.HochladenAsync(
            UnterlagenBereich.Allgemein, UnterlagenAnswers.Eingabe(upload), new UnterlageUpload(upload.Inhalt, upload.Dateiname), ersetzt, cancellationToken));
    }
}
