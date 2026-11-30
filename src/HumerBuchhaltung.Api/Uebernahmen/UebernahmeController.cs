using System.Text.Json;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Uebernahmen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Uebernahmen;

/// <summary>The trial run's request: the transfer file as the person picked it.</summary>
public sealed record UebernahmePruefenAnfrage(JsonElement Datei);

/// <summary>The hand-in's request: the file again and the assignments made for it.</summary>
public sealed record UebernahmeEinreichenAnfrage(
    JsonElement Datei,
    IReadOnlyList<UebernahmePartnerZuordnung>? Partner,
    IReadOnlyList<UebernahmeAnlageZuordnung>? Anlagen,
    IReadOnlyList<string>? Ersetzen,
    IReadOnlyList<string>? Erneut);

/// <summary>
/// The takeover of the records kept before the application (docs/UEBERNAHME.md): checking a transfer
/// file, handing it in as Vorschläge for the Eingang, and comparing each quarter with the books. The file
/// is read here rather than by the model binder, so that a file in the wrong form (a date as „31.03.2026“,
/// an amount as text) or above 5 MB is answered with a German sentence that says where and what to do.
/// </summary>
[Route(MandantRoute + "/uebernahme")]
public sealed class UebernahmeController(IUebernahmeService uebernahme, IOptions<JsonOptions> json) : MandantScopedController
{
    [HttpPost("pruefen", Name = "PruefeUebernahme")]
    [RequestSizeLimit(RequestLimits.UebernahmeBodyBytes)]
    [EndpointSummary("Checks a transfer file and shows row by row what handing it in would do, and what has to be assigned first. Stores nothing.")]
    public async Task<Results<Ok<UebernahmeProbe>, ValidationProblem, ProblemHttpResult>> PruefenAsync([FromBody] UebernahmePruefenAnfrage anfrage, CancellationToken cancellationToken)
    {
        var gelesen = UebernahmeAnswers.Read(anfrage.Datei, json.Value.JsonSerializerOptions);
        if (gelesen.Unlesbar is { } unlesbar)
        {
            return unlesbar;
        }

        if (gelesen.ZuGross is { } zuGross)
        {
            return zuGross;
        }

        var result = await uebernahme.PruefenAsync(gelesen.Datei, cancellationToken);
        return result.Value is { } probe ? TypedResults.Ok(probe) : UebernahmeAnswers.Invalid(result.Errors);
    }

    [HttpPost(Name = "ReicheUebernahmeEin")]
    [RequestSizeLimit(RequestLimits.UebernahmeBodyBytes)]
    [EndpointSummary("Hands a transfer file in: its new rows become Vorschläge in the Eingang, with the partners, Kategorien and Anlagen assigned. All of them or none.")]
    public async Task<Results<Ok<UebernahmeErgebnis>, ValidationProblem, ProblemHttpResult>> EinreichenAsync(
        [FromBody] UebernahmeEinreichenAnfrage anfrage,
        CancellationToken cancellationToken)
    {
        var gelesen = UebernahmeAnswers.Read(anfrage.Datei, json.Value.JsonSerializerOptions);
        if (gelesen.Unlesbar is { } unlesbar)
        {
            return unlesbar;
        }

        if (gelesen.ZuGross is { } zuGross)
        {
            return zuGross;
        }

        return UebernahmeAnswers.From(await uebernahme.EinreichenAsync(
            new UebernahmeEinreichen(gelesen.Datei, anfrage.Partner, anfrage.Anlagen, anfrage.Ersetzen, anfrage.Erneut),
            cancellationToken));
    }

    [HttpGet(Name = "GetUebernahmeVergleich")]
    [EndpointSummary("Returns the takeovers of a year and, per quarter, the workbook's totals beside the confirmed Buchungen and the UVA.")]
    public async Task<Results<Ok<UebernahmeVergleich>, ValidationProblem>> VergleichAsync([FromQuery] int? jahr, CancellationToken cancellationToken) =>
        jahr is { } year && await uebernahme.VergleichAsync(year, cancellationToken) is { } vergleich
            ? TypedResults.Ok(vergleich)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
}
