using System.Text.Json.Nodes;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>
/// The same four operations for every kind of master data of a Mandant. A kind is one sealed
/// subclass that names its route; MVC fills <c>[controller]</c> in the route names with the name
/// of that class, so <c>PersonenController</c> serves <c>ListPersonen</c>, <c>CreatePersonen</c> and so on.
/// </summary>
/// <remarks>
/// Renaming a subclass therefore renames its endpoints, which the endpoint listing shows. Square
/// brackets in the route templates of these controllers are tokens of MVC, never literal text.
/// </remarks>
public abstract class StammdatenController<TEntity, TData>(IStammdatenService store) : MandantScopedController
    where TEntity : class, IStammdaten<TEntity, TData>
{
    [HttpGet(Name = "List[controller]")]
    public async Task<Ok<IReadOnlyList<Stored<TData>>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.ListAsync<TEntity, TData>(cancellationToken));

    [HttpPost(Name = "Create[controller]")]
    public async Task<Results<Ok<Stored<TData>>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] TData data,
        CancellationToken cancellationToken) =>
        StammdatenAnswers.From(await store.CreateAsync<TEntity, TData>(data, cancellationToken));

    /// <summary>Changes the fields the body names; the others keep their stored values (<see cref="StammdatenChanges"/>).</summary>
    [HttpPut("{id:guid}", Name = "Update[controller]")]
    public async Task<Results<Ok<Stored<TData>>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] JsonObject? changes,
        [FromServices] IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var options = json.Value.JsonSerializerOptions;
        if (StammdatenChanges.Check<TData>(changes, options) is { } problem)
        {
            return problem;
        }

        return StammdatenAnswers.From(await store.UpdateAsync<TEntity, TData>(
            id,
            stored => StammdatenChanges.Apply(stored, changes!, options),
            cancellationToken));
    }

    [HttpDelete("{id:guid}", Name = "Delete[controller]")]
    public async Task<Results<Ok<Stored<TData>>, ValidationProblem, ProblemHttpResult>> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        StammdatenAnswers.From(await store.DeleteAsync<TEntity, TData>(id, cancellationToken));
}
