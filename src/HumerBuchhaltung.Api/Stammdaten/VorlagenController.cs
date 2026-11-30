using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Domain.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>
/// The Vorlagen of a Mandant: listed and changed like all master data, plus what they are for: which
/// expected Buchungen are missing, and a Buchung prepared from one of them.
/// </summary>
[Route(MandantRoute + "/vorlagen")]
public sealed class VorlagenController(IStammdatenService store, IVorlagenService vorlagen) : StammdatenController<Vorlage, VorlageData>(store)
{
    [HttpGet("fehlend/{jahr:int:range(2000,2100)}", Name = "ListFehlendeBuchungen")]
    [EndpointSummary("Returns the periods of a year for which a Vorlage expects a Buchung that is missing, up to today after the grace period.")]
    public async Task<Ok<IReadOnlyList<FehlendeVorlageBuchung>>> ListFehlendeAsync(int jahr, CancellationToken cancellationToken) =>
        TypedResults.Ok(await vorlagen.ListFehlendeAsync(jahr, cancellationToken));

    [HttpGet("{id:guid}/buchung", Name = "GetBuchungAusVorlage")]
    [EndpointSummary("Returns a Buchung prepared from a Vorlage for the form, dated today; nothing is stored.")]
    public async Task<Results<Ok<Stored<BuchungAusVorlageData>>, ValidationProblem, ProblemHttpResult>> GetBuchungAsync(
        Guid id,
        DateOnly? leistungsdatum,
        decimal? brutto,
        CancellationToken cancellationToken) =>
        StammdatenAnswers.From(await vorlagen.BuchungAusVorlageAsync(id, leistungsdatum, brutto, cancellationToken));
}
