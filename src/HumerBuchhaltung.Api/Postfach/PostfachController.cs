using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Postfach;

/// <summary>
/// „Aus dem Postfach“ of a Mandant: what was fetched from its folders and what of it was not taken over, fetching now,
/// ticking a mail off, taking over an attachment the pre-check held back, moving a Beleg from the mailbox to another Mandant
/// of the same person, dismissing the hint about the firm of a Beleg, and deciding about an attachment of a shared folder that
/// waits for a person. Nothing here books, and nothing changes in the mailbox.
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

    [HttpPost("belege/{belegId:guid}/hinweis-erledigt", Name = "DismissPostfachHinweis")]
    [EndpointSummary("Says that a Beleg from the mailbox is right in this Mandant: its hint about the firm is no longer shown.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> DismissHintAsync(Guid belegId, CancellationToken cancellationToken) =>
        Answer(await postfach.HinweisErledigenAsync(belegId, cancellationToken));

    /// <remarks>
    /// Only for a person working in every Mandant of the shared folder; for anyone else the attachment does not exist (404).
    /// The target must be one of the Mandanten of that folder, else 400 on <c>mandantId</c>.
    /// </remarks>
    [HttpPost("zuordnungen/{zuordnungId:guid}/zuordnen", Name = "AssignPostfachZuordnung")]
    [EndpointSummary("Assigns an attachment of a shared folder that waits for a person to one of the folder's Mandanten: fetches it from the mailbox again and stores it there as a Beleg.")]
    public async Task<Results<Ok<PostfachZugeordnet>, ValidationProblem, ProblemHttpResult>> AssignAsync(Guid zuordnungId, PostfachZuordnen request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Answer(await postfach.ZuordnenAsync(zuordnungId, request.MandantId, cancellationToken), zielFeld: "mandantId");
    }

    [HttpPost("zuordnungen/{zuordnungId:guid}/verwerfen", Name = "DiscardPostfachZuordnung")]
    [EndpointSummary("Says that an attachment of a shared folder that waits for a person is no Beleg: nothing is stored, and what was kept of its mail is forgotten.")]
    public async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DiscardAsync(Guid zuordnungId, CancellationToken cancellationToken)
    {
        var result = await postfach.VerwerfenAsync(zuordnungId, cancellationToken);
        return result.Failure is not { } failure
            ? TypedResults.NoContent()
            : Fehler<Results<NoContent, ValidationProblem, ProblemHttpResult>>(failure, result.Problem, "zielMandantId", invalid => invalid, problem => problem);
    }

    /// <remarks>
    /// Fetched from the mailbox for this answer only and never stored; served like the file of a Beleg
    /// (<see cref="SecurityHeaders.ForStoredDocument"/>), the type from the content.
    /// </remarks>
    [HttpGet("zuordnungen/{zuordnungId:guid}/datei", Name = "GetPostfachZuordnungDatei")]
    [EndpointSummary("Streams the file of an attachment of a shared folder that waits for a person, fetched from the mailbox for this answer only.")]
    public async Task<IResult> GetZuordnungFileAsync(Guid zuordnungId, bool? download, CancellationToken cancellationToken)
    {
        var result = await postfach.ZuordnungDateiAsync(zuordnungId, cancellationToken);
        if (result.Failure is { } failure)
        {
            return Fehler<IResult>(failure, result.Problem, "zielMandantId", invalid => invalid, problem => problem);
        }

        var datei = result.Value!;
        SecurityHeaders.ForStoredDocument(Response);
        var disposition = new ContentDispositionHeaderValue(download == true ? "attachment" : "inline");
        disposition.SetHttpFileName(datei.FileName ?? DefaultFileName(datei.MediaType));
        Response.Headers.ContentDisposition = disposition.ToString();
        return TypedResults.Stream(
            datei.Content,
            datei.MediaType,
            entityTag: new EntityTagHeaderValue($"\"{datei.Sha256}\""),
            enableRangeProcessing: true);
    }

    private static string DefaultFileName(string mediaType) =>
        $"anhang{mediaType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => string.Empty,
        }}";

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Answer<T>(PostfachImportResult<T> result, string zielFeld = "zielMandantId") =>
        result.Failure is not { } failure
            ? TypedResults.Ok(result.Value!)
            : Fehler<Results<Ok<T>, ValidationProblem, ProblemHttpResult>>(failure, result.Problem, zielFeld, invalid => invalid, problem => problem);

    private static TResult Fehler<TResult>(
        PostfachImportFailure failure,
        string? problem,
        string zielFeld,
        Func<ValidationProblem, TResult> invalid,
        Func<ProblemHttpResult, TResult> other)
    {
        var detail = problem ?? PostfachTexte.Fehler(failure);
        return failure switch
        {
            PostfachImportFailure.NotFound => other(TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden", detail: detail)),

            // The same answer for a Mandant that does not exist and one the person does not work in.
            PostfachImportFailure.ZielNichtGefunden => invalid(InvalidInput.Field(zielFeld, detail)),

            // As when deleting a Beleg for good (BelegeController.DeleteAsync), so that the page asks the same way.
            PostfachImportFailure.VorschlagDerErkennung => other(TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorschlag im Eingang",
                detail: detail,
                extensions: new Dictionary<string, object?> { ["vorschlag"] = true })),
            PostfachImportFailure.NichtErreichbar => other(TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Postfach nicht erreichbar", detail: detail)),
            PostfachImportFailure.KeinOrdner
                or PostfachImportFailure.LaeuftGerade
                or PostfachImportFailure.PostfachGestoert
                or PostfachImportFailure.NichtMehrVorhanden
                or PostfachImportFailure.NichtUebernehmbar
                or PostfachImportFailure.KeinPostfachBeleg
                or PostfachImportFailure.NichtVerschiebbar
                or PostfachImportFailure.SchonEntschieden
                or PostfachImportFailure.Conflict => other(TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Nicht möglich", detail: detail)),
            _ => throw UnexpectedOutcome.Of(failure),
        };
    }
}
