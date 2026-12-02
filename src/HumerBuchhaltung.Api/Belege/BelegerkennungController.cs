using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Belege;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Belege;

/// <summary>Recognising a Beleg again replaces the waiting Vorschlag of the earlier recognition only when asked.</summary>
public sealed record BelegErkennenRequest(bool? Ersetzen);

/// <summary>
/// Belegerkennung: whether it is set up, the kept result of a Beleg, and reading a Beleg. Reading
/// prepares a Buchung and, when complete enough, hands in a Vorschlag for the Eingang; it never books.
/// </summary>
/// <remarks>
/// Not rate limited by <c>AuthRateLimit</c>: it checks no password, code or token, and that limit counts
/// per address together with the sign-in. What costs money is bounded otherwise: one recognition at a
/// time per Mandant, a page limit per document, and only for a person of the Mandant with a second factor.
/// A failure of the service outside answers 424 (Failed Dependency), not 5xx: answers 5xx carry only a
/// neutral sentence (<c>ErrorResponses</c>), and these have one the person can act on.
/// </remarks>
[Route(MandantRoute + "/belege")]
public sealed class BelegerkennungController(IBelegerkennungService erkennung) : MandantScopedController
{
    [HttpGet("erkennung", Name = "GetBelegerkennungStatus")]
    [EndpointSummary("Says whether the Belegerkennung is set up and how many pages it reads at most.")]
    public Ok<BelegerkennungStatus> GetStatus() => TypedResults.Ok(erkennung.Status);

    /// <remarks>Not recognised yet is an empty answer (204), not an error: the Belegprüfung asks for every Beleg it shows.</remarks>
    [HttpGet("{id:guid}/erkennung", Name = "GetBelegErkennung")]
    [EndpointSummary("Returns the kept result of the last recognition of a Beleg (prepared Buchung, recognised fields with confidence, what was not found, hints); 204 when it was never recognised.")]
    public async Task<Results<Ok<BelegErkennungView>, NoContent>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await erkennung.GetAsync(id, cancellationToken) is { } view ? TypedResults.Ok(view) : TypedResults.NoContent();

    [HttpPost("{id:guid}/erkennung", Name = "RecognizeBeleg")]
    [EndpointSummary("Reads the Beleg with the Belegerkennung and prepares a Buchung; when complete enough, a Vorschlag goes to the Eingang. Never books.")]
    public async Task<Results<Ok<BelegErkennungView>, ProblemHttpResult>> ErkennenAsync(Guid id, BelegErkennenRequest? request, CancellationToken cancellationToken)
    {
        var result = await erkennung.ErkennenAsync(id, request?.Ersetzen == true, cancellationToken);
        return result.Value is { } view ? TypedResults.Ok(view) : Answer(result);
    }

    private static ProblemHttpResult Answer(BelegErkennungResult result) => result.Fehler switch
    {
        BelegErkennungFehler.NotFound => TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Beleg nicht gefunden",
            detail: "Diesen Beleg gibt es in diesem Mandanten nicht."),
        BelegErkennungFehler.Discarded => Refusal("Der Beleg ist verworfen. Bitte ihn zuerst wiederherstellen."),
        BelegErkennungFehler.Gebucht => Refusal("Der Beleg gehört schon zu einer bestätigten Buchung; erkannt wird nur, was noch nicht gebucht ist."),
        BelegErkennungFehler.BeimLohnzettel => Refusal("Der Beleg ist als PDF eines Lohnzettels eingetragen; erkannt wird nur, was gebucht werden soll."),
        BelegErkennungFehler.AndererVorschlag => Refusal("Der Beleg gehört zu einem Vorschlag aus der Übernahme. Bitte diesen im Eingang bestätigen oder ablehnen."),
        BelegErkennungFehler.VorschlagVorhanden => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Schon erkannt",
            detail: "Zu diesem Beleg wartet schon ein Vorschlag der Belegerkennung im Eingang. Neu erkennen ersetzt ihn.",
            extensions: new Dictionary<string, object?> { ["ersetzbar"] = true }),
        BelegErkennungFehler.SchonGelesen => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Schon gelesen",
            detail: "Der Beleg wurde schon gelesen; das Ergebnis steht unten. Noch einmal lesen kostet wieder.",
            extensions: new Dictionary<string, object?> { ["ersetzbar"] = true }),
        BelegErkennungFehler.Laeuft => Refusal("Gerade wird ein anderer Beleg dieses Mandanten erkannt. Bitte einen Moment warten und es dann noch einmal versuchen."),
        BelegErkennungFehler.Erkennung => result.Problem switch
        {
            BelegErkennungProblem.NichtEingerichtet => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Belegerkennung nicht eingerichtet",
                detail: "Die Belegerkennung ist nicht eingerichtet. Die Angaben bitte vom Original übernehmen."),
            BelegErkennungProblem.FormatNichtUnterstuetzt => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Nicht lesbar",
                detail: "Diese Datei kann die Belegerkennung nicht lesen. Bitte die Angaben vom Original übernehmen oder den Beleg als PDF oder schärferes Foto noch einmal ablegen."),
            BelegErkennungProblem.ZuVieleSeiten => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Zu viele Seiten",
                detail: "Der Beleg hat mehr Seiten, als die Belegerkennung auf einmal liest. Bitte nur die Seiten mit den Angaben (meist die erste) als eigenen Beleg ablegen oder die Angaben vom Original übernehmen."),
            BelegErkennungProblem.ZuGross => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Zu groß für die Belegerkennung",
                detail: $"Der Beleg ist für die Belegerkennung zu groß (höchstens {BelegerkennungRegeln.MaxBytes / (1024 * 1024)} MB). Bitte als PDF mit weniger Seiten oder als Foto mit geringerer Auflösung ablegen, oder die Angaben vom Original übernehmen."),
            BelegErkennungProblem.DateiartNichtUnterstuetzt => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Format nicht lesbar",
                detail: "Fotos im Format WebP liest die Belegerkennung nicht. Bitte den Beleg als PDF, JPEG oder PNG ablegen (etwa mit „Beleg scannen“) oder die Angaben vom Original übernehmen."),
            BelegErkennungProblem.Abgelehnt => TypedResults.Problem(
                statusCode: StatusCodes.Status424FailedDependency,
                title: "Belegerkennung abgelehnt",
                detail: "Die Belegerkennung hat die Anfrage abgelehnt. Bitte der Verwaltung Bescheid geben; bis dahin die Angaben vom Original übernehmen."),
            BelegErkennungProblem.StandardwerteNichtGesetzt => TypedResults.Problem(
                statusCode: StatusCodes.Status424FailedDependency,
                title: "Belegerkennung nicht fertig eingerichtet",
                detail: "Die Belegerkennung ist nicht fertig eingerichtet: Die Zuordnung der Modelle in der Azure-Ressource ließ sich nicht setzen. Bitte der Verwaltung Bescheid geben (Protokoll: „model defaults … could not be set“); bis dahin die Angaben vom Original übernehmen."),
            _ => TypedResults.Problem(
                statusCode: StatusCodes.Status424FailedDependency,
                title: "Belegerkennung nicht erreichbar",
                detail: "Die Belegerkennung antwortet gerade nicht. Bitte es in ein paar Minuten noch einmal versuchen oder die Angaben vom Original übernehmen."),
        },
        _ => throw UnexpectedOutcome.Of(result.Fehler!.Value),
    };

    private static ProblemHttpResult Refusal(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Nicht möglich", detail: detail);
}
