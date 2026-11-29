using HumerBuchhaltung.Application.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Operations;

public sealed record HealthResponse(string Status, string Version);

[Route("api/health")]
public sealed class HealthController(IDatabaseStatus database) : ApiController
{
    // Public on purpose: used by the App Service health check and the deployment workflow.
    // It reveals only whether the application works and which build is running.
    [AllowAnonymous]
    [HttpGet(Name = "GetHealth")]
    [EndpointSummary("Reports whether the application and its database work, and which version is running.")]
    public async Task<Ok<HealthResponse>> GetAsync(CancellationToken cancellationToken)
    {
        var healthy = await database.CheckAsync(cancellationToken) == DatabaseState.Reachable;
        return TypedResults.Ok(new HealthResponse(healthy ? "ok" : "degraded", AppVersion.Current));
    }
}
