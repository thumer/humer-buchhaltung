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

    [HttpGet("jahreswechsel", Name = "ListBuchungenJahreswechsel")]
    [EndpointSummary("Lists the Buchungen paid in the year or belonging to it that may be assigned to the neighbouring year of the Einnahmen-Ausgaben-Rechnung (15 days around the turn of the year) and that nobody has decided about yet. Assigns nothing.")]
    public async Task<Results<Ok<JahreswechselOffen>, ValidationProblem>> JahreswechselAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await buchungen.JahreswechselOffenAsync(year, cancellationToken) is { } liste
            ? TypedResults.Ok(liste)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{id:guid}", Name = "GetBuchung")]
    [EndpointSummary("Returns one Buchung with its Positionen, Belege and Storno references.")]
    public async Task<Results<Ok<BuchungView>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await buchungen.GetAsync(id, cancellationToken) is { } view ? TypedResults.Ok(view) : BuchungAnswers.NotFound();

    [HttpPost(Name = "CreateBuchung")]
    [EndpointSummary("Enters a Buchung, confirmed by the signed-in person, with the waiting Belege named in one step. It counts in the period its dates say, also when that period is reported (shown as a difference to the report); refused in a closed year. Unless confirmed, refused for a Beleg booked already.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(await buchungen.CreateAsync(eingabe, cancellationToken), NotPossible);

    [HttpPut("{id:guid}", Name = "UpdateBuchung")]
    [EndpointSummary("Changes a confirmed Buchung based on the version read, also once reported, while its year is not closed; the report keeps its figures and the UVA shows the difference.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.UpdateAsync(id, eingabe, cancellationToken),
            "Ein Storno und die Buchung, die es aufhebt, werden nicht geändert, und ein Vorschlag wird im Eingang bestätigt. Ist ein Storno falsch, lässt es sich löschen, solange sein Jahr nicht abgeschlossen ist.");

    [HttpPost("{id:guid}/storno", Name = "StornoBuchung")]
    [EndpointSummary("Cancels a Buchung of a closed year (or a festgeschriebene) with a new one of negated amounts in the open year; the original stays as it is. While its year is open a Buchung is changed or deleted instead, and this is refused.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> StornoAsync(
        Guid id,
        [FromBody] StornoEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.StornoAsync(id, eingabe, cancellationToken),
            "Ein Storno lässt sich nicht stornieren, und ein Vorschlag zählt noch nirgends. Soll ein Storno weg, lässt es sich löschen, solange sein Jahr nicht abgeschlossen ist.");

    [HttpPut("{id:guid}/ea-jahr", Name = "SetBuchungEaJahr")]
    [EndpointSummary("Assigns a Buchung paid within 15 days of the turn of the year to the neighbouring year of the Einnahmen-Ausgaben-Rechnung, or back to the year of payment. Also once reported, never in a closed year.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> SetEaJahrAsync(
        Guid id,
        [FromBody] EaJahrEingabe eingabe,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(
            await buchungen.ZuordnenEaJahrAsync(id, eingabe, cancellationToken),
            "Ein Storno zählt im Jahr seiner eigenen Zahlung, und ein Vorschlag zählt noch nirgends. Einem anderen Jahr zuordnen lässt sich nur eine bestätigte Buchung.");

    [HttpPost("einordnung", Name = "EinordnenBuchung")]
    [EndpointSummary("Says for a Buchung being typed where it would count and which day decides that, whether its period is reported (then it shows as a difference to the report), whether it may count in a neighbouring year and which positions probably belong into the Anlagenverzeichnis. Saves nothing.")]
    public async Task<Ok<BuchungEinordnung>> EinordnenAsync([FromBody] EinordnungFrage frage, CancellationToken cancellationToken) =>
        TypedResults.Ok(await buchungen.EinordnenAsync(frage, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteBuchung")]
    [EndpointSummary("Deletes a confirmed Buchung while its year is not closed, also once reported: its Belege wait again, its bank lines are ungeklärt again, the report keeps its figures. Refused for a Storno pair or a Wirtschaftsgut.")]
    public async Task<Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        BuchungAnswers.From(await buchungen.DeleteAsync(id, version, cancellationToken), NotPossible);
}
