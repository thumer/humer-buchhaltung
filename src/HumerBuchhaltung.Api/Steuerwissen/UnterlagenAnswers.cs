using System.Globalization;
using HumerBuchhaltung.Api.Bank;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Steuerwissen;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Steuerwissen;

/// <summary>
/// What the controllers of the Unterlagen share: reading an upload with its data (the multipart reader of the bank
/// statements, used as it is), streaming the original file, and the answers with German sentences.
/// </summary>
internal static class UnterlagenAnswers
{
    /// <summary>A PDF up to the size of any upload, with the small fields sent before it.</summary>
    public const long BodyBytes = UploadCheck.MaxBytes + (512 * 1024);

    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(UnterlageResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            UnterlageFailure.Invalid => InvalidInput.Fields(
                result.Errors.GroupBy(error => error.Field).ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            UnterlageFailure.NotFound => NichtGefunden(),
            UnterlageFailure.Stale => Conflict("Inzwischen geändert", "Die Unterlage wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und es noch einmal versuchen."),
            UnterlageFailure.Ersetzt => Conflict("Schon ersetzt", "Diese Fassung ist durch eine neuere ersetzt. Geändert oder ersetzt wird die neueste Fassung."),
            UnterlageFailure.KeinText => Unprocessable("Kein Text im PDF", "Das PDF enthält keinen lesbaren Text (vermutlich ein Scan), und gescannte Seiten werden hier derzeit nicht gelesen. Bitte ein PDF mit Textschicht hochladen oder den Text als Notiz einfügen."),
            UnterlageFailure.ZuVieleSeiten => Unprocessable("Zu viele Seiten", "Der Scan hat mehr Seiten, als die Texterkennung auf einmal liest. Bitte in Teilen hochladen, etwa je Kapitel."),
            UnterlageFailure.TexterkennungLimit => Unprocessable("Seiten des Monats verbraucht", "Für diesen Scan reichen die Seiten der Texterkennung in diesem Monat nicht mehr. Bitte im nächsten Monat hochladen oder ein PDF mit Textschicht verwenden."),
            UnterlageFailure.Format => Unprocessable("Kein PDF", "Hochgeladen werden PDF-Dateien. Eine Text- oder Markdown-Datei bitte als Text einfügen."),
            UnterlageFailure.ZuGross => Unprocessable("Zu groß", $"Die Datei ist größer als {UploadCheck.MaxBytes / (1024 * 1024)} MB. Bitte in Teilen hochladen."),
            UnterlageFailure.ZuUmfangreich => Unprocessable("Zu umfangreich", "Das PDF hat zu viele Seiten oder zu viel Text, um es auf einmal zu lesen. Bitte in Teilen hochladen, etwa je Kapitel."),
            UnterlageFailure.Leer => Unprocessable("Leer", "Die Datei ist leer."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>The answer to deleting: a replaced version gets its own sentence, as a Unterlage goes from its newest version.</summary>
    public static Results<Ok<UnterlageLoeschung>, ValidationProblem, ProblemHttpResult> Geloescht(UnterlageResult<UnterlageLoeschung> result) =>
        result.Failure == UnterlageFailure.Ersetzt
            ? Conflict("Schon ersetzt", "Diese Fassung ist durch eine neuere ersetzt. Gelöscht wird eine Unterlage über ihre neueste Fassung, mit allen früheren.")
            : From(result);

    public static ProblemHttpResult NichtGefunden() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden", detail: "Diese Unterlage gibt es nicht (mehr).");

    public static ValidationProblem KeineDatei() =>
        InvalidInput.Field("datei", "Bitte eine PDF-Datei wählen.");

    /// <summary>The data sent as fields of the form before the file.</summary>
    public static UnterlageEingabe Eingabe(BankUpload upload)
    {
        string? Feld(string name) => upload.Felder.TryGetValue(name, out var wert) && !string.IsNullOrWhiteSpace(wert) ? wert.Trim() : null;
        int? Zahl(string name) => int.TryParse(Feld(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var zahl) ? zahl : null;
        return new UnterlageEingabe(
            Feld("titel"),
            Enum.TryParse<UnterlageArt>(Feld("art"), ignoreCase: false, out var art) && Enum.IsDefined(art) ? art : null,
            Zahl("jahrVon"),
            Zahl("jahrBis"),
            Feld("herausgeber"),
            Feld("quelleAdresse"),
            DateOnly.TryParseExact(Feld("stand"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stand) ? stand : null);
    }

    /// <summary>The original file, shown in the browser; the type is the one checked at upload, never the name's.</summary>
    public static IResult Original(HttpResponse response, UnterlageOriginal? original)
    {
        if (original is null)
        {
            return NichtGefunden();
        }

        SecurityHeaders.ForStoredDocument(response);
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(original.Dateiname);
        response.Headers.ContentDisposition = disposition.ToString();
        return TypedResults.Stream(original.Inhalt, original.MediaType == "text/markdown" ? "text/markdown; charset=utf-8" : original.MediaType, enableRangeProcessing: true);
    }

    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("titel", FieldErrorCode.Required) => "Bitte einen Titel eingeben.",
        ("herausgeber", FieldErrorCode.Required) => "Bitte angeben, von wem die Unterlage stammt (etwa „Eigene Notiz“).",
        ("art", _) => "Bitte die Art der Unterlage wählen.",
        ("jahrVon", FieldErrorCode.Required) => "Bitte das Veranlagungsjahr angeben.",
        ("jahrVon", _) or ("jahrBis", _) => "Bitte Jahre zwischen 2000 und 2100 angeben; „bis“ nicht vor „von“.",
        ("stand", _) => "Bitte das Datum angeben, auf dem die Unterlage steht.",
        ("quelleAdresse", _) => "Bitte eine vollständige https-Adresse angeben oder das Feld leer lassen.",
        ("text", FieldErrorCode.Required) => "Bitte den Text eingeben.",
        ("text", FieldErrorCode.TooLong) => $"Bitte höchstens {error.Limit?.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))} Zeichen; eine längere Unterlage bitte als PDF oder in Teilen.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);

    private static ProblemHttpResult Unprocessable(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: title, detail: detail);
}
