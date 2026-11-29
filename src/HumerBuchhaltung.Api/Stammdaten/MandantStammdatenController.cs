using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>The master line of the Mandant itself: name, address and tax numbers.</summary>
[Route(MandantRoute + "/stammdaten")]
public sealed class MandantStammdatenController(IStammdatenService store) : MandantScopedController
{
    [HttpGet(Name = "GetMandantStammdaten")]
    [EndpointSummary("Returns name, address and tax numbers of the Mandant.")]
    public async Task<Ok<MandantStammdatenData>> GetAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.GetMandantStammdatenAsync(cancellationToken));

    [HttpPut(Name = "SaveMandantStammdaten")]
    [EndpointSummary("Stores name, address and tax numbers of the Mandant.")]
    public async Task<Results<Ok<Stored<MandantStammdatenData>>, ValidationProblem, ProblemHttpResult>> SaveAsync(
        [FromBody] MandantStammdatenData data,
        CancellationToken cancellationToken) =>
        StammdatenAnswers.From(await store.SaveMandantStammdatenAsync(data, cancellationToken));
}
