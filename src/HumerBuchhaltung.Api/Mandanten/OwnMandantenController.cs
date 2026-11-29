using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Mandanten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Mandanten;

/// <summary>The Mandanten of the signed-in user. Opens none of them; that is the job of <see cref="MandantScopedController"/>.</summary>
[Route("api/mandanten")]
public sealed class OwnMandantenController(IMandantAccessService directory) : ApiController
{
    [HttpGet(Name = "ListOwnMandanten")]
    [EndpointSummary("Lists the Mandanten the signed-in user may work in.")]
    public async Task<Ok<IReadOnlyList<MandantSummary>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await directory.ListForUserAsync(User.ToCurrentUser().Id, cancellationToken));
}
