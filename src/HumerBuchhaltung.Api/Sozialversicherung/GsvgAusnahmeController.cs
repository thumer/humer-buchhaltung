using System.Globalization;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Sozialversicherung;
using HumerBuchhaltung.Domain.Regelwerk;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Sozialversicherung;

/// <summary>
/// The counter of the exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG), beside the Kleinunternehmer
/// counter. Its periods are Stammdaten (<c>…/gsvg-ausnahmen</c>).
/// </summary>
[Route(MandantRoute + "/gsvg-ausnahmen/stand")]
public sealed class GsvgAusnahmeController(IGsvgAusnahmeService gsvgAusnahme) : MandantScopedController
{
    [HttpGet(Name = "GetGsvgAusnahmeStand")]
    [EndpointSummary("Returns the income and turnover of a year against the limits of the GSVG exemption, with the level and what to do; only figures when an exemption period touches the year.")]
    public async Task<Results<Ok<GsvgAusnahmeView>, ValidationProblem, ProblemHttpResult>> GetAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await gsvgAusnahme.GetAsync(year, cancellationToken) is { } stand
            ? TypedResults.Ok(stand)
            : Regelwerke.Exists(year)
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Grenzen nicht abgebildet",
                detail: $"Die Grenzen der Ausnahme von der Pflichtversicherung für {year.ToString(CultureInfo.InvariantCulture)} bildet die Anwendung nicht ab: Die Umsatzgrenze war damals die Kleinunternehmergrenze von 35.000 € netto, und die zählt die Anwendung nicht.")
            : TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: "Für dieses Jahr gibt es noch kein Regelwerk und damit keine Grenzen für die Ausnahme von der Pflichtversicherung.");
    }
}
