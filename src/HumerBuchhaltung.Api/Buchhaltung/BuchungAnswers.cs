using System.Globalization;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Domain.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>Turns the outcome of a step on a Buchung into the answer, with German sentences per field.</summary>
internal static class BuchungAnswers
{
    /// <summary>The field of the request that, set to true, saves a Buchung although the same Beleg seems booked already.</summary>
    public const string TrotzdemField = "trotzdemSpeichern";

    public static Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult> From(BuchungResult result, string notPossible)
    {
        if (result.Value is { } view)
        {
            return TypedResults.Ok(view);
        }

        return result.Failure switch
        {
            BuchungFailure.Invalid => InvalidInput.Fields(Messages(result)),
            BuchungFailure.NotFound => NotFound(),
            BuchungFailure.Locked => Locked(result.Sperre!),
            BuchungFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Diese Buchung wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            BuchungFailure.Duplicate => Duplicate(result.Dublette!),
            BuchungFailure.AlreadyCancelled => Conflict(
                "Schon storniert",
                "Diese Buchung ist bereits storniert. Ein zweites Storno würde sie doppelt aufheben."),
            BuchungFailure.NotPossible => Conflict("Nicht möglich", notPossible),
            BuchungFailure.InUse => Conflict(
                "Nicht mehr zurückzunehmen",
                "Zu dieser Buchung gehören schon ein Beleg, ein Storno oder ein Wirtschaftsgut. Deshalb lässt sie sich nicht mehr löschen; korrigiert wird mit einem Storno."),
            BuchungFailure.AusJahresuebernahme => AusJahresuebernahme(result.Jahresuebernahme!),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    public static ProblemHttpResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Buchung nicht gefunden",
            detail: "Diese Buchung gibt es nicht (mehr).");

    /// <summary>The sentence for a broken rule of the books.</summary>
    public static string For(BuchungRuleError error) => error.Rule switch
    {
        BuchungRule.KategoriePasstNicht =>
            $"„{error.Name}“ passt nicht zur Art der Buchung. Bitte eine Kategorie für {ArtWord(error)} wählen.",
        BuchungRule.KategorieNichtAnsetzbar =>
            $"„{error.Name}“ wird in diesen Büchern nicht erfasst.{(error.Hinweis is { } hinweis ? $" {hinweis}" : string.Empty)} Bitte die Position entfernen oder eine andere Kategorie wählen.",
        BuchungRule.SteuerschluesselUnbekannt =>
            $"Den Steuerschlüssel „{error.Name}“ gibt es im Regelwerk {error.Jahr} nicht. Bitte einen aus der Liste wählen.",
        BuchungRule.SteuerschluesselPasstNicht =>
            $"„{error.Name}“ passt nicht zur Art der Buchung. Bitte einen Steuerschlüssel für {ArtWord(error)} wählen.",
        BuchungRule.UmsatzsteuerOhneSatz =>
            $"Bei „{error.Name}“ steht keine Umsatzsteuer auf dem Beleg. Bitte 0 eintragen oder einen anderen Steuerschlüssel wählen.",
        BuchungRule.PrivatanteilNurBeiAusgabe => "Einen Privatanteil gibt es nur bei Ausgaben.",
        BuchungRule.KeinRegelwerk =>
            $"Für das Jahr {error.Jahr} gibt es kein Regelwerk; gebucht werden kann für {string.Join(" und ", RegelwerkAuskunft.Jahre)}. Bitte das Datum prüfen.",
        BuchungRule.NachtragNichtImZeitraum =>
            $"Mit diesen Daten gehört die Buchung nicht in den gemeldeten Zeitraum „{error.Name}“. Als Nachtrag kommt nur, was bezahlt ist und in diesen Zeitraum fällt; alles andere wird wie gewohnt gebucht.",
        BuchungRule.BelegUnbekannt =>
            "Einen der Belege gibt es in diesem Mandanten nicht (mehr). Bitte ihn aus der Buchung nehmen und die Datei noch einmal hochladen.",
        BuchungRule.BelegVerworfen =>
            "Einer der Belege wurde inzwischen verworfen. Bitte ihn aus der Buchung nehmen oder in der Belegprüfung wiederherstellen.",
        BuchungRule.BelegSchonZugeordnet =>
            "Einer der Belege gehört inzwischen zu einer anderen Buchung. Bitte ihn aus dieser Buchung nehmen.",
        BuchungRule.BelegeNurBeimErfassen =>
            "Belege einer bestehenden Buchung werden einzeln zugeordnet oder gelöst, nicht mit einer Änderung der Buchung.",
        _ => "Das ist so nicht möglich.",
    };

    private static string ArtWord(BuchungRuleError error) => error.Art == BuchungArt.Einnahme ? "Einnahmen" : "Ausgaben";

    private static Dictionary<string, string[]> Messages(BuchungResult result) =>
        result.Errors.Select(error => (error.Field, Message: FieldErrorMessages.For(error)))
            .Concat(result.RuleErrors.Select(error => (error.Field, Message: For(error))))
            .GroupBy(entry => entry.Field)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Message).Distinct().ToArray());

    private static ProblemHttpResult Locked(BuchungSperre sperre)
    {
        var detail = sperre switch
        {
            { Zeitraum: { } zeitraum } =>
                $"Der Zeitraum „{zeitraum}“ ist bereits gemeldet. Dort wird nichts mehr gebucht oder geändert; Korrekturen laufen als Storno im laufenden Zeitraum.",
            { Status: BuchungStatus.Festgeschrieben } =>
                "Diese Buchung ist mit der Jahreserklärung festgeschrieben und lässt sich nicht mehr ändern oder löschen. Korrekturen laufen als Storno.",
            _ =>
                "Diese Buchung ist in einer abgegebenen UVA enthalten und lässt sich nicht mehr ändern oder löschen. Korrekturen laufen als Storno.",
        };
        var extensions = sperre.Field is { } field
            ? new Dictionary<string, object?> { ["errors"] = new Dictionary<string, string[]> { [field] = [detail] } }
            : null;
        return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Zeitraum gesperrt", detail: detail, extensions: extensions);
    }

    /// <summary>
    /// The same Beleg seems booked already. The answer names the Buchung found and, as field errors,
    /// says so at the Belegnummer and at the flag that saves anyway.
    /// </summary>
    private static ProblemHttpResult Duplicate(BuchungVerweis existing)
    {
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"Zu diesem Partner gibt es schon eine Buchung mit der Belegnummer {existing.Belegnummer} vom {existing.Datum:dd.MM.yyyy}. Ein Beleg, der zweimal gebucht wird, zählt doppelt. Ist es wirklich ein anderer Beleg, bitte „Trotzdem speichern“ wählen.");
        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Beleg schon gebucht",
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["errors"] = new Dictionary<string, string[]> { ["belegnummer"] = [detail], [TrotzdemField] = [detail] },
                ["bestehendeBuchung"] = existing,
            });
    }

    /// <summary>The Buchung belongs to a yearly transfer and is changed or taken back only there.</summary>
    private static ProblemHttpResult AusJahresuebernahme(BuchungJahresuebernahme herkunft)
    {
        var jahr = herkunft.Jahr.ToString(CultureInfo.InvariantCulture);
        var (woher, seite) = herkunft.Art switch
        {
            JahresuebernahmeArt.Fahrtenliste => ($"der Fahrtenliste {jahr}", "„Fahrten“"),
            JahresuebernahmeArt.Eigenverbrauch => ($"der Berechnung „Eigenverbrauch {jahr}“", "„Eigenverbrauch“"),
            _ => throw UnexpectedOutcome.Of(herkunft.Art),
        };
        return Conflict(
            "Aus einer Jahresübernahme",
            $"Diese Buchung stammt aus {woher} und lässt sich hier weder ändern noch löschen, damit sie zur übernommenen Berechnung passt. Zum Korrigieren auf der Seite {seite} die Übernahme zurücknehmen, ändern und neu übernehmen; das geht, solange die Buchung nicht gemeldet ist.");
    }

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
