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
    [EndpointSummary("Lists the UVA periods of a year with their state, due date, result and the difference to the report, and the reported periods of the year added up as reported against the books.")]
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
    [EndpointSummary("Returns the UVA of one period: every Kennzahl with its items, what is reported, the books against the report (reported, by the books, difference) with the Buchungen behind it, and what is still open.")]
    public async Task<Results<Ok<UvaAuswertungView>, ProblemHttpResult>> GetAsync(string zeitraum, CancellationToken cancellationToken) =>
        await uva.GetAsync(zeitraum, cancellationToken) is { } view ? TypedResults.Ok(view) : UvaAnswers.NotFound();

    [HttpPost("{zeitraum}/meldung", Name = "MeldeUva")]
    [EndpointSummary("Marks a period as reported: stores its figures, never changed afterwards, and marks its Buchungen as reported (information, no lock). Only from the day after the period ended, only once, and while Vorschläge for it wait in the Eingang only when confirmed.")]
    public async Task<Results<Ok<UvaAuswertungView>, ValidationProblem, ProblemHttpResult>> MeldenAsync(
        string zeitraum,
        [FromBody] UvaMeldenEingabe eingabe,
        CancellationToken cancellationToken) =>
        UvaAnswers.From(await uva.MeldenAsync(zeitraum, eingabe, cancellationToken));

    [HttpPost("{zeitraum}/berichtigung", Name = "BerichtigeUva")]
    [EndpointSummary("Marks a Berichtigung of a reported period as reported: stores today's figures as a report of its own that names the one it corrects, which stays as it is, and marks the Buchungen of the period as reported with it.")]
    public async Task<Results<Ok<UvaAuswertungView>, ValidationProblem, ProblemHttpResult>> BerichtigenAsync(
        string zeitraum,
        [FromBody] UvaBerichtigungEingabe eingabe,
        CancellationToken cancellationToken) =>
        UvaAnswers.From(await uva.BerichtigenAsync(zeitraum, eingabe, cancellationToken));

    [HttpPost("{zeitraum}/nachtraege", Name = "CreateUvaNachtrag")]
    [EndpointSummary("Enters a Buchung into a reported period, as the Buchungsliste does; it shows as a difference to the report until a Berichtigung contains it.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> NachtragAsync(
        string zeitraum,
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        await uva.NachtragAsync(zeitraum, eingabe, cancellationToken) is { } result
            ? BuchungAnswers.From(result, "Dieser Zeitraum ist noch nicht gemeldet. Was in ihn gehört, wird wie gewohnt gebucht.")
            : UvaAnswers.NotFound();
}
