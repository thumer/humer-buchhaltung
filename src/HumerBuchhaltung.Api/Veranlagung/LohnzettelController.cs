using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Veranlagung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Veranlagung;

/// <summary>
/// The Lohnzettel (L 16) of a Mandant: the yearly figures of each paying office, entered for the Arbeitnehmerveranlagung.
/// Open to every Mandant; the menu offers them where an Arbeitnehmerveranlagung is made.
/// </summary>
[Route(MandantRoute + "/lohnzettel")]
public sealed class LohnzettelController(ILohnzettelService lohnzettel) : MandantScopedController
{
    [HttpGet(Name = "ListLohnzettel")]
    [EndpointSummary("Lists the Lohnzettel of a year in the order of their periods, and the years that have any.")]
    public async Task<Results<Ok<LohnzettelJahr>, ValidationProblem>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await lohnzettel.GetJahrAsync(year, cancellationToken) is { } result
            ? TypedResults.Ok(result)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{id:guid}", Name = "GetLohnzettel")]
    [EndpointSummary("Returns one Lohnzettel.")]
    public async Task<Results<Ok<LohnzettelView>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await lohnzettel.GetAsync(id, cancellationToken) is { } view ? TypedResults.Ok(view) : LohnzettelAnswers.NotFound();

    [HttpPost(Name = "CreateLohnzettel")]
    [EndpointSummary("Enters a Lohnzettel; a Beleg named with it must wait in the Belegprüfung and counts as zugeordnet from then on.")]
    public async Task<Results<Ok<LohnzettelView>, ValidationProblem, ProblemHttpResult>> CreateAsync([FromBody] LohnzettelEingabe eingabe, CancellationToken cancellationToken) =>
        LohnzettelAnswers.From(await lohnzettel.CreateAsync(eingabe, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateLohnzettel")]
    [EndpointSummary("Changes a Lohnzettel based on the version read; a Beleg taken out of it waits in the Belegprüfung again.")]
    public async Task<Results<Ok<LohnzettelView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(Guid id, [FromBody] LohnzettelEingabe eingabe, CancellationToken cancellationToken) =>
        LohnzettelAnswers.From(await lohnzettel.UpdateAsync(id, eingabe, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteLohnzettel")]
    [EndpointSummary("Deletes a Lohnzettel; its Beleg stays and waits in the Belegprüfung again. Returns the Lohnzettel, so that it can be entered again.")]
    public async Task<Results<Ok<LohnzettelView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        LohnzettelAnswers.From(await lohnzettel.DeleteAsync(id, version, cancellationToken));
}
