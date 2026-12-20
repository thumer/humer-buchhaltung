using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Fahrten;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Fahrten;

/// <summary>Turns the outcome of a step of the Fahrtenliste into the answer, with German sentences that say what to do.</summary>
internal static class FahrtenAnswers
{
    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(FahrtenResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        var jahr = result.Jahr?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "dieses Jahr";
        return result.Failure switch
        {
            FahrtenFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            FahrtenFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Fahrt nicht gefunden",
                detail: "Diese Fahrt gibt es nicht (mehr)."),
            FahrtenFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Diese Fahrt wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            FahrtenFailure.Uebernommen => Conflict(
                "Jahr übernommen",
                $"Die Fahrtenliste {jahr} ist schon in die Buchhaltung übernommen. Ihre Fahrten ändern sich nicht mehr, und ein zweites Mal wird sie nicht übernommen. Zum Korrigieren zuerst die Übernahme zurücknehmen; das geht, solange die Buchung nicht gemeldet ist."),
            FahrtenFailure.NichtUebernommen => Conflict(
                "Nicht übernommen",
                $"Die Fahrtenliste {jahr} ist nicht übernommen; es gibt nichts zurückzunehmen."),
            FahrtenFailure.KeineFahrten => Conflict(
                "Keine Fahrten",
                $"Für {jahr} sind keine Fahrten eingetragen; es gibt nichts zu übernehmen."),
            FahrtenFailure.KeineReisekategorie => Conflict(
                "Keine Kategorie für Fahrtkosten",
                $"Keine Kategorie führt {jahr} in die Zeile „Reise- und Fahrtspesen“. Bitte unter Stammdaten → Kategorien eine Ausgaben-Kategorie wie „Fahrtkosten“ anlegen oder einer bestehenden für {jahr} diese Zeile zuordnen und dann noch einmal übernehmen."),
            FahrtenFailure.KeinRegelwerk => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: $"Für {jahr} gibt es noch kein Regelwerk und damit keine Sätze für das Kilometergeld. Fahrten werden eingetragen, sobald die Regeln für dieses Jahr feststehen."),
            FahrtenFailure.Buchung => Buchung(result),
            FahrtenFailure.JahrAbgeschlossen => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Jahr abgeschlossen",
                detail: $"Das Jahr {jahr} ist abgeschlossen. Seine Fahrten und ihre Übernahme in die Buchhaltung bleiben, wie sie sind; eine Fahrt wird nur noch in einem offenen Jahr eingetragen."),
            FahrtenFailure.Anhang => Conflict(
                "Fahrtenliste nicht abgelegt",
                "Die Fahrtenliste ließ sich nicht als PDF bei der Buchung ablegen oder von ihr lösen; es wurde nichts geändert. Bitte noch einmal versuchen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("kmEinfach", FieldErrorCode.InvalidValue) => "Bitte die Kilometer mit höchstens einer Nachkommastelle angeben, zum Beispiel 8,4.",
        ("kmEinfach", FieldErrorCode.OutOfRange) =>
            $"Bitte eine Strecke zwischen 0,1 und {Kilometer.MaxEinfach.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} km für die einfache Fahrt angeben.",
        ("mitfahrer", FieldErrorCode.OutOfRange) => $"Bitte zwischen 0 und {Fahrt.MaxMitfahrer} Mitfahrer angeben.",
        ("mitfahrerNamen", FieldErrorCode.Inconsistent) => "Namen nur angeben, wenn jemand mitgefahren ist; sonst bitte die Zahl der Mitfahrer eintragen.",
        ("kategorieId", FieldErrorCode.Required) => "Bitte die Kategorie wählen, in die das Kilometergeld gebucht wird.",
        ("kategorieId", FieldErrorCode.NotInRegelwerk) => "Diese Kategorie führt in diesem Jahr nicht in die Zeile „Reise- und Fahrtspesen“. Bitte eine aus der Liste wählen.",
        ("geschaeftspartnerId", FieldErrorCode.Required) => "Bitte den Geschäftspartner der Buchung wählen, zum Beispiel die Beteiligten, die die Fahrten bezahlt haben.",
        ("datum", FieldErrorCode.OutOfRange) => "Das Datum der Buchung muss im Jahr der Fahrten liegen.",
        _ => FieldErrorMessages.For(error),
    };

    /// <summary>
    /// The books refused the Buchung of the transfer, or taking it back. Their answer says why; field
    /// errors are moved to the fields of the transfer (Kategorie, Geschäftspartner, Datum).
    /// </summary>
    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Buchung<T>(FahrtenResult<T> result)
        where T : class
    {
        var answer = BuchungAnswers.From(
            result.Buchung!,
            "Die Buchung der Fahrtenliste lässt sich so nicht mehr ändern. Bitte die Übernahme zurücknehmen und neu übernehmen, solange das Jahr nicht abgeschlossen ist.").Result;
        return answer switch
        {
            ValidationProblem problem => InvalidInput.Fields(
                problem.ProblemDetails.Errors
                    .GroupBy(entry => TransferField(entry.Key))
                    .ToDictionary(group => group.Key, group => group.SelectMany(entry => entry.Value).Distinct().ToArray())),
            ProblemHttpResult problem => problem,
            _ => throw UnexpectedOutcome.Of(result.Buchung!.Failure),
        };
    }

    private static string TransferField(string field) => field switch
    {
        "geschaeftspartnerId" => "geschaeftspartnerId",
        "belegdatum" or "leistungsdatum" or "zahlungsdatum" or "datum" => "datum",
        _ when field.EndsWith("kategorieId", StringComparison.Ordinal) => "kategorieId",
        _ => string.Empty,
    };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
