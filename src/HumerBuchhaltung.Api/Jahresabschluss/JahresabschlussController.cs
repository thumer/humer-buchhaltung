using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Jahresabschluss;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Jahresabschluss;

/// <summary>Closing a Veranlagungsjahr of a Mandant: its state with the checklist, and the closing itself, which stays.</summary>
[Route(MandantRoute + "/jahresabschluss")]
public sealed class JahresabschlussController(IJahresabschlussService jahresabschluss) : MandantScopedController
{
    [HttpGet("{jahr:int}", Name = "GetJahresabschluss")]
    [EndpointSummary("Reads where a year stands: closed (by whom, when), or the checklist calculated by the server with what hinders closing, and the state to close on.")]
    public async Task<Results<Ok<JahresabschlussStand>, ValidationProblem>> GetAsync(int jahr, CancellationToken cancellationToken) =>
        await jahresabschluss.GetAsync(jahr, cancellationToken) is { } stand
            ? TypedResults.Ok(stand)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");

    [HttpPost("{jahr:int}", Name = "CreateJahresabschluss")]
    [EndpointSummary("Closes the year for good: festschreibt its Buchungen and records the closing, when it is confirmed, nothing hinders and the state is the one read. Never taken back.")]
    public async Task<Results<Ok<JahresabschlussStand>, ValidationProblem, ProblemHttpResult>> AbschliessenAsync(
        int jahr,
        [FromBody] JahresabschlussEingabe eingabe,
        CancellationToken cancellationToken) =>
        JahresabschlussAnswers.From(await jahresabschluss.AbschliessenAsync(jahr, eingabe, cancellationToken));
}
