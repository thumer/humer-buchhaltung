using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Anlagen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Anlagen;

/// <summary>
/// The asset register of a Mandant: the Wirtschaftsgüter, their depreciation plans and the register
/// of a year. The route is "wirtschaftsgueter" because "anlagen" are the technical plants of the master data.
/// </summary>
[Route(MandantRoute + "/wirtschaftsgueter")]
public sealed class WirtschaftsgueterController(IAnlagenverzeichnisService service) : MandantScopedController
{
    private const int MinJahr = 2000;
    private const int MaxJahr = 2100;

    [HttpGet(Name = "ListWirtschaftsgueter")]
    [EndpointSummary("Returns the asset register of a year: one line per Wirtschaftsgut, the sums and what ends soon.")]
    public async Task<Results<Ok<AnlagenverzeichnisJahr>, ValidationProblem, ProblemHttpResult>> ListAsync(
        [FromQuery] int? jahr,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? AnlagenverzeichnisAnswers.From(await service.GetVerzeichnisAsync(year, cancellationToken))
            : AnlagenverzeichnisAnswers.InvalidJahr();

    [HttpGet("{id:guid}", Name = "GetWirtschaftsgut")]
    [EndpointSummary("Returns one Wirtschaftsgut with its depreciation plan, calculated with the rules of the year.")]
    public async Task<Results<Ok<WirtschaftsgutDetail>, ValidationProblem, ProblemHttpResult>> GetAsync(
        Guid id,
        [FromQuery] int? jahr,
        CancellationToken cancellationToken) =>
        jahr is { } year and >= MinJahr and <= MaxJahr
            ? AnlagenverzeichnisAnswers.From(await service.GetAsync(id, year, cancellationToken))
            : AnlagenverzeichnisAnswers.InvalidJahr();

    [HttpPost(Name = "CreateWirtschaftsgut")]
    [EndpointSummary("Enters a Wirtschaftsgut, bought in these books or taken over with its book value.")]
    public async Task<Results<Ok<WirtschaftsgutStand>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] WirtschaftsgutInput input,
        CancellationToken cancellationToken) =>
        AnlagenverzeichnisAnswers.From(await service.CreateAsync(input, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateWirtschaftsgut")]
    [EndpointSummary("Changes a Wirtschaftsgut; refused when it was changed meanwhile or a closed year would change.")]
    public async Task<Results<Ok<WirtschaftsgutStand>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] VersionedInput<WirtschaftsgutInput> input,
        CancellationToken cancellationToken) =>
        AnlagenverzeichnisAnswers.From(await service.UpdateAsync(id, input, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteWirtschaftsgut")]
    [EndpointSummary("Deletes a Wirtschaftsgut while no closed year shows it; returns what was deleted.")]
    public async Task<Results<Ok<WirtschaftsgutStand>, ValidationProblem, ProblemHttpResult>> DeleteAsync(
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        AnlagenverzeichnisAnswers.From(await service.DeleteAsync(id, version, cancellationToken));

    [HttpPost("{id:guid}/abgang", Name = "RecordWirtschaftsgutAbgang")]
    [EndpointSummary("Records that a Wirtschaftsgut left the business: sold, scrapped or taken into private use.")]
    public async Task<Results<Ok<WirtschaftsgutStand>, ValidationProblem, ProblemHttpResult>> RecordAbgangAsync(
        Guid id,
        [FromBody] VersionedInput<AbgangInput> input,
        CancellationToken cancellationToken) =>
        AnlagenverzeichnisAnswers.From(await service.RecordAbgangAsync(id, input, cancellationToken));

    [HttpDelete("{id:guid}/abgang", Name = "RevokeWirtschaftsgutAbgang")]
    [EndpointSummary("Takes a recorded Abgang back.")]
    public async Task<Results<Ok<WirtschaftsgutStand>, ValidationProblem, ProblemHttpResult>> RevokeAbgangAsync(
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        AnlagenverzeichnisAnswers.From(await service.RevokeAbgangAsync(id, version, cancellationToken));
}
