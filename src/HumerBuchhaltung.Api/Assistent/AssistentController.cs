using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Assistent;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Assistent;

/// <summary>
/// The Assistent of a Mandant: shared threads, questions answered from the data of the Mandant, and the cards of its
/// answers, which only a person takes over. Every person of the Mandant sees and continues every thread.
/// </summary>
/// <remarks>
/// Sending a question is bounded per person (<see cref="AssistentRateLimit"/>), not by <c>AuthRateLimit</c>: it checks no
/// password, code or token. A question is answered to its end even when the request is gone; the thread shows the answer
/// when it is read again, and while it runs (<see cref="AssistentThreadView.Lauf"/>) what the Assistent does.
/// </remarks>
[Route(MandantRoute + "/assistent")]
public sealed class AssistentController(IAssistentService assistent) : MandantScopedController
{
    [HttpGet(Name = "GetAssistentStatus")]
    [EndpointSummary("Says whether the Assistent is set up, which model answers, and the tokens of this month with the limit and the estimated cost.")]
    public async Task<Ok<AssistentStatus>> GetStatusAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await assistent.StatusAsync(cancellationToken));

    [HttpGet("threads", Name = "ListAssistentThreads")]
    [EndpointSummary("Lists the threads of the Mandant, the most recently active first; with archiviert=true the archived ones.")]
    public async Task<Ok<IReadOnlyList<AssistentThreadKopf>>> ListAsync([FromQuery] bool archiviert, CancellationToken cancellationToken) =>
        TypedResults.Ok(await assistent.ListAsync(archiviert, cancellationToken));

    [HttpPost("threads", Name = "CreateAssistentThread")]
    [EndpointSummary("Begins a thread; without a title it takes the beginning of its first question. Opened for a Prüfhinweis, it keeps the way back to it.")]
    public async Task<Results<Ok<AssistentThreadView>, ValidationProblem, ProblemHttpResult>> CreateAsync([FromBody] AssistentThreadEingabe eingabe, CancellationToken cancellationToken) =>
        AssistentAnswers.From(await assistent.CreateAsync(eingabe, cancellationToken));

    [HttpGet("threads/{id:guid}", Name = "GetAssistentThread")]
    [EndpointSummary("Returns a thread with its messages, the cited Vorgänge, the cards and their state, and the answer that is being written.")]
    public async Task<Results<Ok<AssistentThreadView>, NotFound>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await assistent.GetAsync(id, cancellationToken) is { } view ? TypedResults.Ok(view) : TypedResults.NotFound();

    [HttpPut("threads/{id:guid}", Name = "UpdateAssistentThread")]
    [EndpointSummary("Renames a thread or archives it (or takes it back), based on the version read. A thread is never deleted.")]
    public async Task<Results<Ok<AssistentThreadKopf>, ValidationProblem, ProblemHttpResult>> UpdateAsync(Guid id, [FromBody] AssistentThreadAenderung aenderung, CancellationToken cancellationToken) =>
        AssistentAnswers.From(await assistent.UpdateAsync(id, aenderung, cancellationToken));

    [HttpPost("threads/{id:guid}/nachrichten", Name = "SendAssistentNachricht")]
    [TypeFilter<AssistentRateLimitFilter>]
    [EndpointSummary("Asks a question in a thread; the Assistent reads the data of the Mandant through its tools and answers. Never books or changes anything.")]
    public async Task<Results<Ok<AssistentThreadView>, ValidationProblem, ProblemHttpResult>> SendenAsync(Guid id, [FromBody] AssistentFrage frage, CancellationToken cancellationToken) =>
        AssistentAnswers.From(await assistent.SendenAsync(id, frage, cancellationToken));

    [HttpPost("karten/{id:guid}/uebernahme", Name = "TakeOverAssistentKarte")]
    [EndpointSummary("Takes a card over as the signed-in person: a new Buchung goes into the Eingang as a Vorschlag, a change of a Kategorie changes the Buchung.")]
    public async Task<Results<Ok<AssistentKarteView>, ValidationProblem, ProblemHttpResult>> UebernehmenAsync(Guid id, [FromBody] AssistentKartenSchritt schritt, CancellationToken cancellationToken) =>
        AssistentAnswers.From(await assistent.UebernehmenAsync(id, schritt, cancellationToken));

    [HttpPost("karten/{id:guid}/verwerfen", Name = "DiscardAssistentKarte")]
    [EndpointSummary("Discards a card; nothing changes in the books.")]
    public async Task<Results<Ok<AssistentKarteView>, ValidationProblem, ProblemHttpResult>> VerwerfenAsync(Guid id, [FromBody] AssistentKartenSchritt schritt, CancellationToken cancellationToken) =>
        AssistentAnswers.From(await assistent.VerwerfenAsync(id, schritt, cancellationToken));
}
