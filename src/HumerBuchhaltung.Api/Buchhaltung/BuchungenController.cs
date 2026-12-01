using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>The Buchungen of a Mandant: the list of a year, one Buchung, entering, changing, cancelling and taking back.</summary>
[Route(MandantRoute + "/buchungen")]
public sealed class BuchungenController(IBuchungService buchungen) : MandantScopedController
{
    private const string NotPossible = "Das ist bei dieser Buchung nicht möglich.";

    [HttpGet(Name = "ListBuchungen")]
    [EndpointSummary("Lists the Buchungen whose Stichtag falls into the year, and the reported periods of that year.")]
    public async Task<Results<Ok<BuchungenJahr>, ValidationProblem>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await buchungen.ListAsync(year, cancellationToken) is { } list
            ? TypedResults.Ok(list)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{id:guid}", Name = "GetBuchung")]
    [EndpointSummary("Returns one Buchung with its Positionen, Belege and Storno references.")]
    public async Task<Results<Ok<BuchungView>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await buchungen.GetAsync(id, cancellationToken) is { } view ? TypedResults.Ok(view) : BuchungAnswers.NotFound();

    [HttpPost(Name = "CreateBuchung")]
    [EndpointSummary("Enters a Buchung, confirmed by the signed-in person, with the waiting Belege named in one step. An Ausgabe of a reported period counts its Vorsteuer in the next open period of the year; anything else is refused there. Unless confirmed, refused for a Beleg booked already.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(await buchungen.CreateAsync(eingabe, cancellationToken), NotPossible);

    [HttpPut("{id:guid}", Name = "UpdateBuchung")]
    [EndpointSummary("Changes a confirmed Buchung that is not reported, based on the version read.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.UpdateAsync(id, eingabe, cancellationToken),
            "Ein Storno wird nicht geändert, und ein Vorschlag wird im Eingang bestätigt. Ist ein Storno falsch, lässt es sich löschen, solange sein Zeitraum offen ist.");

    [HttpPost("{id:guid}/storno", Name = "StornoBuchung")]
    [EndpointSummary("Cancels a Buchung with a new one of negated amounts in the open period; the original stays as it is.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> StornoAsync(
        Guid id,
        [FromBody] StornoEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.StornoAsync(id, eingabe, cancellationToken),
            "Ein Storno lässt sich nicht stornieren, und ein Vorschlag zählt noch nirgends. Soll ein Storno weg, lässt es sich löschen, solange sein Zeitraum offen ist.");

    [HttpPut("{id:guid}/ea-jahr", Name = "SetBuchungEaJahr")]
    [EndpointSummary("Assigns a Buchung paid within 15 days of the turn of the year to the neighbouring year of the Einnahmen-Ausgaben-Rechnung, or back to the year of payment. Also once reported, never once festgeschrieben.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> SetEaJahrAsync(
        Guid id,
        [FromBody] EaJahrEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.ZuordnenEaJahrAsync(id, eingabe, cancellationToken),
            "Ein Storno zählt im Jahr seiner eigenen Zahlung, und ein Vorschlag zählt noch nirgends. Einem anderen Jahr zuordnen lässt sich nur eine bestätigte Buchung.");

    [HttpPost("einordnung", Name = "EinordnenBuchung")]
    [EndpointSummary("Says for a Buchung being typed whether its period is reported, where its Vorsteuer would be caught up, whether it may count in a neighbouring year and which positions probably belong into the Anlagenverzeichnis. Saves nothing.")]
    public async Task<Ok<BuchungEinordnung>> EinordnenAsync([FromBody] EinordnungFrage frage, CancellationToken cancellationToken) =>
        TypedResults.Ok(await buchungen.EinordnenAsync(frage, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteBuchung")]
    [EndpointSummary("Takes back a fresh Buchung that is not reported and has no Beleg, Storno or Wirtschaftsgut.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(await buchungen.DeleteAsync(id, version, cancellationToken), NotPossible);
}
