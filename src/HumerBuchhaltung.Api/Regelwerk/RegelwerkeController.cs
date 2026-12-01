using System.Globalization;
using HumerBuchhaltung.Application.Regelwerk;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Regelwerk;

/// <summary>
/// The rule sets of all years, for the pickers of the forms (Stammdaten and Buchung), so that the
/// web app keeps no copy of its own, and the amounts a Buchung form shows while it is typed, so that
/// it does no tax arithmetic of its own. The same for every Mandant and part of the program, not data
/// of anyone: a complete session is enough. Nothing here is stored.
/// </summary>
[Route("api/regelwerke")]
public sealed class RegelwerkeController : ApiController
{
    [HttpGet(Name = "ListRegelwerke")]
    [EndpointSummary("Returns per year the Steuerschlüssel, the lines of the Einnahmen-Ausgaben-Rechnung and the kinds of cost not entered.")]
    public Ok<IReadOnlyList<RegelwerkInfo>> List() => TypedResults.Ok(RegelwerkAuskunft.Alle);

    /// <remarks>A POST because the question carries amounts of a Beleg, which never belong in an address.</remarks>
    [HttpPost("{jahr:int}/betraege", Name = "CalculateBetraege")]
    [EndpointSummary("Calculates Netto, Umsatzsteuer and Brutto of positions being typed by the rule set of the year; a proposal, the amounts of the Beleg count.")]
    public Results<Ok<BetragsAntwort>, ValidationProblem, ProblemHttpResult> CalculateBetraege(int jahr, BetragsAnfrage anfrage)
    {
        var positionen = anfrage.Positionen ?? [];
        if (positionen.Count > Betragsvorschlag.MaxPositionen)
        {
            return InvalidInput.Field("positionen", string.Create(CultureInfo.InvariantCulture, $"Höchstens {Betragsvorschlag.MaxPositionen} Positionen auf einmal."));
        }

        return Betragsvorschlag.Berechne(jahr, positionen) is { } antwort
            ? TypedResults.Ok(antwort)
            : TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Kein Regelwerk",
                detail: $"Für das Jahr {jahr} gibt es kein Regelwerk; vorhanden sind {Stammdaten.FieldErrorMessages.JahreMitRegelwerk()}.");
    }
}
