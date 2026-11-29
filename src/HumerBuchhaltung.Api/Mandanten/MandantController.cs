using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Mandanten;

/// <summary>One Mandant and its change log.</summary>
[Route(MandantRoute)]
public sealed class MandantController(IAuditLogService log) : MandantScopedController
{
    [HttpGet(Name = "GetMandant")]
    [EndpointSummary("Returns one Mandant.")]
    public Ok<MandantSummary> Get() => TypedResults.Ok(OpenMandant);

    [HttpGet("audit", Name = "ListMandantAudit")]
    [EndpointSummary("Returns the change log of one Mandant, newest first.")]
    public async Task<Ok<AuditPage>> ListAuditAsync(long? before, int? take, CancellationToken cancellationToken) =>
        TypedResults.Ok(await log.ListForCurrentMandantAsync(before, take ?? IAuditLogService.DefaultPageSize, cancellationToken));
}
