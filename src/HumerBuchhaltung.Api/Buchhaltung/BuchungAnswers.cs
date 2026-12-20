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

    private const string NotTaken = "Die Eingabe wurde nicht übernommen.";

    public static Results<Ok<BuchungView>, ValidationProblem, ProblemHttpResult> From(BuchungResult result, string notPossible)
    {
        if (result.Value is { } view)
        {
            return TypedResults.Ok(view);
        }

        var refusal = Describe(result, new RefusalTexts(notPossible));
        return refusal.IsValidation ? refusal.AsValidationProblem() : refusal.AsProblem();
    }

    /// <summary>The refusal in words: status, title, the sentence that says what to do, and sentences per field.</summary>
    public static Refusal Describe(BuchungResult result, RefusalTexts texts)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(texts);
        return result.Failure switch
        {
            BuchungFailure.Invalid => new Refusal(StatusCodes.Status400BadRequest, NotTaken, null, Messages(result)),
            BuchungFailure.NotFound => new Refusal(
                StatusCodes.Status404NotFound,
                texts.NotFoundTitle ?? "Buchung nicht gefunden",
                texts.NotFound ?? "Diese Buchung gibt es nicht (mehr).",
                []),
            BuchungFailure.Locked => Locked(result.Sperre!),
            BuchungFailure.Stale => Conflict(
                "Inzwischen geändert",
                texts.Stale ?? "Diese Buchung wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und die Änderung noch einmal eintragen."),
            BuchungFailure.Duplicate => Duplicate(result),
            BuchungFailure.AlreadyCancelled => Conflict(
                "Schon storniert",
                "Diese Buchung ist bereits storniert. Ein zweites Storno würde sie doppelt aufheben."),
            BuchungFailure.NotPossible => Conflict("Nicht möglich", texts.NotPossible),
            BuchungFailure.InUse => Conflict(
                "Nicht mehr zurückzunehmen",
                texts.InUse ?? "Zu dieser Buchung gehören schon ein Beleg, ein Storno oder ein Wirtschaftsgut. Deshalb lässt sie sich nicht mehr löschen; korrigiert wird mit einem Storno."),
            BuchungFailure.AusJahresuebernahme => AusJahresuebernahme(result.Jahresuebernahme!),
            BuchungFailure.AusRechnung => AusRechnung(result.Rechnung!),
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
            $"„{error.Name}“ wird nicht angesetzt, nur zur Information erfasst: Vorsteuer gibt es daraus keine. Bitte den Steuerschlüssel „Ohne Vorsteuer“ wählen.",
        BuchungRule.SteuerschluesselUnbekannt =>
            $"Den Steuerschlüssel „{error.Name}“ gibt es im Regelwerk {error.Jahr} nicht. Bitte einen aus der Liste wählen.",
        BuchungRule.SteuerschluesselPasstNicht =>
            $"„{error.Name}“ passt nicht zur Art der Buchung. Bitte einen Steuerschlüssel für {ArtWord(error)} wählen.",
        BuchungRule.UmsatzsteuerOhneSatz =>
            $"Bei „{error.Name}“ steht keine Umsatzsteuer auf dem Beleg. Bitte 0 eintragen oder einen anderen Steuerschlüssel wählen.",
        BuchungRule.PrivatanteilNurBeiAusgabe => "Einen Privatanteil gibt es nur bei Ausgaben.",
        BuchungRule.KeinRegelwerk =>
            $"Für das Jahr {error.Jahr} gibt es kein Regelwerk; gebucht werden kann für {Stammdaten.FieldErrorMessages.JahreMitRegelwerk()}. Bitte das Datum prüfen.",
        BuchungRule.NachtragNichtImZeitraum =>
            $"Mit diesen Daten gehört die Buchung nicht in den gemeldeten Zeitraum „{error.Name}“. Als Nachtrag kommt nur, was bezahlt ist und in diesen Zeitraum fällt; alles andere wird wie gewohnt gebucht.",
        BuchungRule.JahreswechselNichtMoeglich =>
            $"Dem Jahr {error.Jahr} lässt sich diese Buchung nicht zuordnen. Das geht nur für regelmäßig wiederkehrende Zahlungen (so markierte Kategorien), die innerhalb von 15 Tagen um den Jahreswechsel bezahlt wurden und deren Leistung in {error.Jahr} liegt.",
        BuchungRule.SteuerschluesselNurFuerZeile =>
            $"„{error.Name}“ gilt nur für Kategorien der Zeile „{error.Hinweis}“ ({error.Jahr}). Bitte einen anderen Steuerschlüssel wählen – sonst fiele die Einnahme aus der UVA – oder eine Kategorie dieser Zeile.",
        BuchungRule.EntnahmeNurEigenverbrauch =>
            $"„Entnahme“ heißt: Es fließt kein Geld, weil die Beteiligten etwas privat verbraucht haben. Das gibt es nur bei Einnahmen auf Kategorien der Zeile „{error.Hinweis}“; bitte einen anderen Zahlungsweg wählen.",
        BuchungRule.SteuerschluesselNurFuerStatus =>
            $"„{error.Name}“ gilt nur, solange der Mandant laut Steuerprofil am Tag der Leistung Kleinunternehmer ist. Wer Umsatzsteuer verrechnet, bucht eine Einnahme mit 20 % oder 10 % – sonst fiele sie aus der UVA.",
        BuchungRule.JahrAbgeschlossen =>
            $"Das Jahr {error.Jahr} ist abgeschlossen: Seine Einnahmen-Ausgaben-Rechnung steht fest. Eine Buchung lässt sich diesem Jahr weder zuordnen noch aus ihm herausnehmen; Korrekturen laufen als Storno oder neue Buchung im offenen Jahr.",
        BuchungRule.ErwerbGemischt =>
            $"Ein innergemeinschaftlicher Erwerb („{error.Name}“) zählt mit der Rechnung, andere Vorsteuer je nach Besteuerung erst mit Zahlung oder Leistung – eine Buchung zählt aber nur in einem Zeitraum. Bitte die Positionen mit Vorsteuer als eigene Buchung erfassen; „Ohne Vorsteuer“ darf beim Erwerb bleiben.",
        BuchungRule.BelegUnbekannt =>
            "Einen der Belege gibt es in diesem Mandanten nicht (mehr). Bitte ihn aus der Buchung nehmen und die Datei noch einmal hochladen.",
        BuchungRule.BelegVerworfen =>
            "Einer der Belege wurde inzwischen verworfen. Bitte ihn aus der Buchung nehmen oder in der Belegprüfung wiederherstellen.",
        BuchungRule.BelegSchonZugeordnet =>
            "Einer der Belege gehört inzwischen zu einer anderen Buchung. Bitte ihn aus dieser Buchung nehmen.",
        BuchungRule.BelegBeimLohnzettel =>
            "Einer der Belege ist als PDF eines Lohnzettels eingetragen. Bitte ihn aus dieser Buchung nehmen oder zuerst beim Lohnzettel herausnehmen.",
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

    private static Refusal Locked(BuchungSperre sperre)
    {
        var detail = sperre switch
        {
            { Jahr: { } jahr } => JahrAbgeschlossen(jahr),
            { Zeitraum: { } zeitraum } =>
                $"Der Zeitraum „{zeitraum}“ ist bereits gemeldet. Dort wird nichts mehr gebucht oder geändert; Korrekturen laufen als Storno im laufenden Zeitraum. Fehlt dort eine Einnahme, wird sie auf der Seite „UVA“ als Nachtrag erfasst.",
            { Status: BuchungStatus.Festgeschrieben } =>
                "Diese Buchung ist mit der Jahreserklärung festgeschrieben und lässt sich nicht mehr ändern oder löschen. Korrekturen laufen als Storno.",
            _ =>
                "Diese Buchung ist in einer abgegebenen UVA enthalten und lässt sich nicht mehr ändern oder löschen. Korrekturen laufen als Storno.",
        };
        return new Refusal(
            StatusCodes.Status409Conflict,
            sperre.Jahr is null ? "Zeitraum gesperrt" : "Jahr abgeschlossen",
            detail,
            sperre.Field is { } field ? new Dictionary<string, string[]> { [field] = [detail] } : []);
    }

    /// <summary>The sentence for anything refused because a year is closed (S1-14): what stays, and what to do instead.</summary>
    public static string JahrAbgeschlossen(int jahr) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Das Jahr {jahr} ist abgeschlossen. Dort wird nichts mehr gebucht, geändert oder gelöscht. Korrekturen laufen als Storno oder als neue Buchung mit einem Datum im offenen Jahr.");

    /// <summary>
    /// The same business case seems booked already (docs/DOPPELTE.md). The answer names the best Buchung found as
    /// <c>bestehendeBuchung</c> and every one found, best first, with how sure and why as <c>doppelte</c>; as field errors it
    /// says so at the Belegnummer and at the flag that saves anyway.
    /// </summary>
    private static Refusal Duplicate(BuchungResult result)
    {
        var doppelte = result.Doppelte ?? [];
        var erste = doppelte.Count > 0 ? doppelte[0] : null;
        var gleicheNummer = erste is null || erste.Gruende.Any(grund => grund.Grund == GeschaeftsfallGrund.GleicheBelegnummer);
        var detail = erste is not null
            ? DoppelteTexte.Gestoppt(erste.Buchung, gleicheNummer)
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Zu diesem Partner gibt es schon eine Buchung mit der Belegnummer {result.Dublette!.Belegnummer} vom {result.Dublette.Datum:dd.MM.yyyy}. Ein Beleg, der zweimal gebucht wird, zählt doppelt. Ist es wirklich ein anderer Beleg, bitte „Trotzdem speichern“ wählen.");
        return new Refusal(
            StatusCodes.Status409Conflict,
            gleicheNummer ? "Beleg schon gebucht" : "Wahrscheinlich schon gebucht",
            detail,
            new Dictionary<string, string[]> { ["belegnummer"] = [detail], [TrotzdemField] = [detail] },
            new Dictionary<string, object?> { ["bestehendeBuchung"] = result.Dublette, ["doppelte"] = doppelte });
    }

    /// <summary>The Buchung belongs to a yearly transfer and is changed or taken back only there.</summary>
    private static Refusal AusJahresuebernahme(BuchungJahresuebernahme herkunft)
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
            $"Diese Buchung stammt aus {woher} und lässt sich hier weder ändern, löschen noch stornieren, damit sie zur übernommenen Berechnung passt. Zum Korrigieren auf der Seite {seite} die Übernahme zurücknehmen, ändern und neu übernehmen. Erst wenn die Buchung gemeldet ist, wird sie hier storniert; danach lässt sich die Übernahme auf der Seite {seite} freigeben und neu machen.");
    }

    /// <summary>The Buchung belongs to an issued invoice and changes only there.</summary>
    private static Refusal AusRechnung(BuchungRechnung rechnung)
    {
        var was = rechnung.Stornorechnung ? "Stornorechnung" : "Rechnung";
        return Conflict(
            "Aus einer Rechnung",
            $"Diese Buchung gehört zur {was} {rechnung.Nummer} und lässt sich hier weder ändern, löschen noch stornieren, damit Buchung und Rechnung übereinstimmen. Die Zahlung wird auf der Seite „Rechnungen“ bei der {was} bestätigt; korrigiert wird eine Rechnung dort mit einer Stornorechnung.");
    }

    private static Refusal Conflict(string title, string detail) => new(StatusCodes.Status409Conflict, title, detail, []);
}

