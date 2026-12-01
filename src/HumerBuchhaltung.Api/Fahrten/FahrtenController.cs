using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Fahrten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Fahrten;

/// <summary>The Fahrtenliste of a Mandant: the trips of a year with their Kilometergeld, and taking a year over into the books.</summary>
[Route(MandantRoute + "/fahrten")]
public sealed class FahrtenController(IFahrtenService fahrten) : MandantScopedController
{
    [HttpGet(Name = "ListFahrten")]
    [EndpointSummary("Lists the trips of a year with their Kilometergeld, the sums, the rates of the year and the transfer into the books.")]
    public async Task<Results<Ok<FahrtenJahr>, ValidationProblem, ProblemHttpResult>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await fahrten.GetJahrAsync(year, cancellationToken) is { } result
            ? FahrtenAnswers.From(result)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpPost(Name = "CreateFahrt")]
    [EndpointSummary("Enters a trip; from a saved route where the input leaves out from, to and kilometres. Refused in a year taken over.")]
    public async Task<Results<Ok<FahrtView>, ValidationProblem, ProblemHttpResult>> CreateAsync([FromBody] FahrtEingabe eingabe, CancellationToken cancellationToken) =>
        FahrtenAnswers.From(await fahrten.CreateAsync(eingabe, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateFahrt")]
    [EndpointSummary("Changes a trip based on the version read. Refused out of or into a year taken over.")]
    public async Task<Results<Ok<FahrtView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(Guid id, [FromBody] FahrtEingabe eingabe, CancellationToken cancellationToken) =>
        FahrtenAnswers.From(await fahrten.UpdateAsync(id, eingabe, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteFahrt")]
    [EndpointSummary("Deletes a trip of a year that is not taken over; returns it, so that it can be entered again.")]
    public async Task<Results<Ok<FahrtView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        FahrtenAnswers.From(await fahrten.DeleteAsync(id, version, cancellationToken));

    [HttpPost("jahre/{jahr:int}/uebernahme", Name = "CreateFahrtenUebernahme")]
    [EndpointSummary("Takes the year over into the books: one expense Buchung for its Kilometergeld, confirmed by the signed-in person. Refused a second time.")]
    public async Task<Results<Ok<FahrtenJahr>, ValidationProblem, ProblemHttpResult>> UebernehmenAsync(
        int jahr,
        [FromBody] FahrtenUebernahmeEingabe eingabe,
        CancellationToken cancellationToken) =>
        FahrtenAnswers.From(await fahrten.UebernehmenAsync(jahr, eingabe, cancellationToken));

    [HttpDelete("jahre/{jahr:int}/uebernahme", Name = "DeleteFahrtenUebernahme")]
    [EndpointSummary("Takes a transfer back with its Buchung, while the books still allow taking the Buchung back.")]
    public async Task<Results<Ok<FahrtenJahr>, ValidationProblem, ProblemHttpResult>> ZuruecknehmenAsync(int jahr, CancellationToken cancellationToken) =>
        FahrtenAnswers.From(await fahrten.UebernahmeZuruecknehmenAsync(jahr, cancellationToken));
}
