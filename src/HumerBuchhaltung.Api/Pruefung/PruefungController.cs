using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Pruefung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Pruefung;

/// <summary>A Prüflauf to run: the year and, for one Voranmeldungszeitraum, its Kennung („2026-Q3“).</summary>
public sealed record PrueflaufAnfrage(int? Jahr, string? Zeitraum);

/// <summary>The Prüflauf of a Mandant: hints of the fixed rules for a year or a Voranmeldungszeitraum, and the decisions „bewusst so“.</summary>
[Route(MandantRoute + "/pruefung")]
public sealed class PruefungController(IPruefungService pruefung, IPruefDurchsichtService durchsicht) : MandantScopedController
{
    [HttpPost("laeufe", Name = "CreatePrueflauf")]
    [EndpointSummary("Runs the Prüfung of a year or a Voranmeldungszeitraum: the hints, open and decided, and records the run. Changes no Buchung.")]
    public async Task<Results<Ok<PruefungView>, ValidationProblem, ProblemHttpResult>> LaufAsync([FromBody] PrueflaufAnfrage anfrage, CancellationToken cancellationToken) =>
        PruefungAnswers.From(await pruefung.LaufAsync(anfrage.Jahr, anfrage.Zeitraum, cancellationToken));

    [HttpGet("stand", Name = "GetPruefstand")]
    [EndpointSummary("The open hints of a year or a Voranmeldungszeitraum counted now, whether that is clean, and the last run.")]
    public async Task<Results<Ok<PruefStandView>, ValidationProblem, ProblemHttpResult>> StandAsync([FromQuery] int? jahr, [FromQuery] string? zeitraum, CancellationToken cancellationToken) =>
        PruefungAnswers.From(await pruefung.StandAsync(jahr, zeitraum, cancellationToken));

    [HttpPost("durchsichten", Name = "CreatePruefdurchsicht")]
    [EndpointSummary("Has the language model review the Buchungen of a year or a Voranmeldungszeitraum for the implausible and stores its conjectures as hints. Sends the Buchungen of the scope to the model and costs tokens; changes no Buchung. Bounded per person.")]
    [TypeFilter<PruefDurchsichtRateLimitFilter>]
    public async Task<Results<Ok<PruefDurchsichtErgebnis>, ValidationProblem, ProblemHttpResult>> DurchsehenAsync([FromBody] PrueflaufAnfrage anfrage, CancellationToken cancellationToken) =>
        PruefungAnswers.From(await durchsicht.DurchsehenAsync(anfrage.Jahr, anfrage.Zeitraum, cancellationToken));

    [HttpGet("durchsichten/laeuft", Name = "GetPruefdurchsichtLaeuft")]
    [EndpointSummary("Whether a review by the language model runs for the Mandant right now. Reads nothing of the books and records no run.")]
    public Ok<PruefDurchsichtLaeuft> Laeuft() => TypedResults.Ok(durchsicht.Laeuft());

    [HttpPost("entscheidungen", Name = "CreatePruefentscheidungen")]
    [EndpointSummary("Decides hints of the current run „bewusst so“ with a reason; they are not reported again until their records change.")]
    public async Task<Results<Ok<IReadOnlyList<PruefEntscheidungView>>, ValidationProblem, ProblemHttpResult>> EntscheidenAsync([FromBody] PruefEntscheidungEingabe eingabe, CancellationToken cancellationToken) =>
        PruefungAnswers.From(await pruefung.EntscheidenAsync(eingabe, cancellationToken));

    [HttpDelete("entscheidungen/{id:guid}", Name = "DeletePruefentscheidung")]
    [EndpointSummary("Takes a decision back; its hint is open again. Returns the decision taken back.")]
    public async Task<Results<Ok<PruefEntscheidungView>, ValidationProblem, ProblemHttpResult>> ZuruecknehmenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        PruefungAnswers.From(await pruefung.ZuruecknehmenAsync(id, version, cancellationToken));
}
