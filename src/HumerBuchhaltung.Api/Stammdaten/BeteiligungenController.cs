using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>The distribution keys of the Mandant: who holds which share from which day on.</summary>
[Route(MandantRoute + "/beteiligungen")]
public sealed class BeteiligungenController(IStammdatenService store) : MandantScopedController
{
    [HttpGet(Name = "ListBeteiligungen")]
    [EndpointSummary("Lists the distribution keys of the Mandant, newest first.")]
    public async Task<Ok<IReadOnlyList<VerteilungData>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.ListVerteilungenAsync(cancellationToken));

    [HttpPut(Name = "SaveBeteiligungen")]
    [EndpointSummary("Stores the distribution key for its start date; the shares must add up to 100 %.")]
    public async Task<Results<Ok<Stored<VerteilungData>>, ValidationProblem, ProblemHttpResult>> SaveAsync(
        [FromBody] VerteilungData data,
        CancellationToken cancellationToken) =>
        StammdatenAnswers.From(await store.SaveVerteilungAsync(data, cancellationToken));

    [HttpDelete("{validFrom}", Name = "DeleteBeteiligungen")]
    [EndpointSummary("Removes the distribution key that starts on the given day, unless it covers a closed year.")]
    public async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteAsync(DateOnly validFrom, CancellationToken cancellationToken)
    {
        var result = await store.DeleteVerteilungAsync(validFrom, cancellationToken);
        return result.Value is not null
            ? TypedResults.NoContent()
            : StammdatenAnswers.From(result).Result switch
            {
                ValidationProblem problem => problem,
                ProblemHttpResult problem => problem,
                _ => StammdatenAnswers.NotFound(),
            };
    }
}
