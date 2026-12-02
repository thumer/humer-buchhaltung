using HumerBuchhaltung.Api.Bank;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Steuerwissen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Steuerwissen;

/// <summary>
/// The Unterlagen and notes of a Mandant (Bescheide, own decisions), kept by its people and seen by nobody else, not even an
/// administrator without assignment: the list, one version word for word, the original, upload, paste, change, replace,
/// prepare again, delete for good with all versions.
/// </summary>
[Route(MandantRoute + "/unterlagen")]
public sealed class MandantUnterlagenController(ISteuerwissenService steuerwissen) : MandantScopedController
{
    [HttpGet(Name = "ListMandantUnterlagen")]
    [EndpointSummary("Lists the Unterlagen and notes of the Mandant, of a year or all, also inactive and replaced versions.")]
    public async Task<Ok<IReadOnlyList<UnterlageView>>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken) =>
        TypedResults.Ok(await steuerwissen.EigeneAsync(jahr, cancellationToken));

    [HttpGet("{id:guid}", Name = "GetMandantUnterlage")]
    [EndpointSummary("Returns a version of a Unterlage of the Mandant with its sections word for word, as a citation opens it.")]
    public async Task<Results<Ok<UnterlageDetail>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await steuerwissen.GetAsync(UnterlagenBereich.Mandant, id, cancellationToken) is { } detail ? TypedResults.Ok(detail) : UnterlagenAnswers.NichtGefunden();

    [HttpGet("{id:guid}/datei", Name = "GetMandantUnterlageDatei")]
    [EndpointSummary("Streams the original file of a version of a Unterlage of the Mandant.")]
    public async Task<IResult> GetDateiAsync(Guid id, CancellationToken cancellationToken) =>
        UnterlagenAnswers.Original(Response, await steuerwissen.OriginalAsync(UnterlagenBereich.Mandant, id, cancellationToken));

    [HttpPost(Name = "UploadMandantUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [StreamedUpload]
    [RequestSizeLimit(UnterlagenAnswers.BodyBytes)]
    [EndpointSummary("Stores a PDF as a Unterlage of the Mandant (data as form fields before the file); a scan is read in the background.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> HochladenAsync(CancellationToken cancellationToken) =>
        await HochladenAsync(null, cancellationToken);

    [HttpPost("text", Name = "CreateMandantUnterlageText")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Stores a typed note or a pasted text (Markdown) as a Unterlage of the Mandant.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> TextAsync([FromBody] UnterlageTextEingabe eingabe, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.TextAsync(UnterlagenBereich.Mandant, eingabe, null, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateMandantUnterlage")]
    [EndpointSummary("Changes the data of a Unterlage of the Mandant (never its text) or switches it off and on, based on the version read.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> AendernAsync(Guid id, [FromBody] UnterlageAenderung aenderung, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.AendernAsync(UnterlagenBereich.Mandant, id, aenderung, cancellationToken));

    [HttpPost("{id:guid}/ersetzen", Name = "ReplaceMandantUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [StreamedUpload]
    [RequestSizeLimit(UnterlagenAnswers.BodyBytes)]
    [EndpointSummary("Replaces a Unterlage of the Mandant by a new version from a PDF; the old one stays readable and is no longer searched.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> ErsetzenAsync(Guid id, CancellationToken cancellationToken) =>
        await HochladenAsync(id, cancellationToken);

    [HttpPost("{id:guid}/ersetzen/text", Name = "ReplaceMandantUnterlageText")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Replaces a Unterlage of the Mandant by a new version from a typed or pasted text.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> ErsetzenTextAsync(Guid id, [FromBody] UnterlageTextEingabe eingabe, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.TextAsync(UnterlagenBereich.Mandant, eingabe, id, cancellationToken));

    [HttpPost("{id:guid}/vorbereitung", Name = "PrepareMandantUnterlage")]
    [TypeFilter<UnterlagenRateLimitFilter>]
    [EndpointSummary("Makes the vectors of a Unterlage of the Mandant anew in the background.")]
    public async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> VorbereitenAsync(Guid id, CancellationToken cancellationToken) =>
        UnterlagenAnswers.From(await steuerwissen.VorbereitenAsync(UnterlagenBereich.Mandant, id, cancellationToken));

    /// <remarks>Irreversible, so the page confirms first. <c>version</c> is that of the newest version as read.</remarks>
    [HttpDelete("{id:guid}", Name = "DeleteMandantUnterlage")]
    [EndpointSummary("Deletes a Unterlage of the Mandant for good from its newest version, based on the version read: all its versions, their sections and files. Old answers keep their citation, shown as no longer there.")]
    public async Task<Results<Ok<UnterlageLoeschung>, ValidationProblem, ProblemHttpResult>> LoeschenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        UnterlagenAnswers.Geloescht(await steuerwissen.LoeschenAsync(UnterlagenBereich.Mandant, id, version, cancellationToken));

    private async Task<Results<Ok<UnterlageView>, ValidationProblem, ProblemHttpResult>> HochladenAsync(Guid? ersetzt, CancellationToken cancellationToken)
    {
        if (await BankUpload.ReadAsync(Request, cancellationToken) is not { } upload)
        {
            return UnterlagenAnswers.KeineDatei();
        }

        return UnterlagenAnswers.From(await steuerwissen.HochladenAsync(
            UnterlagenBereich.Mandant, UnterlagenAnswers.Eingabe(upload), new UnterlageUpload(upload.Inhalt, upload.Dateiname), ersetzt, cancellationToken));
    }
}
