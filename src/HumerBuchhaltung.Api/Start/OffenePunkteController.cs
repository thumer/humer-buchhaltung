using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Start;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Start;

/// <summary>The start page of a Mandant: what is open and what to do next, read only.</summary>
[Route(MandantRoute + "/offene-punkte")]
public sealed class OffenePunkteController(IOffenePunkteService service) : MandantScopedController
{
    [HttpGet(Name = "GetOffenePunkte")]
    [EndpointSummary("Returns what is open for a year: Eingang, Belege to review, Buchungen without Beleg, missing Buchungen, deadlines, the running period and the next step.")]
    public async Task<Results<Ok<OffenePunkteView>, ValidationProblem>> GetAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await service.GetAsync(year, cancellationToken) is { } offen
            ? TypedResults.Ok(offen)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }
}
