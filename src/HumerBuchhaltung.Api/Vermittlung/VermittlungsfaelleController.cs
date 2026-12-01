using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Vermittlung;

/// <summary>A credit note to take off a case: the version of the case that was read.</summary>
public sealed record GutschriftLoesenEingabe(int? Version);

/// <summary>
/// The Vermittlungsfälle of a Mandant: advised end customers up to the order at the installer, the commission calculator,
/// and settling by the installer's credit note instead of an own invoice. End customers never appear in an address.
/// </summary>
[Route(MandantRoute + "/vermittlungsfaelle")]
public sealed class VermittlungsfaelleController(IVermittlungsfallService faelle) : MandantScopedController
{
    [HttpGet(Name = "ListVermittlungsfaelle")]
    [EndpointSummary("Lists the cases, newest first; optionally of one status or one Auftraggeber, or only those no draft names.")]
    public async Task<Ok<IReadOnlyList<VermittlungsfallView>>> ListAsync([FromQuery] VermittlungsfallStatus? status, [FromQuery] Guid? auftraggeberId, [FromQuery] bool ohneEntwurf, CancellationToken cancellationToken) =>
        TypedResults.Ok(await faelle.ListAsync(status, auftraggeberId, ohneEntwurf, cancellationToken));

    [HttpGet("vorhanden", Name = "AnyVermittlungsfaelle")]
    [EndpointSummary("Says whether the Mandant has any case, for the menu; nothing of a case is returned.")]
    public async Task<Ok<VermittlungsfaelleVorhanden>> VorhandenAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(new VermittlungsfaelleVorhanden(await faelle.VorhandenAsync(cancellationToken)));

