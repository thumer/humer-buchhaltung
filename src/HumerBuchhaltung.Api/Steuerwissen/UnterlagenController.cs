using HumerBuchhaltung.Application.Steuerwissen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Steuerwissen;

/// <summary>
/// The general Unterlagen of the Steuerwissen, read by everyone signed in (instructions, a tax book): the list, one version
/// with its sections word for word, and the original file. Written only in the administration.
/// </summary>
[Route("api/unterlagen")]
public sealed class UnterlagenController(ISteuerwissenService steuerwissen) : ApiController
{
    [HttpGet(Name = "ListUnterlagen")]
    [EndpointSummary("Lists the general Unterlagen, of a year or all, also inactive and replaced versions, with how far each is prepared for the search.")]
    public async Task<Ok<IReadOnlyList<UnterlageView>>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken) =>
        TypedResults.Ok(await steuerwissen.AllgemeineAsync(jahr, cancellationToken));

    [HttpGet("{id:guid}", Name = "GetUnterlage")]
    [EndpointSummary("Returns a version of a general Unterlage with its sections word for word, as a citation opens it.")]
    public async Task<Results<Ok<UnterlageDetail>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await steuerwissen.GetAsync(UnterlagenBereich.Allgemein, id, cancellationToken) is { } detail ? TypedResults.Ok(detail) : UnterlagenAnswers.NichtGefunden();

    [HttpGet("{id:guid}/datei", Name = "GetUnterlageDatei")]
    [EndpointSummary("Streams the original file of a version of a general Unterlage.")]
    public async Task<IResult> GetDateiAsync(Guid id, CancellationToken cancellationToken) =>
        UnterlagenAnswers.Original(Response, await steuerwissen.OriginalAsync(UnterlagenBereich.Allgemein, id, cancellationToken));
}
