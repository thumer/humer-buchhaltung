using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Uva;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Uva;

/// <summary>
/// The UVA of a Mandant: the periods of a year, the figures of one period, marking it as reported,
/// a Berichtigung, and a Nachtrag into a reported period. A period is named by its Kennung
/// („2026-Q3“, „2026-07“). Nothing here changes or removes a report.
/// </summary>
[Route(MandantRoute + "/uva")]
public sealed class UvaController(IUvaService uva) : MandantScopedController
{
    [HttpGet(Name = "ListUvaZeitraeume")]
    [EndpointSummary("Lists the UVA periods of a year with their state, due date and result.")]
    public async Task<Results<Ok<UvaJahr>, ValidationProblem>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await uva.ListAsync(year, cancellationToken) is { } list
            ? TypedResults.Ok(list)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{zeitraum}", Name = "GetUva")]
    [EndpointSummary("Returns the UVA of one period: every Kennzahl with its items, what is reported, what differs and what is still open.")]
    public async Task<Results<Ok<UvaAuswertungView>, ProblemHttpResult>> GetAsync(string zeitraum, CancellationToken cancellationToken) =>
        await uva.GetAsync(zeitraum, cancellationToken) is { } view ? TypedResults.Ok(view) : UvaAnswers.NotFound();

    [HttpPost("{zeitraum}/meldung", Name = "MeldeUva")]
    [EndpointSummary("Marks a period as reported: stores its figures and locks its Buchungen. Only from the day after the period ended, only once, and while Vorschläge for it wait in the Eingang only when confirmed.")]
    public async Task<Results<Ok<UvaAuswertungView>, ValidationProblem, ProblemHttpResult>> MeldenAsync(
        string zeitraum,
        [FromBody] UvaMeldenEingabe eingabe,
        CancellationToken cancellationToken) =>
        UvaAnswers.From(await uva.MeldenAsync(zeitraum, eingabe, cancellationToken));

    [HttpPost("{zeitraum}/berichtigung", Name = "BerichtigeUva")]
    [EndpointSummary("Marks a Berichtigung of a reported period as reported: stores today's figures as a report of its own and locks the Buchungen added since.")]
    public async Task<Results<Ok<UvaAuswertungView>, ValidationProblem, ProblemHttpResult>> BerichtigenAsync(
        string zeitraum,
        [FromBody] UvaBerichtigungEingabe eingabe,
        CancellationToken cancellationToken) =>
        UvaAnswers.From(await uva.BerichtigenAsync(zeitraum, eingabe, cancellationToken));

    [HttpPost("{zeitraum}/nachtraege", Name = "CreateUvaNachtrag")]
    [EndpointSummary("Enters a Buchung missing from a reported period as a Nachtrag; it counts there once a Berichtigung is reported.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> NachtragAsync(
        string zeitraum,
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        await uva.NachtragAsync(zeitraum, eingabe, cancellationToken) is { } result
            ? BuchungAnswers.From(result, "Dieser Zeitraum ist noch nicht gemeldet. Was in ihn gehört, wird wie gewohnt gebucht.")
            : UvaAnswers.NotFound();
}
