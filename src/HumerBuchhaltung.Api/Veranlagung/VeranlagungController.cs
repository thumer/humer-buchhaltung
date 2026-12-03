using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Veranlagung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Veranlagung;

/// <summary>
/// The Arbeitnehmerveranlagung of a Mandant: the Ausfüllhilfe of a year for the form L 1, its settings, the marking as
/// submitted, and the standard Kategorien. Open to every Mandant; the menu offers it to a Privatperson. The PDF of the
/// Ausfüllhilfe is an export (<c>/export/pdf/veranlagung</c>).
/// </summary>
[Route(MandantRoute + "/veranlagung")]
public sealed class VeranlagungController(IVeranlagungService veranlagung) : MandantScopedController
{
    [HttpGet(Name = "GetVeranlagung")]
    [EndpointSummary("Returns the Ausfüllhilfe of the Arbeitnehmerveranlagung of a year: lines with Kennzahl and Herleitung, hints, deadlines, the Einreichung and what changed since; a year without rules names the years that have them.")]
    public async Task<Results<Ok<VeranlagungView>, ValidationProblem>> GetAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await veranlagung.GetAsync(year, cancellationToken) is { } view
            ? TypedResults.Ok(view)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpPut("einstellungen", Name = "SetVeranlagungEinstellungen")]
    [EndpointSummary("Stores the settings of a year (furniture carried forward, agreement on Telearbeit, note) based on the version read; 0 for none stored yet.")]
    public async Task<Results<Ok<VeranlagungEinstellungen>, ValidationProblem, ProblemHttpResult>> SetEinstellungenAsync(
        [FromQuery] int? jahr,
        [FromBody] VeranlagungEinstellungenEingabe eingabe,
        CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return VeranlagungAnswers.From(await veranlagung.SetEinstellungenAsync(year, eingabe, cancellationToken));
    }

    [HttpPost("einreichungen", Name = "CreateVeranlagungEinreichung")]
    [EndpointSummary("Marks the year as submitted in FinanzOnline with the figures calculated now; a second one corrects the valid one and names it.")]
    public async Task<Results<Ok<VeranlagungEinreichungView>, ValidationProblem, ProblemHttpResult>> EinreichenAsync(
        [FromBody] VeranlagungEinreichungEingabe eingabe,
        CancellationToken cancellationToken) =>
        VeranlagungAnswers.From(await veranlagung.EinreichenAsync(eingabe, cancellationToken));

    [HttpPost("einreichungen/{id:guid}/zuruecknahme", Name = "ZuruecknehmenVeranlagungEinreichung")]
    [EndpointSummary("Takes the valid Einreichung of a year back with a reason; its figures stay as they were.")]
    public async Task<Results<Ok<VeranlagungEinreichungView>, ValidationProblem, ProblemHttpResult>> ZuruecknehmenAsync(
        Guid id,
        [FromBody] VeranlagungZuruecknahmeEingabe eingabe,
        CancellationToken cancellationToken) =>
        VeranlagungAnswers.From(await veranlagung.ZuruecknehmenAsync(id, eingabe, cancellationToken));

    [HttpPost("standardkategorien", Name = "CreateVeranlagungStandardkategorien")]
    [EndpointSummary("Creates the standard Kategorien of an Arbeitnehmerveranlagung the Mandant does not have yet and lists what was created and what was there.")]
    public async Task<Ok<StandardkategorienErgebnis>> StandardkategorienAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await veranlagung.StandardkategorienAsync(cancellationToken));
}
