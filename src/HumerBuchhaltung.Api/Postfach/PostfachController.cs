using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Postfach;

/// <summary>
/// „Aus dem Postfach“ of a Mandant: what was fetched from its folders and what of it was not taken over, fetching now,
/// ticking a mail off, taking over an attachment the pre-check held back, and moving a Beleg from the mailbox to another
/// Mandant of the same person. Nothing here books, and nothing changes in the mailbox.
/// </summary>
[Route(MandantRoute + "/postfach")]
public sealed class PostfachController(IPostfachImportService postfach) : MandantScopedController
{
    [HttpGet(Name = "GetPostfach")]
    [EndpointSummary("Returns the folders of the Mandant in its mailbox, the fetched mails with something not taken over (oldest first) and the last fetched ones.")]
    public async Task<Ok<PostfachUebersicht>> GetAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await postfach.UebersichtAsync(cancellationToken));

    /// <remarks>The recognition of what was taken over runs afterwards in the background; the answer does not wait for it.</remarks>
    [HttpPost("abholen", Name = "FetchPostfach")]
    [EndpointSummary("Fetches what is new in the folders of the Mandant now: every PDF or picture becomes a Beleg „noch nicht gebucht“; a mail fetched before is never fetched again.")]
    public async Task<Results<Ok<PostfachAbholErgebnis>, ValidationProblem, ProblemHttpResult>> FetchAsync(CancellationToken cancellationToken) =>
        Answer(await postfach.AbholenAsync(cancellationToken));

    [HttpPost("nachrichten/{nachrichtId:guid}/erledigt", Name = "CompletePostfachNachricht")]
    [EndpointSummary("Ticks a fetched mail off: what of it was not taken over needs no further look.")]
    public async Task<Results<Ok<PostfachNachrichtView>, ValidationProblem, ProblemHttpResult>> CompleteAsync(Guid nachrichtId, CancellationToken cancellationToken) =>
        Answer(await postfach.ErledigtAsync(nachrichtId, cancellationToken));

    [HttpPost("anhaenge/{anhangId:guid}/uebernehmen", Name = "TakePostfachAnhang")]
    [EndpointSummary("Takes over an attachment the pre-check held back as no Beleg: fetches it from the mailbox again and stores it as a Beleg.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> TakeAsync(Guid anhangId, CancellationToken cancellationToken) =>
        Answer(await postfach.DochUebernehmenAsync(anhangId, cancellationToken));

    /// <remarks>
    /// Like deleting a Beleg for good, so the page confirms first. <c>mitVorschlag</c> is the consent to reject the Vorschlag
    /// the recognition made of the Beleg; without it such a Beleg is refused with <c>vorschlag: true</c>, as on delete.
    /// </remarks>
    [HttpPost("belege/{belegId:guid}/verschieben", Name = "MovePostfachBeleg")]
    [EndpointSummary("Moves a Beleg that came from the mailbox to another Mandant of the same person, as long as it could still be deleted for good here.")]
    public async Task<Results<Ok<PostfachVerschoben>, ValidationProblem, ProblemHttpResult>> MoveAsync(Guid belegId, PostfachBelegVerschieben request, CancellationToken cancellationToken) =>
        Answer(await postfach.VerschiebenAsync(belegId, request, cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Answer<T>(PostfachImportResult<T> result)
    {
        if (result.Failure is not { } failure)
        {
            return TypedResults.Ok(result.Value!);
        }

        var detail = result.Problem ?? PostfachTexte.Fehler(failure);
        return failure switch
        {
            PostfachImportFailure.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden", detail: detail),

            // The same answer for a Mandant that does not exist and one the person does not work in.
            PostfachImportFailure.ZielNichtGefunden => InvalidInput.Field("zielMandantId", detail),

            // As when deleting a Beleg for good (BelegeController.DeleteAsync), so that the page asks the same way.
            PostfachImportFailure.VorschlagDerErkennung => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorschlag im Eingang",
                detail: detail,
                extensions: new Dictionary<string, object?> { ["vorschlag"] = true }),
            PostfachImportFailure.NichtErreichbar => TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Postfach nicht erreichbar", detail: detail),
            PostfachImportFailure.KeinOrdner
                or PostfachImportFailure.LaeuftGerade
                or PostfachImportFailure.PostfachGestoert
                or PostfachImportFailure.NichtMehrVorhanden
                or PostfachImportFailure.NichtUebernehmbar
                or PostfachImportFailure.KeinPostfachBeleg
                or PostfachImportFailure.NichtVerschiebbar
                or PostfachImportFailure.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Nicht möglich", detail: detail),
            _ => throw UnexpectedOutcome.Of(failure),
        };
    }
}