    [HttpGet("summen", Name = "SumVermittlungsfaelle")]
    [EndpointSummary("Counts the cases per status and adds up their commission, for the figures above the list.")]
    public async Task<Ok<VermittlungsfaelleSummen>> SummenAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await faelle.SummenAsync(cancellationToken));

    [HttpGet("{id:guid}", Name = "GetVermittlungsfall")]
    [EndpointSummary("Returns one case with its commission, its invoice or credit note and the drafts that name it.")]
    public async Task<Results<Ok<VermittlungsfallView>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await faelle.GetAsync(id, cancellationToken) is { } fall ? TypedResults.Ok(fall) : Unbekannt();

    [HttpPost(Name = "CreateVermittlungsfall")]
    [EndpointSummary("Enters a case.")]
    public async Task<Results<Ok<VermittlungsfallView>, ValidationProblem, ProblemHttpResult>> CreateAsync([FromBody] VermittlungsfallEingabe eingabe, CancellationToken cancellationToken) =>
        From(await faelle.CreateAsync(eingabe, cancellationToken));

    [HttpPut("{id:guid}", Name = "UpdateVermittlungsfall")]
    [EndpointSummary("Changes a case based on the version read; once settled only its note.")]
    public async Task<Results<Ok<VermittlungsfallView>, ValidationProblem, ProblemHttpResult>> UpdateAsync(Guid id, [FromBody] VermittlungsfallEingabe eingabe, CancellationToken cancellationToken) =>
        From(await faelle.UpdateAsync(id, eingabe, cancellationToken));

    [HttpDelete("{id:guid}", Name = "DeleteVermittlungsfall")]
    [EndpointSummary("Deletes a case that nothing settles and no draft names, and returns it.")]
    public async Task<Results<Ok<VermittlungsfallView>, ValidationProblem, ProblemHttpResult>> DeleteAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        From(await faelle.DeleteAsync(id, version, cancellationToken));

    [HttpPost("provision", Name = "CalculateProvision")]
    [EndpointSummary("Calculates the commission from order sum and rate, beside an amount set by hand; stores nothing.")]
    public Results<Ok<ProvisionErgebnis>, ValidationProblem, ProblemHttpResult> Provision([FromBody] ProvisionFrage frage) =>
        From(faelle.Provision(frage));

    [HttpGet("gutschriften", Name = "ListVermittlungsGutschriften")]
    [EndpointSummary("Lists the confirmed Einnahmen of an Auftraggeber that can settle its cases as its credit note, newest first, and whether there are more.")]
    public async Task<Results<Ok<GutschriftKandidaten>, ValidationProblem>> GutschriftenAsync([FromQuery] Guid? auftraggeberId, CancellationToken cancellationToken)
    {
        if (auftraggeberId is not { } partnerId)
        {
            return InvalidInput.Field("auftraggeberId", "Bitte den Auftraggeber angeben, dessen Gutschriften gezeigt werden sollen.");
        }

        return TypedResults.Ok(await faelle.GutschriftenAsync(partnerId, cancellationToken));
    }

    [HttpPut("gutschrift", Name = "AssignVermittlungsGutschrift")]
    [EndpointSummary("Settles one or several cases with the installer's credit note, a confirmed Einnahme-Buchung, instead of an own invoice.")]
    public async Task<Results<Ok<IReadOnlyList<VermittlungsfallView>>, ValidationProblem, ProblemHttpResult>> GutschriftZuordnenAsync([FromBody] GutschriftZuordnung zuordnung, CancellationToken cancellationToken) =>
        From(await faelle.GutschriftZuordnenAsync(zuordnung, cancellationToken));

    [HttpDelete("{id:guid}/gutschrift", Name = "RemoveVermittlungsGutschrift")]
    [EndpointSummary("Takes the credit note off a case; it is open for an invoice again.")]
    public async Task<Results<Ok<VermittlungsfallView>, ValidationProblem, ProblemHttpResult>> GutschriftLoesenAsync(Guid id, [FromQuery] int? version, CancellationToken cancellationToken) =>
        From(await faelle.GutschriftLoesenAsync(id, version, cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(VermittlungsfallResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            VermittlungsfallFailure.Invalid => InvalidInput.Fields(
                result.Errors.GroupBy(error => error.Field).ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            VermittlungsfallFailure.NotFound => Unbekannt(),
            VermittlungsfallFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Dieser Vermittlungsfall wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            VermittlungsfallFailure.Abgerechnet => Conflict(
                "Schon abgerechnet",
                "Dieser Vermittlungsfall ist mit einer Rechnung oder einer Gutschrift abgerechnet. Geändert wird dann nur noch die Notiz, und gelöscht wird er nicht. Ist die Rechnung falsch, wird sie storniert; dann ist der Fall wieder offen."),
            VermittlungsfallFailure.InUse => Conflict(
                "In einem Entwurf",
                "Ein Rechnungsentwurf nennt diesen Vermittlungsfall. Bitte ihn zuerst aus dem Entwurf nehmen."),
            VermittlungsfallFailure.KeineGutschrift => Conflict(
                "Keine Gutschrift",
                "Diesem Vermittlungsfall ist keine Gutschrift zugeordnet; es gibt nichts zu lösen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("auftraggeberId", FieldErrorCode.Required) => "Mit dem Auftrag steht fest, wer die Provision bezahlt: Bitte den Auftraggeber wählen.",
        ("auftragssumme", FieldErrorCode.Required) => "Bitte die Auftragssumme ohne Umsatzsteuer angeben, oder unten einen Provisionsbetrag festsetzen.",
        ("auftragssumme", FieldErrorCode.OutOfRange) => "Die Auftragssumme kann nicht negativ sein.",
        ("provisionssatzProzent", FieldErrorCode.Required) => "Bitte den vereinbarten Provisionssatz angeben, oder unten einen Provisionsbetrag festsetzen.",
        ("provisionssatzProzent", FieldErrorCode.OutOfRange) => "Bitte einen Satz zwischen 0 und 100 % mit höchstens zwei Nachkommastellen angeben, zum Beispiel 3 oder 2,75.",
        ("provisionBetrag", FieldErrorCode.OutOfRange) => "Der Provisionsbetrag kann nicht negativ sein.",
        ("buchungId", FieldErrorCode.Required) => "Bitte die Buchung der Gutschrift wählen.",
        ("buchungId", FieldErrorCode.InvalidValue) => "Als Gutschrift taugt nur eine bestätigte Einnahme, die weder storniert noch selbst eine Rechnung ist.",
        ("fallIds", FieldErrorCode.Required) => "Bitte mindestens einen Vermittlungsfall wählen.",
        ("fallIds", FieldErrorCode.Inconsistent) => "Die Gutschrift stammt von einem anderen Geschäftspartner als dem Auftraggeber dieser Fälle.",
        ("fallIds", FieldErrorCode.InvalidValue) => "Abgerechnet wird nur ein Fall mit erteiltem Auftrag und Provision.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Unbekannt() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Vermittlungsfall nicht gefunden",
            detail: "Diesen Vermittlungsfall gibt es in diesem Mandanten nicht (mehr).");

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
