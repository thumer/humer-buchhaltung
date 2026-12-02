using System.Globalization;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Application.Uebernahmen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Uebernahmen;

/// <summary>
/// The answers of the takeover in German. Errors of the file are listed under <c>datei</c>, each
/// sentence starting with where in the workbook it is („1. Quartal, Tabelle1!7: …“); errors of an
/// assignment under <c>partner:&lt;name&gt;</c>, <c>anlage:&lt;Überschrift&gt;</c> and <c>ersetzen</c>,
/// so that the screen can show them at the line concerned.
/// </summary>
internal static class UebernahmeAnswers
{
    public const string DateiFeld = "datei";

    /// <summary>
    /// The file as the application reads it, or why it cannot: a value in the wrong form (with the place in the file),
    /// or more than <see cref="UebernahmeDatei.MaxBytes"/>.
    /// </summary>
    public static Gelesen Read(JsonElement datei, JsonSerializerOptions options)
    {
        if (datei.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return new Gelesen(null, null, null);
        }

        if (Encoding.UTF8.GetByteCount(datei.GetRawText()) > UebernahmeDatei.MaxBytes)
        {
            return new Gelesen(null, null, TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Datei zu groß",
                detail: "Die Übergabedatei ist größer als 5 MB. Bitte in Teilen übernehmen: das Werkzeug je Quartal mit einem eigenen Ordner laufen lassen und die Dateien nacheinander hochladen."));
        }

