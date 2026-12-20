using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>
/// The same business case booked twice (docs/DOPPELTE.md): the possible duplicates of a year, the waiting Belege that fit a
/// Buchung, merging two Buchungen into one, and „ist nicht doppelt“.
/// </summary>
[Route(MandantRoute + "/buchungen")]
public sealed class DoppelteController(IDoppelteService doppelte) : MandantScopedController
{
    [HttpGet("moegliche-doppelte", Name = "ListMoeglicheDoppelte")]
    [EndpointSummary("Lists the pairs of Buchungen of the year that are likely or surely the same business case, each with the one recommended to stay, the reasons and what merging would do or why it is not possible; and the pairs a person called not double.")]
    public async Task<Results<Ok<MoeglicheDoppelte>, ValidationProblem>> ListAsync([FromQuery] int? jahr, CancellationToken cancellationToken)
    {
        if (jahr is not { } year)
        {
            return InvalidInput.Field("jahr", "Bitte ein Jahr angeben.");
        }

        return await doppelte.MoeglicheDoppelteAsync(year, cancellationToken) is { } list
            ? TypedResults.Ok(list)
            : InvalidInput.Field("jahr", "Bitte ein Jahr zwischen 2000 und 2100 angeben.");
    }

    [HttpGet("{buchungId:guid}/passende-belege", Name = "ListPassendeBelege")]
    [EndpointSummary("Lists the waiting Belege that could be the document of the Buchung, by what their recognition read, most certain first.")]
    public async Task<Results<Ok<IReadOnlyList<BelegTreffer>>, ProblemHttpResult>> PassendeBelegeAsync(Guid buchungId, CancellationToken cancellationToken) =>
        await doppelte.PassendeBelegeAsync(buchungId, cancellationToken) is { } treffer ? TypedResults.Ok(treffer) : BuchungAnswers.NotFound();

    [HttpPost("{id:guid}/zusammenfuehren/vorschau", Name = "PreviewZusammenfuehren")]
    [EndpointSummary("Shows what merging the other Buchung into this one would do – Belege, bank lines, the payment that counts and where – or why it is not possible. Changes nothing.")]
    public async Task<Results<Ok<ZusammenfuehrungVorschau>, ValidationProblem, ProblemHttpResult>> VorschauAsync(
        Guid id,
        [FromBody] ZusammenfuehrungEingabe eingabe,
        CancellationToken cancellationToken)
    {
        var result = await doppelte.VorschauAsync(id, eingabe, cancellationToken);
        return result.Value is { } vorschau
            ? TypedResults.Ok(vorschau with { Ablehnung = vorschau.Ablehnung is { } ablehnung ? Ausformuliert(ablehnung) : null })
            : Refused(result);
    }

    [HttpPost("{id:guid}/zusammenfuehren", Name = "ZusammenfuehrenBuchungen")]
    [EndpointSummary("Makes one Buchung of two, based on the versions read: this one stays with its content and receives the Belege, bank lines and – where it was unpaid or only the other's payment has a bank line – the payment of the other one, which is deleted without a Storno, also when reported (the report keeps its figures). Refused for anything in a closed year or festgeschrieben, a Storno pair, a Vorschlag, different Art or amount, or an issued invoice to delete.")]
    public async Task<Results<Ok<Zusammengefuehrt>, ValidationProblem, ProblemHttpResult>> ZusammenfuehrenAsync(
        Guid id,
        [FromBody] ZusammenfuehrungEingabe eingabe,
        CancellationToken cancellationToken)
    {
        var result = await doppelte.ZusammenfuehrenAsync(id, eingabe, cancellationToken);
        return result.Value is { } zusammengefuehrt ? TypedResults.Ok(zusammengefuehrt) : Refused(result);
    }

    [HttpPost("nicht-doppelt", Name = "CreateNichtDoppelt")]
    [EndpointSummary("Records that two Buchungen are not the same business case; the pair no longer appears among the possible duplicates. The same decision again answers the existing one.")]
    public async Task<Results<Ok<NichtDoppeltView>, ValidationProblem, ProblemHttpResult>> NichtDoppeltAsync(
        [FromBody] NichtDoppeltEingabe eingabe,
        CancellationToken cancellationToken)
    {
        var result = await doppelte.NichtDoppeltAsync(eingabe, cancellationToken);
        return result.Value is { } view ? TypedResults.Ok(view) : Refused(result);
    }

    [HttpDelete("nicht-doppelt/{id:guid}", Name = "DeleteNichtDoppelt")]
    [EndpointSummary("Takes a decision „ist nicht doppelt“ back; the pair appears again where the rule finds it.")]
    public async Task<Results<Ok<NichtDoppeltView>, ValidationProblem, ProblemHttpResult>> NichtDoppeltZuruecknehmenAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await doppelte.NichtDoppeltZuruecknehmenAsync(id, cancellationToken);
        return result.Value is { } view
            ? TypedResults.Ok(view)
            : result.Failure == DoppelteFailure.NotFound
                ? TypedResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden",
                    detail: "Diese Entscheidung gibt es nicht (mehr); das Paar wird wieder angezeigt, wo die Regel es findet.")
                : Refused(result);
    }

    /// <summary>The refusal of the books in their own words when the payment taken over is refused.</summary>
    private static ZusammenfuehrungAblehnung Ausformuliert(ZusammenfuehrungAblehnung ablehnung) =>
        ablehnung.Buchung is { } buchung
            ? ablehnung with { Satz = $"Die Zahlung der anderen Buchung lässt sich nicht übernehmen: {BuchungAnswers.Describe(buchung, new RefusalTexts("Das ist bei dieser Buchung nicht möglich.")).Sentence}" }
            : ablehnung;

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Refused<T>(DoppelteResult<T> result)
        where T : class =>
        result.Failure switch
        {
            DoppelteFailure.Invalid => InvalidInput.Fields(result.Errors
                .GroupBy(error => error.Field)
                .ToDictionary(group => group.Key, group => group.Select(Message).Distinct().ToArray())),
            DoppelteFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Buchung nicht gefunden",
                detail: "Eine der beiden Buchungen gibt es in diesem Mandanten nicht (mehr). Bitte die Liste neu laden."),
            DoppelteFailure.Stale => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Inzwischen geändert",
                detail: "Eine der beiden Buchungen wurde inzwischen an anderer Stelle geändert. Bitte die Liste neu laden und noch einmal zusammenführen."),
            DoppelteFailure.Abgelehnt when result.Ablehnung is { } ablehnung => Abgelehnt(Ausformuliert(ablehnung)),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };

    private static ProblemHttpResult Abgelehnt(ZusammenfuehrungAblehnung ablehnung) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Nicht zusammenführbar",
            detail: ablehnung.Satz,
            extensions: new Dictionary<string, object?> { ["ablehnung"] = ablehnung });

    private static string Message(FieldError error) => (error.Field, error.Code) switch
    {
        ("andereBuchungId", FieldErrorCode.InvalidValue) => "Bitte zwei verschiedene Buchungen wählen.",
        ("andereBuchungId", _) => "Bitte die andere Buchung wählen.",
        ("buchungId", _) => "Bitte die Buchung wählen.",
        ("version", _) => "Bitte die Version dieser Buchung mitschicken, wie sie gelesen wurde.",
        ("andereVersion", _) => "Bitte die Version der anderen Buchung mitschicken, wie sie gelesen wurde.",
        _ => "Bitte die Eingabe prüfen.",
    };
}
