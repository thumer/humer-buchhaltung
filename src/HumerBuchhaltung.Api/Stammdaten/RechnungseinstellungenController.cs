using System.Text.Json.Nodes;
using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>How the Mandant writes its invoices: pattern of the numbers, payment term, default Kategorie, bank account.</summary>
[Route(MandantRoute + "/stammdaten/rechnungen")]
public sealed class RechnungseinstellungenController(IStammdatenService store) : MandantScopedController
{
    [HttpGet(Name = "GetRechnungseinstellungen")]
    [EndpointSummary("Returns the invoice settings of the Mandant; the defaults until first saved.")]
    public async Task<Ok<RechnungseinstellungenData>> GetAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await store.GetRechnungseinstellungenAsync(cancellationToken));

    /// <summary>Changes the fields the body names; the others keep their stored values (<see cref="StammdatenChanges"/>).</summary>
    [HttpPut(Name = "SaveRechnungseinstellungen")]
    [EndpointSummary("Stores the invoice settings; fields the body does not name keep their values.")]
    public async Task<Results<Ok<Stored<RechnungseinstellungenData>>, ValidationProblem, ProblemHttpResult>> SaveAsync(
        [FromBody] JsonObject? changes,
        [FromServices] IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var options = json.Value.JsonSerializerOptions;
        if (StammdatenChanges.Check<RechnungseinstellungenData>(changes, options) is { } problem)
        {
            return problem;
        }

        var result = await store.SaveRechnungseinstellungenAsync(stored => StammdatenChanges.Apply(stored, changes!, options), cancellationToken);
        if (result.Value is null && result.Failure == StammdatenFailure.Invalid)
        {
            return InvalidInput.Fields(result.Errors.GroupBy(error => error.Field).ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray()));
        }

        return StammdatenAnswers.From(result);
    }

    /// <summary>The sentence for a field of the settings; also for the number preview while a pattern is typed.</summary>
    internal static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("nummernmuster", FieldErrorCode.InvalidValue) =>
            "Das Muster braucht genau einmal {Jahr} und einmal {Nummer}; dazwischen dürfen Buchstaben und die Zeichen - / . _ stehen, aber keine Ziffern. Beispiele: {Jahr}-{Nummer} ergibt 2027-001, {Jahr}{Nummer} ergibt 202701.",
        ("mindeststellen", FieldErrorCode.OutOfRange) => "Bitte zwischen 1 und 6 Stellen für die laufende Nummer wählen.",
        ("zahlungszielTage", FieldErrorCode.OutOfRange) => "Bitte ein Zahlungsziel zwischen 0 und 365 Tagen angeben.",
        ("kategorieId", FieldErrorCode.NotInRegelwerk) => "Rechnungen sind Einnahmen: Bitte eine Kategorie für Einnahmen wählen.",
        _ => FieldErrorMessages.For(error),
    };
}
