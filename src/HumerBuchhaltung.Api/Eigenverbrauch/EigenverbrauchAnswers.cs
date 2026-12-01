using System.Globalization;
using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Eigenverbrauch;

/// <summary>Turns the outcome of a step of the Eigenverbrauch into the answer, with German sentences that say what to do.</summary>
internal static class EigenverbrauchAnswers
{
    public static Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult> From(EigenverbrauchResult result)
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        var jahr = result.Jahr.ToString(CultureInfo.InvariantCulture);
        return result.Failure switch
        {
            EigenverbrauchFailure.Invalid => InvalidInput.Fields(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(error => For(error, jahr)).Distinct().ToArray())),
            EigenverbrauchFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Nicht gefunden",
                detail: "Diesen Standort, diese Quelle oder diese Rechnung gibt es in diesem Mandanten nicht (mehr)."),
            EigenverbrauchFailure.Stale => Conflict(
                "Inzwischen geändert",
                $"Der Eigenverbrauch {jahr} wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            EigenverbrauchFailure.Uebernommen => Conflict(
                "Jahr übernommen",
                $"Der Eigenverbrauch {jahr} ist schon in die Buchhaltung übernommen. Er ändert sich nicht mehr, und ein zweites Mal wird er nicht übernommen. Zum Korrigieren zuerst auf dieser Seite die Übernahme zurücknehmen."),
            EigenverbrauchFailure.NichtUebernommen => Conflict(
                "Nicht übernommen",
                $"Der Eigenverbrauch {jahr} ist nicht übernommen; es gibt nichts zurückzunehmen."),
            EigenverbrauchFailure.KeinErgebnis => Unvollstaendig(result.Fehlt ?? [], jahr),
            EigenverbrauchFailure.KeineKategorie => Conflict(
                "Keine Kategorie für den Eigenverbrauch",
                $"Keine Kategorie führt {jahr} in die Zeile „Eigenverbrauch“. Bitte unter Stammdaten → Kategorien eine Einnahmen-Kategorie wie „Eigenverbrauch“ anlegen oder einer bestehenden für {jahr} diese Zeile zuordnen und dann noch einmal übernehmen."),
            EigenverbrauchFailure.KeinStandort => Conflict(
                "Kein Standort",
                "Für diesen Mandanten ist noch kein Standort angelegt. Bitte unter Stammdaten → Standorte den Standort mit dem Hauszähler anlegen."),
            EigenverbrauchFailure.KeinRegelwerk => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Kein Regelwerk",
                detail: $"Für {jahr} gibt es noch kein Regelwerk. Der Eigenverbrauch wird berechnet, sobald die Regeln für dieses Jahr feststehen."),
            EigenverbrauchFailure.Anhang => Conflict(
                "Anhang nicht abgelegt",
                "Die Berechnung ließ sich nicht als PDF bei der Buchung ablegen oder von ihr lösen; es wurde nichts geändert. Bitte noch einmal versuchen."),
            EigenverbrauchFailure.Buchung => Buchung(result),
            EigenverbrauchFailure.JahrAbgeschlossen => Conflict(
                "Jahr abgeschlossen",
                $"Das Jahr {jahr} ist abgeschlossen. Der Eigenverbrauch {jahr} und seine Übernahme in die Buchhaltung bleiben, wie sie sind."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    private static string For(FieldError error, string jahr) => (error.Field, error.Code) switch
    {
        ("kwh", FieldErrorCode.OutOfRange) => "Bitte eine Menge in kWh angeben, die größer als 0 und kleiner als 10 Millionen ist.",
        ("kwh" or "zaehlerstandBeginn" or "zaehlerstandEnde", FieldErrorCode.InvalidValue) => "Bitte kWh mit höchstens drei Nachkommastellen angeben.",
        ("kwh", FieldErrorCode.Inconsistent) => "Bei einem Zählerstand ist die Menge der Unterschied der beiden Ablesungen. Bitte Menge oder Zählerstände richtigstellen.",
        ("zaehlerstandEnde", FieldErrorCode.Inconsistent) => "Der Zählerstand am Ende darf nicht kleiner sein als am Beginn.",
        ("art", FieldErrorCode.Inconsistent) => "Zählerstände gehören nur zur Quelle „Zählerstand“. Bitte die Art ändern oder die Zählerstände leeren.",
        ("von" or "bis", FieldErrorCode.OutOfRange) => $"Der Zeitraum muss das Jahr {jahr} berühren.",
        ("bis", FieldErrorCode.Inconsistent) => "Das Ende darf nicht vor dem Beginn liegen.",
        ("energiekostenNetto", FieldErrorCode.OutOfRange) => "Bitte die Energiekosten netto in Euro angeben; sie können nicht negativ sein.",
        ("lieferantId", FieldErrorCode.Required) => "Bitte den Stromlieferanten wählen.",
        ("lieferantId", FieldErrorCode.UnknownReference) => "Diesen Stromlieferanten gibt es in diesem Mandanten nicht. Bitte einen aus der Liste wählen.",
        ("buchungId" or "belegId", FieldErrorCode.UnknownReference) => "Diese Buchung oder diesen Beleg gibt es in diesem Mandanten nicht.",
        ("eigenerWertCent", FieldErrorCode.Required) => "Bitte den eigenen Wert je kWh in Cent angeben, zum Beispiel 2,9.",
        ("eigenerWertCent", FieldErrorCode.OutOfRange) => "Bitte einen Wert je kWh in Cent angeben, der größer als 0 und kleiner als 100 ist.",
        ("eigenerWertCent", FieldErrorCode.InvalidValue) => "Bitte den Wert in Cent mit höchstens drei Nachkommastellen angeben.",
        ("eigenerWertQuelle", FieldErrorCode.Required) => "Bitte angeben, woher der Wert kommt, zum Beispiel „Durchschnittlicher Einspeisepreis laut Portal“.",
        ("eigenerWertCent" or "eigenerWertQuelle", FieldErrorCode.Inconsistent) => "Ein eigener Wert gehört nur zur Bewertung „Eigener Wert je kWh“.",
        ("preisbestandteile", FieldErrorCode.Required) => "Bitte mindestens einen Preisbestandteil wählen, üblicherweise den Energiepreis.",
        ("preisbestandteileBegruendung", FieldErrorCode.Required) => "Bitte begründen, warum genau diese Preisbestandteile zählen.",
        ("umsatzsteuerBegruendung", FieldErrorCode.Required) => "Bitte begründen, warum die Umsatzsteuer so behandelt wird.",
        ("steuerschluessel", FieldErrorCode.Required) => "Bitte den Steuerschlüssel wählen, mit dem der Eigenverbrauch versteuert wird, zum Beispiel 20 % USt.",
        ("steuerschluessel", FieldErrorCode.Inconsistent) => "Ohne Umsatzsteuer gehört kein Steuerschlüssel dazu.",
        ("steuerschluessel", FieldErrorCode.NotInRegelwerk) => $"Diesen Steuerschlüssel gibt es im Regelwerk {jahr} nicht für steuerpflichtige Einnahmen. Bitte einen aus der Liste wählen.",
        ("kategorieId", FieldErrorCode.Required) => "Bitte die Kategorie wählen, in die der Eigenverbrauch gebucht wird.",
        ("kategorieId", FieldErrorCode.NotInRegelwerk) => "Diese Kategorie führt in diesem Jahr nicht in die Zeile „Eigenverbrauch“. Bitte eine aus der Liste wählen.",
        ("geschaeftspartnerId", FieldErrorCode.Required) => "Bitte den Geschäftspartner der Buchung wählen, üblicherweise die Beteiligten, die den Strom privat verbraucht haben.",
        ("geschaeftspartnerId", FieldErrorCode.UnknownReference) => "Diesen Geschäftspartner gibt es in diesem Mandanten nicht.",
        ("version", FieldErrorCode.Required) => "Bitte die Seite neu laden; die Änderung braucht den Stand, auf dem sie beruht.",
        _ => FieldErrorMessages.For(error),
    };

    private static ProblemHttpResult Unvollstaendig(IReadOnlyList<EigenverbrauchFehlt> fehlt, string jahr)
    {
        var teile = fehlt.Select(entry => entry switch
        {
            EigenverbrauchFehlt.Zukauf => "eine gewählte Quelle für den Zukauf",
            EigenverbrauchFehlt.Erzeugung => "eine gewählte Quelle für die Erzeugung",
            EigenverbrauchFehlt.Verkauf => "eine gewählte Quelle für den Verkauf",
            EigenverbrauchFehlt.Rechnungen => $"mindestens eine Rechnung des Stromlieferanten aus {jahr}",
            EigenverbrauchFehlt.VerkaufUeberErzeugung => "ein Verkauf, der nicht größer ist als die Erzeugung",
            EigenverbrauchFehlt.KeinEigenverbrauch => "ein Eigenverbrauch: Erzeugung und Verkauf sind gleich, selbst verbraucht wurde nichts",
            EigenverbrauchFehlt.JahrLaeuftNoch => $"das Ende des Jahres: {jahr} wird ab dem 1. Jänner übernommen, wenn alle Mengen feststehen",
            EigenverbrauchFehlt.Steuerschluessel => $"ein Steuerschlüssel des Regelwerks {jahr} für den Eigenverbrauch (in den Einstellungen die Umsatzsteuer neu wählen)",
            EigenverbrauchFehlt.EigenerWert => $"der eigene Wert je kWh für {jahr} mit seiner Quelle (in den Einstellungen)",
            EigenverbrauchFehlt.EigenerWertPruefen => $"die Bestätigung des eigenen Werts je kWh für {jahr}: er ist aus dem Vorjahr vorgeschlagen (in den Einstellungen prüfen und speichern)",
            _ => throw UnexpectedOutcome.Of(entry),
        });
        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Noch kein Ergebnis",
            detail: $"Für die Übernahme fehlt noch: {string.Join(", ", teile)}.",
            extensions: new Dictionary<string, object?> { ["fehlt"] = fehlt.Select(entry => entry.ToString()).ToArray() });
    }

    /// <summary>The books refused the Buchung of the transfer, or taking it back. Their answer says why; field errors move to the fields of the transfer.</summary>
    private static Results<Ok<EigenverbrauchView>, ValidationProblem, ProblemHttpResult> Buchung(EigenverbrauchResult result)
    {
        var answer = BuchungAnswers.From(
            result.Buchung!,
            "Die Buchung des Eigenverbrauchs lässt sich so nicht übernehmen oder zurücknehmen.").Result;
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
        _ when field.EndsWith("kategorieId", StringComparison.Ordinal) => "kategorieId",
        _ => string.Empty,
    };

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
