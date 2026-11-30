using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Uebernahmen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Uebernahmen;

/// <summary>
/// The takeover of the records kept before the application (docs/UEBERNAHME.md): checking a transfer
/// file, handing it in as Vorschläge for the Eingang, and comparing each quarter with the books.
/// </summary>
[Route(MandantRoute + "/uebernahme")]
public sealed class UebernahmeController(IUebernahmeService uebernahme) : MandantScopedController
{
    [HttpPost("pruefen", Name = "PruefeUebernahme")]
    [RequestSizeLimit(RequestLimits.UebernahmeBodyBytes)]
    [EndpointSummary("Checks a transfer file and shows row by row what handing it in would do, and what has to be assigned first. Stores nothing.")]
    public async Task<Results<Ok<UebernahmeProbe>, ValidationProblem>> PruefenAsync([FromBody] UebernahmePruefen eingabe, CancellationToken cancellationToken)
    {
        var result = await uebernahme.PruefenAsync(eingabe.Datei, cancellationToken);
        return result.Value is { } probe ? TypedResults.Ok(probe) : UebernahmeAnswers.Invalid(result.Errors);
    }

    [HttpPost(Name = "ReicheUebernahmeEin")]
    [RequestSizeLimit(RequestLimits.UebernahmeBodyBytes)]
    [EndpointSummary("Hands a transfer file in: its new rows become Vorschläge in the Eingang, with the partners, Kategorien and Anlagen assigned. All of them or none.")]
    public async Task<Results<Ok<UebernahmeErgebnis>, ValidationProblem, ProblemHttpResult>> EinreichenAsync(
        [FromBody] UebernahmeEinreichen eingabe,
        CancellationToken cancellationToken) =>
        UebernahmeAnswers.From(await uebernahme.EinreichenAsync(eingabe, cancellationToken));

    [HttpGet(Name = "GetUebernahmeVergleich")]
    [EndpointSummary("Returns the takeovers of a year and, per quarter, the workbook's totals beside the confirmed Buchungen and the UVA.")]
    public async Task<Results<Ok<UebernahmeVergleich>, ValidationProblem>> VergleichAsync([FromQuery] int? jahr, CancellationToken cancellationToken) =>
        jahr is { } year && await uebernahme.VergleichAsync(year, cancellationToken) is { } vergleich
            ? TypedResults.Ok(vergleich)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
}