/// <summary>
/// The sentences that depend on what the step was about; everything else reads the same for every
/// step on a Buchung. <see cref="NotPossible"/> is required, because what is not possible differs by step.
/// </summary>
internal sealed record RefusalTexts(string NotPossible, string? NotFoundTitle = null, string? NotFound = null, string? InUse = null, string? Stale = null);

/// <summary>A refusal as the answer shows it: a validation problem (400) or a problem with sentences per field in <c>errors</c>.</summary>
internal sealed record Refusal(int Status, string Title, string? Detail, Dictionary<string, string[]> Errors, Dictionary<string, object?>? More = null)
{
    public bool IsValidation => Status == StatusCodes.Status400BadRequest;

    /// <summary>The one sentence that says what is wrong: the detail, or the sentences of the fields.</summary>
    public string Sentence => Detail ?? string.Join(" ", Errors.Values.SelectMany(messages => messages).Distinct());

    public ValidationProblem AsValidationProblem() =>
        TypedResults.ValidationProblem(Errors, detail: Detail, title: Title, extensions: More);

    public ProblemHttpResult AsProblem()
    {
        var extensions = new Dictionary<string, object?>(More ?? []);
        if (Errors.Count > 0)
        {
            extensions["errors"] = Errors;
        }

        return TypedResults.Problem(statusCode: Status, title: Title, detail: Detail, extensions: extensions.Count > 0 ? extensions : null);
    }
}
