using System.Globalization;
using HumerBuchhaltung.Application.Uva;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Uva;

/// <summary>Turns the outcome of a step on the UVA into the answer, with German sentences.</summary>
internal static class UvaAnswers
{
    public static Results<Ok<UvaAuswertungView>, ValidationProblem, ProblemHttpResult> From(UvaResult result)
    {
        if (result.Value is { } view)
        {
            return TypedResults.Ok(view);
        }

        return result.Failure switch
        {
            UvaFailure.Invalid => InvalidInput.Fields(result.Errors
                .GroupBy(error => error.Field)
                .ToDictionary(group => group.Key, group => group.Select(For).ToArray())),
            UvaFailure.NotFound => NotFound(),
            UvaFailure.KeinRegelwerk => Conflict(
                "Kein Regelwerk",
                "Für das Jahr dieses Zeitraums gibt es noch kein Regelwerk. Ohne die Regeln des Jahres lassen sich die Kennzahlen nicht berechnen."),
            UvaFailure.NotBegun => Conflict(
                "Zeitraum hat noch nicht begonnen",
                "Dieser Zeitraum hat noch nicht begonnen und kann deshalb nicht gemeldet werden."),
            UvaFailure.Running => Conflict(
                "Zeitraum läuft noch",
                "Dieser Zeitraum läuft noch. Was bis zu seinem Ende anfällt, könnte danach nicht mehr hineingebucht werden. Soll er trotzdem schon als gemeldet gelten, bitte das ausdrücklich bestätigen."),
            UvaFailure.AlreadyReported => Conflict(
                "Schon gemeldet",
                "Dieser Zeitraum ist bereits als gemeldet markiert. Weicht etwas ab, wird eine Berichtigung gemeldet."),
            UvaFailure.NotReported => Conflict(
                "Noch nicht gemeldet",
                "Dieser Zeitraum ist noch nicht gemeldet. Eine Berichtigung gibt es erst nach der ersten Meldung."),
            UvaFailure.NothingToCorrect => Conflict(
                "Nichts zu berichtigen",
                "Die Werte von heute stimmen mit der Meldung überein. Eine Berichtigung ist nicht nötig."),
            UvaFailure.Concurrent => Conflict(
                "Inzwischen geändert",
                "Inzwischen hat jemand anderer diesen Zeitraum gemeldet oder seine Buchungen geändert. Bitte die Seite neu laden und noch einmal prüfen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    public static ProblemHttpResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Zeitraum nicht gefunden",
            detail: "Diesen Meldezeitraum gibt es für diesen Mandanten nicht. Ob monatlich oder vierteljährlich gemeldet wird, steht im Steuerprofil.");

    private static string For(UvaFieldError error) => error.Fehler switch
    {
        UvaEingabeFehler.Fehlt => "Bitte den Tag angeben, an dem die UVA in FinanzOnline abgeschickt wurde.",
        UvaEingabeFehler.InDerZukunft => $"Dieser Tag liegt in der Zukunft. Bitte den Tag angeben, an dem abgeschickt wurde, spätestens {Day(error.Grenze)}.",
        UvaEingabeFehler.VorZeitraumbeginn => $"Vor dem Beginn des Zeitraums am {Day(error.Grenze)} lässt er sich nicht melden. Bitte das Datum prüfen.",
        UvaEingabeFehler.VorLetzterMeldung => $"Die Berichtigung kann nicht vor der letzten Meldung am {Day(error.Grenze)} abgeschickt worden sein. Bitte das Datum prüfen.",
        _ => "Dieses Datum ist nicht möglich.",
    };

    private static string Day(DateOnly? day) => day?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