        try
        {
            return new Gelesen(datei.Deserialize<UebernahmeDatei>(options), null, null);
        }
        catch (JsonException exception)
        {
            var stelle = exception.Path is { Length: > 2 } path ? path[2..] : "einer Stelle";
            return new Gelesen(null, InvalidInput.WithTitle(
                "Die Datei wurde nicht übernommen.",
                DateiFeld,
                $"Die Datei lässt sich bei „{stelle}“ nicht lesen: Dort steht ein Wert in falscher Form (Datum als JJJJ-MM-TT, Beträge als Zahl mit Punkt, Art und Abschnitt mit den Namen des Werkzeugs). Bitte die Datei mit dem Werkzeug neu schreiben, statt sie von Hand zu ändern."), null);
        }
    }

    /// <summary>The outcome of <see cref="Read"/>: the file, or exactly one of the two refusals.</summary>
    public sealed record Gelesen(UebernahmeDatei? Datei, ValidationProblem? Unlesbar, ProblemHttpResult? ZuGross);

    public static Results<Ok<UebernahmeErgebnis>, ValidationProblem, ProblemHttpResult> From(UebernahmeResult result)
    {
        if (result.Value is { } ergebnis)
        {
            return TypedResults.Ok(ergebnis);
        }

        return result.Failure switch
        {
            UebernahmeFailure.Invalid => Invalid(result.Errors),
            UebernahmeFailure.NichtsNeues => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Nichts zu übernehmen",
                detail: "Genau diese Datei ist schon übernommen, und es ist nichts zum Ersetzen oder erneuten Übernehmen ausgewählt."),
            UebernahmeFailure.Concurrent => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Inzwischen übernommen",
                detail: "Dieselben Zeilen wurden eben an anderer Stelle übernommen. Bitte die Datei noch einmal prüfen lassen."),
            UebernahmeFailure.JahrAbgeschlossen => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Jahr abgeschlossen",
                detail: "Das Jahr dieser Datei ist abgeschlossen. In ein abgeschlossenes Jahr wird nichts mehr übernommen."),
            UebernahmeFailure.Vorschlaege => TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    [DateiFeld] =
                    [
                        .. result.Vorschlaege.Select(fehler =>
                            $"{fehler.Ort}: {BuchungAnswers.Describe(fehler.Result, new RefusalTexts("Diese Zeile lässt sich so nicht als Vorschlag übernehmen.")).Sentence}"),
                    ],
                },
                title: "Die Datei wurde nicht übernommen.",
                detail: "Keine Zeile wurde übernommen. Bitte die genannten Zeilen in der Mappe oder die Zuordnung richtigstellen."),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    public static ValidationProblem Invalid(IReadOnlyList<UebernahmeFehler> errors) =>
        TypedResults.ValidationProblem(
            errors
                .GroupBy(Key)
                .ToDictionary(group => group.Key, group => group.Select(Sentence).Distinct().ToArray()),
            title: "Die Datei wurde nicht übernommen.");

    private static string Key(UebernahmeFehler fehler) => fehler.Feld switch
    {
        var feld when feld.StartsWith("partner:", StringComparison.Ordinal) || feld.StartsWith("anlage:", StringComparison.Ordinal) => feld[..feld.LastIndexOf('.')],
        "ersetzen" or "erneut" => fehler.Feld,
        _ => DateiFeld,
    };

    private static string Sentence(UebernahmeFehler fehler)
    {
        var satz = For(fehler);
        return fehler.Ort is null ? satz : $"{fehler.Ort}: {satz}";
    }

    private static string For(UebernahmeFehler fehler) => (Field(fehler.Feld), fehler.Code) switch
    {
        ("datei", FieldErrorCode.Required) => "Bitte eine Übergabedatei wählen.",
        ("format", _) => "Das ist keine Übergabedatei des Übernahme-Werkzeugs. Bitte die Datei wählen, die „hb-uebernahme read … --target …“ geschrieben hat.",
        ("formatVersion", _) => string.Create(CultureInfo.InvariantCulture, $"Diese Übergabedatei hat ein anderes Format (gelesen wird Version {UebernahmeDatei.FormatVersionAktuell}). Bitte sie mit dem aktuellen Werkzeug neu schreiben."),
        ("jahr", FieldErrorCode.JahrAbgeschlossen) => $"Das Jahr {fehler.Limit} ist abgeschlossen. In ein abgeschlossenes Jahr wird nichts mehr übernommen.",
        ("jahr", _) => $"Für dieses Jahr gibt es kein Regelwerk; übernommen werden können {Stammdaten.FieldErrorMessages.JahreMitRegelwerk()}.",
        ("quartale", _) => "Die Datei enthält kein Quartal.",
        ("quartal", _) => "Ein Quartal fehlt oder kommt doppelt vor. Bitte die Datei neu schreiben.",
        ("buchungen", FieldErrorCode.TooMany) => $"Die Datei hat mehr als {fehler.Limit} Zeilen. Bitte in Teilen übernehmen, etwa je Quartal.",
        ("kontrollsumme", FieldErrorCode.OutOfRange) => "Eine Summe der Mappe ist unmöglich groß. Bitte die Summen in der Mappe prüfen und die Datei neu schreiben.",
        ("kontrollsumme", FieldErrorCode.Required) => "Einer Summe der Mappe fehlt ihr Wert. Bitte die Datei neu schreiben.",
        ("kontrollsumme", _) => "Eine Summe der Mappe ist kein Betrag auf den Cent. Bitte die Datei neu schreiben.",
        ("key", FieldErrorCode.Duplicate) => "Diese Zeile kommt in der Datei zweimal vor. Bitte die Datei neu schreiben.",
        ("key", _) => "Der Zeile fehlt ihre Kennung. Bitte die Datei neu schreiben.",
        ("abschnitt", _) or ("art", _) => "Es ist nicht klar, ob das eine Einnahme oder eine Ausgabe ist. Bitte die Zeile in der Mappe prüfen.",
        ("zahlungsdatum", FieldErrorCode.OutOfRange) => "Das Datum liegt weit außerhalb des Jahres. Bitte das Datum in der Mappe prüfen.",
        ("zahlungsdatum", _) or ("belegdatum", _) => "Das Datum fehlt. Bitte das Datum in der Mappe eintragen.",
        ("partner", FieldErrorCode.TooLong) => $"Der Name ist zu lang (höchstens {fehler.Limit} Zeichen). Bitte in der Mappe kürzen.",
        ("partner", _) => "Der Name des Geschäftspartners fehlt. Bitte in der Mappe eintragen.",
        ("belegnummer", _) => "Die Belegnummer fehlt oder ist zu lang. Bitte die Datei neu schreiben.",
        ("positionen", FieldErrorCode.TooMany) => $"Zu viele Positionen (höchstens {fehler.Limit}).",
        ("positionen", _) => "Die Zeile hat keinen Betrag.",
        ("bezeichnung", _) => $"Der Text ist zu lang (höchstens {fehler.Limit} Zeichen). Bitte in der Mappe kürzen.",
        ("betrag", FieldErrorCode.OutOfRange) => "Ein Betrag ist unmöglich groß. Bitte den Betrag in der Mappe prüfen.",
        ("betrag", FieldErrorCode.NotWholeCents) => "Ein Betrag hat mehr als zwei Nachkommastellen. Bitte die Datei neu schreiben; das Werkzeug rundet auf Cent.",
        ("betrag", FieldErrorCode.AmountsDoNotAddUp) => "Netto und Umsatzsteuer ergeben nicht den Bruttobetrag. Bitte die Beträge in der Mappe prüfen.",
        ("betrag", _) => "Ein Betrag fehlt.",
        ("steuerschluessel", FieldErrorCode.NotInRegelwerk) => "Diesen Steuerschlüssel gibt es im Regelwerk des Jahres für diese Art nicht. Bitte Steuersatz und Umsatzsteuer in der Mappe prüfen.",
        ("steuerschluessel", _) => "Kein Steuersatz passt zu den Beträgen. Bitte Steuersatz und Umsatzsteuer in der Mappe prüfen.",
        ("partner:geschaeftspartnerId", FieldErrorCode.Required) => "Bitte einen Geschäftspartner wählen oder „neu anlegen“.",
        ("partner:geschaeftspartnerId", _) => "Diesen Geschäftspartner gibt es in diesem Mandanten nicht. Bitte einen aus der Liste wählen.",
        ("partner:name", FieldErrorCode.Duplicate) => "Einen Geschäftspartner mit diesem Namen gibt es schon. Bitte ihn statt „neu anlegen“ wählen.",
        ("partner:name", FieldErrorCode.TooLong) => $"Der Name ist für einen Geschäftspartner zu lang (höchstens {fehler.Limit} Zeichen). Bitte in der Mappe kürzen oder einen bestehenden Partner wählen.",
        ("partner:name", _) => "Mit diesem Namen lässt sich kein Geschäftspartner anlegen. Bitte einen bestehenden wählen oder den Namen in der Mappe richtigstellen.",
        ("partner:kategorieEinnahmeId", FieldErrorCode.Required) => "Bitte die Kategorie für die Einnahmen dieses Partners wählen.",
        ("partner:kategorieAusgabeId", FieldErrorCode.Required) => "Bitte die Kategorie für die Ausgaben dieses Partners wählen.",
        ("partner:kategorieEinnahmeId", _) => "Diese Kategorie gibt es nicht oder sie ist keine Einnahmen-Kategorie. Bitte eine aus der Liste wählen.",
        ("partner:kategorieAusgabeId", _) => "Diese Kategorie gibt es nicht oder sie ist keine Ausgaben-Kategorie. Bitte eine aus der Liste wählen.",
        ("partner:unbekannt", _) => "Diesen Namen gibt es in der Datei nicht.",
        ("anlage:technischeAnlageId", _) => "Diese Anlage gibt es in diesem Mandanten nicht. Bitte eine aus der Liste wählen oder „keine“.",
        ("anlage:unbekannt", _) => "Diese Überschrift gibt es in der Datei nicht.",
        ("ersetzen", _) => "Ersetzt werden können nur geänderte Zeilen, deren Vorschlag noch im Eingang liegt. Bitte die Datei noch einmal prüfen lassen.",
        ("erneut", _) => "Noch einmal übernommen werden können nur Zeilen, deren Vorschlag abgelehnt oder deren Buchung gelöscht wurde. Bitte die Datei noch einmal prüfen lassen.",
        _ => "Dieser Wert ist nicht möglich.",
    };

    /// <summary>"partner:anna muster.kategorieEinnahmeId" → "partner:kategorieEinnahmeId": the kind of field without the name.</summary>
    private static string Field(string feld)
    {
        foreach (var prefix in new[] { "partner:", "anlage:" })
        {
            if (feld.StartsWith(prefix, StringComparison.Ordinal))
            {
                var dot = feld.LastIndexOf('.');
                return prefix + feld[(dot + 1)..];
            }
        }

        return feld;
    }
}
