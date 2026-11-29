using System.Security.Claims;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;

namespace HumerBuchhaltung.Api.Mandanten;

internal static class MandantEndpoints
{
    /// <summary>
    /// The group every endpoint that serves data of a Mandant belongs to. Its filter checks on
    /// each request that the signed-in user may work in the Mandant named in the path, and only
    /// then opens it. Never map such an endpoint anywhere else.
    /// </summary>
    public static RouteGroupBuilder MapMandantGroup(this RouteGroupBuilder api) =>
        api.MapGroup("/mandanten/{mandantId:guid}").AddEndpointFilter<MandantAccessFilter>();

    public static RouteGroupBuilder MapMandantEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/mandanten", async (ClaimsPrincipal principal, IMandantAccessService directory, CancellationToken cancellationToken) =>
                TypedResults.Ok(await directory.ListForUserAsync(principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("ListOwnMandanten")
            .WithSummary("Lists the Mandanten the signed-in user may work in.");

        var mandant = api.MapMandantGroup();

        mandant.MapGet("/", (HttpContext context) => TypedResults.Ok(MandantAccessFilter.OpenMandant(context)))
            .WithName("GetMandant")
            .WithSummary("Returns one Mandant.");

        mandant.MapGet("/audit", async (long? before, int? take, IAuditLogService log, CancellationToken cancellationToken) =>
                TypedResults.Ok(await log.ListForCurrentMandantAsync(before, take ?? IAuditLogService.DefaultPageSize, cancellationToken)))
            .WithName("ListMandantAudit")
            .WithSummary("Returns the change log of one Mandant, newest first.");

        return api;
    }
}
