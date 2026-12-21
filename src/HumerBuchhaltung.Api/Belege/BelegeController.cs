using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Belege;

/// <summary>The answer to an upload: the Beleg, and whether it was there already (same file in this Mandant).</summary>
public sealed record BelegUploadResponse(BelegInfo Beleg, bool Duplicate);

public sealed record LinkBelegRequest(Guid? BuchungId);

/// <summary>
/// Belege of a Mandant: uploading a file, the queue of the Belegprüfung, showing the file, laying
/// it to a Buchung, discarding and taking that back. Nothing here deletes a file.
/// </summary>
[Route(MandantRoute + "/belege")]
public sealed class BelegeController(IBelegService belege, IDoppelteService doppelte) : MandantScopedController
{
    [HttpGet(Name = "ListBelege")]
    [EndpointSummary("Lists Belege by state (default: waiting for the Belegprüfung, oldest first), or those of one Buchung.")]
    public async Task<Ok<IReadOnlyList<BelegInfo>>> ListAsync(
        BelegFilter? filter,
        Guid? buchungId,
        int? take,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await belege.ListAsync(filter ?? BelegFilter.Offen, buchungId, take ?? IBelegService.MaxListSize, cancellationToken));

    [HttpPost(Name = "UploadBeleg")]
    [StreamedUpload]
    [RequestSizeLimit(RequestLimits.BelegUploadBodyBytes)]
    [EndpointSummary("Stores one file (PDF, JPEG, PNG, WebP; up to 25 MB) as a Beleg. The same file again stores nothing and answers with the existing one.")]
    public async Task<Results<Ok<BelegUploadResponse>, ValidationProblem, ProblemHttpResult>> UploadAsync(
        Guid? buchungId,
        Herkunft? herkunft,
        CancellationToken cancellationToken)
    {
        if (await MultipartFile.ReadFirstAsync(Request, cancellationToken) is not { } file)
        {
            return InvalidInput.Field("file", "Bitte eine Datei wählen.");
        }

        var result = await belege.UploadAsync(new BelegUpload(file.Content, file.FileName, herkunft ?? Herkunft.Upload, buchungId), cancellationToken);
        if (result.Beleg is { } beleg)
        {
            return TypedResults.Ok(new BelegUploadResponse(beleg, result.Duplicate));
        }

        return result.Failure switch
        {
            BelegFailure.Refused => Refused(result.Problem!.Value),
            BelegFailure.NotDisplayable => TypedResults.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Format nicht unterstützt",
                detail: "HEIC-Fotos kann nicht jeder Browser anzeigen. Bitte das Foto als JPEG schicken: am iPhone über „Foto aufnehmen“ auf dieser Seite, oder unter Einstellungen › Kamera › Formate „Maximale Kompatibilität“ wählen."),
            BelegFailure.InvalidHerkunft => InvalidInput.Field("herkunft", "Ein hochgeladener Beleg kommt als Upload oder als Foto."),
            _ => Answer(result.Failure!.Value),
        };
    }

    [HttpGet("{id:guid}", Name = "GetBeleg")]
    [EndpointSummary("Returns what is known about one Beleg.")]
    public async Task<Results<Ok<BelegInfo>, ProblemHttpResult>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await belege.GetAsync(id, cancellationToken) is { } beleg ? TypedResults.Ok(beleg) : BelegNotFound();

    /// <remarks>
    /// Shown inside the application (img, iframe), so this one answer may be framed by the
    /// application's own pages (<see cref="SecurityHeaders.ForStoredDocument"/>). The type comes
    /// from the content as checked at upload, never from the name. Ranges are served, so that a
    /// PDF viewer can fetch a long document in parts.
    /// </remarks>
    [HttpGet("{id:guid}/file", Name = "GetBelegFile")]
    [EndpointSummary("Streams the stored file of a Beleg, to show it (inline) or, with download=true, to save it.")]
    public async Task<IResult> GetFileAsync(Guid id, bool? download, CancellationToken cancellationToken)
    {
        if (await belege.OpenFileAsync(id, cancellationToken) is not { } file)
        {
            return BelegNotFound();
        }

        SecurityHeaders.ForStoredDocument(Response);
        var disposition = new ContentDispositionHeaderValue(download == true ? "attachment" : "inline");
        disposition.SetHttpFileName(file.Beleg.FileName ?? DefaultFileName(file.Beleg));
        Response.Headers.ContentDisposition = disposition.ToString();

        return TypedResults.Stream(
            file.Content,
            file.Beleg.MediaType,
            entityTag: new EntityTagHeaderValue($"\"{file.Beleg.Sha256}\""),
            enableRangeProcessing: true);
    }

    [HttpPut("{id:guid}/buchung", Name = "LinkBeleg")]
    [EndpointSummary("Lays the Beleg to a Buchung of the same Mandant, also to a reported one.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> LinkAsync(
        Guid id,
        LinkBelegRequest request,
        CancellationToken cancellationToken)
    {
        if (request.BuchungId is not { } buchungId)
        {
            return InvalidInput.Field("buchungId", "Bitte die Buchung wählen, zu der der Beleg gehört.");
        }

        return ToResponse(await belege.LinkAsync(id, buchungId, cancellationToken));
    }

    [HttpDelete("{id:guid}/buchung", Name = "UnlinkBeleg")]
    [EndpointSummary("Takes the Beleg off its Buchung; it waits for the Belegprüfung again.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> UnlinkAsync(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await belege.UnlinkAsync(id, cancellationToken));

    [HttpPost("{id:guid}/discard", Name = "DiscardBeleg")]
    [EndpointSummary("Marks the Beleg as not to be booked. The file stays stored; restore takes it back.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> DiscardAsync(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await belege.DiscardAsync(id, cancellationToken));

    [HttpPost("{id:guid}/restore", Name = "RestoreBeleg")]
    [EndpointSummary("Takes a discard back; the Beleg waits for the Belegprüfung again.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> RestoreAsync(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await belege.RestoreAsync(id, cancellationToken));

    /// <remarks>
    /// Irreversible, so the page confirms first, naming the Beleg. <c>mitVorschlag</c> is the explicit
    /// consent to reject the Vorschlag the recognition made of this Beleg in the same step; without it
    /// such a Beleg is refused with <c>vorschlag: true</c>, so the page can ask.
    /// </remarks>
    [HttpDelete("{id:guid}", Name = "DeleteBeleg")]
    [EndpointSummary("Deletes a Beleg for good that never documented the books (waiting, discarded, or only with the Vorschlag the recognition made of it), with its file. Never a Beleg of a confirmed or once reported Buchung, never a generated one.")]
    public async Task<Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult>> DeleteAsync(Guid id, bool? mitVorschlag, CancellationToken cancellationToken)
    {
        var result = await belege.DeleteAsync(id, mitVorschlag == true, cancellationToken);
        return result.Failure == BelegFailure.VorschlagDerErkennung
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Vorschlag im Eingang",
                detail: "Aus diesem Beleg liegt ein Vorschlag der Belegerkennung im Eingang. Endgültig löschen lehnt diesen Vorschlag mit ab.",
                extensions: new Dictionary<string, object?> { ["vorschlag"] = true })
            : ToResponse(result);
    }

    /// <remarks>A POST because the question carries contents of a Beleg, which never belong in an address.</remarks>
    [HttpPost("duplicate-hints", Name = "FindDuplicateHints")]
    [EndpointSummary("Lists existing Buchungen that may stand for the same business case, by the rule of docs/DOPPELTE.md (possible at least), best first. Hints, not refusals.")]
    public async Task<Ok<IReadOnlyList<DuplicateHint>>> FindDuplicateHintsAsync(DuplicateHintQuery query, CancellationToken cancellationToken) =>
        TypedResults.Ok(await belege.FindDuplicateHintsAsync(query, cancellationToken));

    [HttpGet("{belegId:guid}/passende-buchungen", Name = "ListPassendeBuchungen")]
    [EndpointSummary("Lists the confirmed Buchungen of any year the Beleg could be the document of, by what its recognition read and the rule of docs/DOPPELTE.md: those without a Beleg first, then the most certain. Empty for a Beleg never read.")]
    public async Task<Results<Ok<IReadOnlyList<GeschaeftsfallTreffer>>, ProblemHttpResult>> PassendeBuchungenAsync(
        Guid belegId,
        CancellationToken cancellationToken) =>
        await doppelte.PassendeBuchungenAsync(belegId, cancellationToken) is { } treffer ? TypedResults.Ok(treffer) : BelegNotFound();

    private static string DefaultFileName(BelegInfo beleg) =>
        $"beleg-{beleg.EingegangenAm:yyyy-MM-dd}{beleg.MediaType switch
        {
            "application/pdf" => ".pdf",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => string.Empty,
        }}";

    private static Results<Ok<BelegInfo>, ValidationProblem, ProblemHttpResult> ToResponse(BelegResult result) =>
        result switch
        {
            { Beleg: { } beleg } => TypedResults.Ok(beleg),
            { Failure: BelegFailure.AnhangEinerUebernahme, Jahresuebernahme: { } herkunft } => Refusal(AnhangText(herkunft)),
            _ => Answer(result.Failure!.Value),
        };

    /// <summary>Where the annex of a yearly transfer goes: only with its transfer.</summary>
    private static string AnhangText(BuchungJahresuebernahme herkunft)
    {
        var jahr = herkunft.Jahr.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (was, seite) = herkunft.Art == JahresuebernahmeArt.Fahrtenliste
            ? ($"die Fahrtenliste {jahr}", "„Fahrten“")
            : ($"die Berechnung „Eigenverbrauch {jahr}“", "„Eigenverbrauch“");
        return $"Dieser Beleg ist {was}, von der Anwendung erstellt als Nachweis ihrer Buchung. Er bleibt bei ihr, solange die Übernahme steht; zurückgenommen wird sie auf der Seite {seite}, dann geht auch der Beleg mit.";
    }

    private static ProblemHttpResult BelegNotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Beleg nicht gefunden",
            detail: "Diesen Beleg gibt es in diesem Mandanten nicht.");

    private static ProblemHttpResult Refused(UploadProblem problem) => problem switch
    {
        UploadProblem.TooLarge => TypedResults.Problem(
            statusCode: StatusCodes.Status413PayloadTooLarge,
            title: "Zu groß",
            detail: "Die Datei ist größer als 25 MB. Bitte ein Foto mit geringerer Auflösung oder den Scan mit weniger Seiten oder in Graustufen schicken."),
        UploadProblem.Empty => TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Datei leer",
            detail: "Die Datei ist leer. Bitte die richtige Datei wählen."),
        UploadProblem.NameDoesNotMatchContent => TypedResults.Problem(
            statusCode: StatusCodes.Status415UnsupportedMediaType,
            title: "Format nicht unterstützt",
            detail: "Der Name der Datei passt nicht zu ihrem Inhalt. Bitte die Originaldatei schicken, ohne sie umzubenennen."),
        _ => TypedResults.Problem(
            statusCode: StatusCodes.Status415UnsupportedMediaType,
            title: "Format nicht unterstützt",
            detail: "Als Beleg passen PDF, JPEG, PNG und WebP. Bitte die Datei in einem dieser Formate schicken."),
    };

    private static ProblemHttpResult Answer(BelegFailure failure) => failure switch
    {
        BelegFailure.NotFound => BelegNotFound(),
        BelegFailure.BuchungNotFound => TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Buchung nicht gefunden",
            detail: "Diese Buchung gibt es in diesem Mandanten nicht."),
        BelegFailure.Discarded => Refusal("Der Beleg ist verworfen. Bitte ihn zuerst wiederherstellen."),
        BelegFailure.LinkedToOther => Refusal("Der Beleg gehört schon zu einer anderen Buchung. Bitte ihn dort zuerst lösen."),
        BelegFailure.Linked => Refusal("Der Beleg gehört zu einer Buchung und wird nicht verworfen. Bitte ihn zuerst von der Buchung lösen."),
        BelegFailure.NotDiscarded => Refusal("Der Beleg ist nicht verworfen; es gibt nichts zurückzunehmen."),
        BelegFailure.Conflict => Refusal("Der Beleg wurde gerade anderswo geändert. Bitte die Seite neu laden und es noch einmal versuchen."),
        BelegFailure.Erzeugt => Refusal("Diesen Beleg hat die Anwendung selbst erzeugt (etwa Fahrtenliste oder Eigenverbrauch). Er bleibt als Nachweis aufbewahrt und wird nicht gelöscht, auch wenn der Vorgang dazu zurückgenommen ist."),
        BelegFailure.BeimEigenverbrauch => Refusal("Der Beleg ist beim Eigenverbrauch als Nachweis einer Stromrechnung eingetragen und bleibt deshalb. Gehört er nicht dazu, ihn dort zuerst aus der Rechnungszeile nehmen; danach lässt er sich löschen."),
        BelegFailure.VorschlagInVerwendung => Refusal("Zum Vorschlag dieses Belegs gehört schon ein Storno oder ein Wirtschaftsgut. Deshalb lässt er sich nicht ablehnen und der Beleg nicht löschen; bitte das zuerst im Eingang lösen."),
        BelegFailure.BelegtBuchung => Refusal("Der Beleg belegt eine bestätigte Buchung und bleibt aufbewahrt. Gehört er nicht dazu, ihn zuerst von der Buchung lösen, solange sie nicht gemeldet ist."),
        BelegFailure.BelegteGemeldeteBuchung => Refusal("Der Beleg hat eine Buchung belegt, die gemeldet ist oder war oder festgeschrieben ist. Er bleibt aufbewahrt, weil die Meldung auf ihm beruht; verwerfen geht."),
        BelegFailure.GehoertZuVorschlag => Refusal("Der Beleg gehört zu einem Vorschlag im Eingang. Bitte den Vorschlag zuerst ablehnen; danach lässt sich der Beleg endgültig löschen."),
        BelegFailure.ErkennungLaeuft => Refusal("Gerade wird ein Beleg dieses Mandanten gelesen. Bitte einen Moment warten und es dann noch einmal versuchen."),
        BelegFailure.BelegEinerRechnung => Refusal("Dieser Beleg ist das PDF einer ausgestellten Rechnung und bleibt bei ihrer Buchung. Korrigiert wird eine Rechnung mit einer Stornorechnung auf der Seite „Rechnungen“."),
        BelegFailure.BeimLohnzettel => Refusal("Dieser Beleg ist als PDF eines Lohnzettels eingetragen und bleibt dort. Gehört er nicht dazu, ihn zuerst beim Lohnzettel herausnehmen; danach wartet er wieder in der Belegprüfung."),
        BelegFailure.Festgeschrieben => Refusal("Dieser Beleg belegt eine Buchung eines abgeschlossenen Jahres oder hat sie belegt und wird aufbewahrt: Von ihr lösen oder verwerfen lässt er sich nicht mehr, und gelöscht wird er nicht. Ist die Buchung falsch, wird sie mit einem Storno im offenen Jahr korrigiert."),
        _ => throw UnexpectedOutcome.Of(failure),
    };

    private static ProblemHttpResult Refusal(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Nicht möglich", detail: detail);
}
