using HumerBuchhaltung.Application.Regelwerk;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Regelwerk;

/// <summary>
/// The rule sets of all years, for the pickers of the forms (Stammdaten and Buchung), so that the
/// web app keeps no copy of its own. The same for every Mandant and part of the program, not data
/// of anyone: a complete session is enough.
/// </summary>
[Route("api/regelwerke")]
public sealed class RegelwerkeController : ApiController
{
    [HttpGet(Name = "ListRegelwerke")]
    [EndpointSummary("Returns per year the Steuerschlüssel, the lines of the Einnahmen-Ausgaben-Rechnung and the kinds of cost not entered.")]
    public Ok<IReadOnlyList<RegelwerkInfo>> List() => TypedResults.Ok(RegelwerkAuskunft.Alle);
}
