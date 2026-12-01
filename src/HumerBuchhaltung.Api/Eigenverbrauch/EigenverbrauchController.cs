using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Eigenverbrauch;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Eigenverbrauch;

/// <summary>
/// The Eigenverbrauch of a Mandant per year and site: settings, sources of the quantities, the supplier's
/// invoices, the calculation with its findings, and taking a year over into the books with the PDF annex.
/// Every change answers with the whole year as it is then.
/// </summary>
[Route(MandantRoute + "/eigenverbrauch")]
public sealed class EigenverbrauchController(IEigenverbrauchService eigenverbrauch) : MandantScopedController
{
    private const string Jahr = "{jahr:int}/{standortId:guid}";

    [HttpGet(Name = "GetEigenverbrauch")]
    [EndpointSummary("Returns the Eigenverbrauch of a year and site (without a site: the one with the house meter) with the calculation and its findings.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> GetAsync([FromQuery] int? jahr, [FromQuery] Guid? standortId, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await eigenverbrauch.GetAsync(year, standortId, cancellationToken) is { } result
            ? EigenverbrauchAnswers.From(result)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpPut(Jahr + "/einstellungen", Name = "UpdateEigenverbrauchEinstellungen")]
    [EndpointSummary("Changes the settings of the year: price components and Umsatzsteuer treatment, each with its reason.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> EinstellungenAsync(
        int jahr,
        Guid standortId,
        [FromBody] EigenverbrauchEinstellungenEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.ChangeEinstellungenAsync(jahr, standortId, eingabe, cancellationToken));

    [HttpPost(Jahr + "/quellen", Name = "CreateEigenverbrauchQuelle")]
    [EndpointSummary("Adds a source for a quantity; the first source of a quantity is chosen by itself.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> CreateQuelleAsync(
        int jahr,
        Guid standortId,
        [FromBody] EigenverbrauchQuelleEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.AddQuelleAsync(jahr, standortId, eingabe, cancellationToken));

    [HttpPut(Jahr + "/quellen/{id:guid}", Name = "UpdateEigenverbrauchQuelle")]
    [EndpointSummary("Changes a source based on the version of the year read.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> UpdateQuelleAsync(
        int jahr,
        Guid standortId,
        Guid id,
        [FromBody] EigenverbrauchQuelleEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.ChangeQuelleAsync(jahr, standortId, id, eingabe, cancellationToken));

    [HttpDelete(Jahr + "/quellen/{id:guid}", Name = "DeleteEigenverbrauchQuelle")]
    [EndpointSummary("Removes a source based on the version of the year read.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> DeleteQuelleAsync(
        int jahr,
        Guid standortId,
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.RemoveQuelleAsync(jahr, standortId, id, version, cancellationToken));

    [HttpPost(Jahr + "/quellen/{id:guid}/wahl", Name = "ChooseEigenverbrauchQuelle")]
    [EndpointSummary("Makes the source the valid figure of its quantity.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> WaehleQuelleAsync(
        int jahr,
        Guid standortId,
        Guid id,
        [FromBody] EigenverbrauchWahlEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.WaehleQuelleAsync(jahr, standortId, id, eingabe.Version, cancellationToken));

    [HttpPost(Jahr + "/rechnungen", Name = "CreateEigenverbrauchRechnung")]
    [EndpointSummary("Adds an invoice of the electricity supplier: period, supplier, kWh and energy cost net.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> CreateRechnungAsync(
        int jahr,
        Guid standortId,
        [FromBody] EigenverbrauchRechnungEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.AddRechnungAsync(jahr, standortId, eingabe, cancellationToken));

    [HttpPut(Jahr + "/rechnungen/{id:guid}", Name = "UpdateEigenverbrauchRechnung")]
    [EndpointSummary("Changes an invoice line based on the version of the year read.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> UpdateRechnungAsync(
        int jahr,
        Guid standortId,
        Guid id,
        [FromBody] EigenverbrauchRechnungEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.ChangeRechnungAsync(jahr, standortId, id, eingabe, cancellationToken));

    [HttpDelete(Jahr + "/rechnungen/{id:guid}", Name = "DeleteEigenverbrauchRechnung")]
    [EndpointSummary("Removes an invoice line based on the version of the year read.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> DeleteRechnungAsync(
        int jahr,
        Guid standortId,
        Guid id,
        [FromQuery] int? version,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.RemoveRechnungAsync(jahr, standortId, id, version, cancellationToken));

    [HttpPost(Jahr + "/uebernahme", Name = "CreateEigenverbrauchUebernahme")]
    [EndpointSummary("Takes the year over into the books: one Einnahme confirmed by the signed-in person, with the calculation as PDF annex. Refused a second time.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> UebernehmenAsync(
        int jahr,
        Guid standortId,
        [FromBody] EigenverbrauchUebernahmeEingabe eingabe,
        CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.UebernehmenAsync(jahr, standortId, eingabe, cancellationToken));

    [HttpDelete(Jahr + "/uebernahme", Name = "DeleteEigenverbrauchUebernahme")]
    [EndpointSummary("Takes a transfer back with its Buchung while the books allow it; the annex is kept as a discarded Beleg.")]
    public async Task<Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult>> ZuruecknehmenAsync(int jahr, Guid standortId, CancellationToken cancellationToken) =>
        EigenverbrauchAnswers.From(await eigenverbrauch.UebernahmeZuruecknehmenAsync(jahr, standortId, cancellationToken));
}
