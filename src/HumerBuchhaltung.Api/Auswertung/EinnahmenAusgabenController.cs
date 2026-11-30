using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Auswertung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Auswertung;

/// <summary>The Einnahmen-Ausgaben-Rechnung of a Mandant: an evaluation, read only.</summary>
[Route(MandantRoute + "/einnahmen-ausgaben")]
public sealed class EinnahmenAusgabenController(IEinnahmenAusgabenService service) : MandantScopedController
{
    private const int MinJahr = 2000;
    private const int MaxJahr = 2100;

    [HttpGet(Name = "GetEinnahmenAusgabenRechnung")]
    [EndpointSummary("Returns the Einnahmen-Ausgaben-Rechnung of a year: lines with their items, depreciation, result, shares and what is left out.")]
    public async Task<Results<Ok<EinnahmenAusgabenView>, ValidationProblem, ProblemHttpResult>> GetAsync(
        [FromQuery] int? jahr,
        CancellationToken cancellationToken)
    {
        if (jahr is not ({ } year and >= MinJahr and <= MaxJahr))
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        return await service.GetAsync(year, cancellationToken) is { } rechnung
            ? TypedResults.Ok(rechnung)
            : TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: $"Für {year} gibt es noch kein Regelwerk. Die Einnahmen-Ausgaben-Rechnung wird gerechnet, sobald die Regeln für dieses Jahr feststehen.");
    }
}
