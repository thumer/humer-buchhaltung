using HumerBuchhaltung.Application.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>
/// What the forms pick from in the rule set of a year. The rules are the same for every Mandant,
/// so this lies outside the routes of a Mandant; like everything else it needs a complete session.
/// </summary>
[Route("api/regelwerke")]
public sealed class RegelwerkeController : ApiController
{
    [HttpGet("{jahr:int}", Name = "GetRegelwerk")]
    [EndpointSummary("Returns the Steuerschluessel of a year with labels and explanations, in the order of the pickers.")]
    public Results<Ok<RegelwerkInfo>, ProblemHttpResult> Get(int jahr) =>
        RegelwerkAuskunft.For(jahr) is { } regelwerk
            ? TypedResults.Ok(regelwerk)
            : TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Kein Regelwerk",
                detail: $"Für das Jahr {jahr} gibt es kein Regelwerk; vorhanden sind {string.Join(" und ", RegelwerkAuskunft.Jahre)}.");
}
