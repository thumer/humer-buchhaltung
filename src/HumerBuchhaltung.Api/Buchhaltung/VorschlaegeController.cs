using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>
/// The Eingang of a Mandant: the open Vorschläge, changing one, and confirming or rejecting several
/// at once, with undo. Vorschläge are handed in by importers through the service, not here.
/// </summary>
[Route(MandantRoute + "/vorschlaege")]
public sealed class VorschlaegeController(IVorschlagService vorschlaege) : MandantScopedController
{
    [HttpGet(Name = "ListVorschlaege")]
    [EndpointSummary("Lists the open Vorschläge of the Eingang with origin, period, duplicate hints and the rules they break as they are.")]
    public async Task<Ok<IReadOnlyList<VorschlagAntwort>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok<IReadOnlyList<VorschlagAntwort>>([.. (await vorschlaege.ListAsync(cancellationToken)).Select(VorschlagAntwort.From)]);

    [HttpGet("{id:guid}", Name = "GetVorschlag")]
    [EndpointSummary("Returns one open Vorschlag of the Eingang.")]
    public async Task<Results<Ok<VorschlagAntwort>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await vorschlaege.GetAsync(id, cancellationToken) is { } view
            ? TypedResults.Ok(VorschlagAntwort.From(view))
            : BuchungAnswers.Describe(BuchungResult.Failed(BuchungFailure.NotFound), VorschlagAnswers.Texts).AsProblem();

    [HttpPut("{id:guid}", Name = "UpdateVorschlag")]
    [EndpointSummary("Changes an open Vorschlag without confirming it, based on the version read.")]
    public async Task<Results<Ok<VorschlagAntwort>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        [FromBody] BuchungEingabe eingabe,
        CancellationToken cancellationToken)
    {
        var result = await vorschlaege.ChangeAsync(id, eingabe, cancellationToken);
        if (result.Value is { } view)
        {
            return TypedResults.Ok(VorschlagAntwort.From(view));
        }

        var refusal = BuchungAnswers.Describe(result.Refusal!, VorschlagAnswers.Texts);
        return refusal.IsValidation ? refusal.AsValidationProblem() : refusal.AsProblem();
    }

    [HttpPost("confirm", Name = "ConfirmVorschlaege")]
    [EndpointSummary("Confirms Vorschläge as the signed-in person, each checked like a Buchung entered by hand; all of them or none.")]
    public async Task<Results<Ok<IReadOnlyList<BuchungView>>, ValidationProblem, ProblemHttpResult>> ConfirmAsync(
        [FromBody] VorschlaegeBestaetigen eingabe,
        CancellationToken cancellationToken) =>
        VorschlagAnswers.CheckSelection(eingabe.Vorschlaege?.Select(entry => entry.Id), "einen Vorschlag") is { } invalid
            ? invalid
            : VorschlagAnswers.From(await vorschlaege.ConfirmAsync(eingabe.Vorschlaege!, cancellationToken), buchung => buchung, VorschlagAnswers.Texts);

    [HttpPost("reject", Name = "RejectVorschlaege")]
    [EndpointSummary("Rejects Vorschläge; their Belege return to the Belegprüfung. Answers with the Vorschläge as they were, for undo. All of them or none.")]
    public async Task<Results<Ok<IReadOnlyList<VorschlagAntwort>>, ValidationProblem, ProblemHttpResult>> RejectAsync(
        [FromBody] VorschlaegeAuswahl eingabe,
        CancellationToken cancellationToken) =>
        VorschlagAnswers.CheckSelection(eingabe.Vorschlaege?.Select(entry => entry.Id), "einen Vorschlag") is { } invalid
            ? invalid
            : VorschlagAnswers.From(await vorschlaege.RejectAsync(eingabe.Vorschlaege!, cancellationToken), VorschlagAntwort.From, VorschlagAnswers.Texts);

    [HttpPost("unconfirm", Name = "UnconfirmVorschlaege")]
    [EndpointSummary("Takes confirmations from the Eingang back, shortly after and by the same person; each Buchung becomes a Vorschlag again. All of them or none.")]
    public async Task<Results<Ok<IReadOnlyList<VorschlagAntwort>>, ValidationProblem, ProblemHttpResult>> UnconfirmAsync(
        [FromBody] VorschlaegeAuswahl eingabe,
        CancellationToken cancellationToken) =>
        VorschlagAnswers.CheckSelection(eingabe.Vorschlaege?.Select(entry => entry.Id), "eine Buchung") is { } invalid
            ? invalid
            : VorschlagAnswers.From(await vorschlaege.UnconfirmAsync(eingabe.Vorschlaege!, cancellationToken), VorschlagAntwort.From, VorschlagAnswers.Zuruecknehmen);

    [HttpPost("restore", Name = "RestoreVorschlaege")]
    [EndpointSummary("Undoes a rejection shortly after, by the same person: the Vorschläge come back as Vorschläge, with origin and arrival from the change log.")]
    public async Task<Results<Ok<IReadOnlyList<VorschlagAntwort>>, ValidationProblem, ProblemHttpResult>> RestoreAsync(
        [FromBody] VorschlaegeWiederherstellen eingabe,
        CancellationToken cancellationToken) =>
        VorschlagAnswers.CheckSelection(eingabe.Vorschlaege?.Select(entry => entry.Id), "einen Vorschlag") is { } invalid
            ? invalid
            : VorschlagAnswers.From(await vorschlaege.RestoreAsync(eingabe.Vorschlaege!, cancellationToken), VorschlagAntwort.From, VorschlagAnswers.Wiederherstellen);
}
