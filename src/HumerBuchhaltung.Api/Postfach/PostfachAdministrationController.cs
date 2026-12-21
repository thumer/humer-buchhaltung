using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HumerBuchhaltung.Api.Postfach;

public sealed record BeginPostfachVerbindungRequest(PostfachAnbieter? Anbieter);

/// <summary>What the provider sent back in the fragment of the return page; handed in once.</summary>
public sealed record CompletePostfachVerbindungRequest(string? State, string? Code);

/// <summary>
/// Connecting mailboxes and saying which folder belongs to which Mandant. For administrators; shows no mail and no Beleg.
/// Identifiers of folders travel in the body, never in the address.
/// </summary>
[Route("api/admin/postfach")]
public sealed class PostfachAdministrationController(IPostfachVerwaltungService verwaltung) : AdminApiController
{
    [HttpGet(Name = "GetPostfachVerwaltung")]
    [EndpointSummary("Returns whether the Postfachimport is set up, the connected mailboxes and the folders of every Mandant.")]
    public async Task<Ok<PostfachVerwaltungView>> GetAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await verwaltung.UebersichtAsync(cancellationToken));

    [HttpPost("verbindungen", Name = "BeginPostfachVerbindung")]
    [EndpointSummary("Starts connecting a mailbox of Microsoft or Google: returns the address at the provider the browser goes to.")]
    public async Task<Results<Ok<PostfachAnmeldungBeginn>, ProblemHttpResult>> BeginAsync(
        BeginPostfachVerbindungRequest request,
        CancellationToken cancellationToken) =>
        request.Anbieter is { } anbieter
            ? Answer(await verwaltung.VerbindenBeginnenAsync(anbieter, cancellationToken), PostfachVerwaltungTexte.AnbieterFehlt)
            : Refuse(PostfachVerwaltungFailure.Ungueltig, PostfachVerwaltungTexte.AnbieterFehlt);

    [HttpPost("verbindungen/abschluss", Name = "CompletePostfachVerbindung")]
    [EnableRateLimiting(AuthRateLimit.Policy)]
    [EndpointSummary("Completes connecting a mailbox with what the provider sent back; connecting an account again continues its connection and folders.")]
    public async Task<Results<Ok<PostfachVerbindungView>, ProblemHttpResult>> CompleteAsync(
        CompletePostfachVerbindungRequest request,
        CancellationToken cancellationToken) =>
        Answer(await verwaltung.VerbindenAbschliessenAsync(request.State, request.Code, cancellationToken), PostfachVerwaltungTexte.AnmeldungUnvollstaendig);

    [HttpDelete("verbindungen/{verbindungId:guid}", Name = "DisconnectPostfachVerbindung")]
    [EndpointSummary("Disconnects a mailbox: its access is removed for good and nothing is fetched any more; its folders stay assigned.")]
    public async Task<Results<Ok<PostfachVerbindungView>, ProblemHttpResult>> DisconnectAsync(Guid verbindungId, CancellationToken cancellationToken) =>
        Answer(await verwaltung.TrennenAsync(verbindungId, cancellationToken));

    [HttpGet("verbindungen/{verbindungId:guid}/ordner", Name = "ListPostfachOrdner")]
    [EndpointSummary("Lists the folders of a connected mailbox, each with the Mandant that has it already.")]
    public async Task<Results<Ok<IReadOnlyList<PostfachOrdnerWahl>>, ProblemHttpResult>> ListOrdnerAsync(Guid verbindungId, CancellationToken cancellationToken) =>
        Answer(await verwaltung.OrdnerListeAsync(verbindungId, cancellationToken));

    [HttpPut("mandanten/{id:guid}/ordner", Name = "AssignPostfachOrdner")]
    [EndpointSummary("Assigns a folder of a connected mailbox to a Mandant, or changes from which day on it is fetched; refused when another Mandant has it.")]
    public async Task<Results<Ok<PostfachOrdnerView>, ProblemHttpResult>> AssignOrdnerAsync(
        Guid id,
        PostfachOrdnerZuordnen request,
        CancellationToken cancellationToken) =>
        Answer(await verwaltung.OrdnerZuordnenAsync(id, request, cancellationToken));

    [HttpDelete("mandanten/{id:guid}/ordner/{ordnerId:guid}", Name = "ReleasePostfachOrdner")]
    [EndpointSummary("Releases a folder of a Mandant: nothing is fetched from it any more; what was fetched stays.")]
    public async Task<Results<Ok<PostfachOrdnerView>, ProblemHttpResult>> ReleaseOrdnerAsync(Guid id, Guid ordnerId, CancellationToken cancellationToken) =>
        Answer(await verwaltung.OrdnerLoesenAsync(id, ordnerId, cancellationToken));

    [HttpPut("sammelordner", Name = "SetUpPostfachSammelordner")]
    [EndpointSummary("Sets up a folder of a connected mailbox as shared by several Mandanten, or changes its Mandanten (in order: the first carries the use of the language model for the folder) or its day; needs the language model, refused when a Mandant has the folder. A change of a shared folder in use keeps its path and works without the mailbox.")]
    public async Task<Results<Ok<PostfachSammelordnerView>, ProblemHttpResult>> SetUpSammelordnerAsync(
        PostfachSammelordnerEinrichten request,
        CancellationToken cancellationToken) =>
        Answer(await verwaltung.SammelordnerEinrichtenAsync(request, cancellationToken), PostfachVerwaltungTexte.SammelordnerUnvollstaendig);

    [HttpDelete("sammelordner/{sammelordnerId:guid}", Name = "ReleasePostfachSammelordner")]
    [EndpointSummary("Releases a shared folder: nothing is looked at any more; what waits for a person to choose its Mandant stays decidable.")]
    public async Task<Results<Ok<PostfachSammelordnerView>, ProblemHttpResult>> ReleaseSammelordnerAsync(Guid sammelordnerId, CancellationToken cancellationToken) =>
        Answer(await verwaltung.SammelordnerLoesenAsync(sammelordnerId, cancellationToken));

    /// <summary>The value, or the refusal with its German sentence; <paramref name="ungueltig"/> replaces the general one for incomplete input.</summary>
    private static Results<Ok<T>, ProblemHttpResult> Answer<T>(PostfachVerwaltungResult<T> result, PostfachVerwaltungFehlertext? ungueltig = null) =>
        result.Failure is { } failure
            ? Refuse(failure, failure == PostfachVerwaltungFailure.Ungueltig ? ungueltig : null)
            : TypedResults.Ok(result.Value!);

    private static ProblemHttpResult Refuse(PostfachVerwaltungFailure failure, PostfachVerwaltungFehlertext? text = null)
    {
        var (titel, satz) = text ?? PostfachVerwaltungTexte.Fehler(failure);
        return TypedResults.Problem(
            statusCode: failure switch
            {
                PostfachVerwaltungFailure.NotFound => StatusCodes.Status404NotFound,
                PostfachVerwaltungFailure.Ungueltig => StatusCodes.Status400BadRequest,
                PostfachVerwaltungFailure.NichtErreichbar => StatusCodes.Status503ServiceUnavailable,
                PostfachVerwaltungFailure.NichtEingerichtet
                    or PostfachVerwaltungFailure.AnmeldungAbgelaufen
                    or PostfachVerwaltungFailure.AnmeldungAbgelehnt
                    or PostfachVerwaltungFailure.NichtVerbunden
                    or PostfachVerwaltungFailure.OrdnerNichtGefunden
                    or PostfachVerwaltungFailure.OrdnerVergeben
                    or PostfachVerwaltungFailure.SprachmodellFehlt => StatusCodes.Status409Conflict,
                _ => throw UnexpectedOutcome.Of(failure),
            },
            title: titel,
            detail: satz,
            extensions: new Dictionary<string, object?> { ["grund"] = failure.ToString() });
    }
}
