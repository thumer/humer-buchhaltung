using System.Globalization;
using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Bank;

/// <summary>
/// The answers of the bank pages in German. A file that is not read lists its reasons under <c>datei</c>, each with the line
/// or page – never with the content of the line. Refusals of the books keep their own sentences.
/// </summary>
internal static class BankAnswers
{
    public const string DateiFeld = "datei";

    public static Results<Ok<T>, ValidationProblem, ProblemHttpResult> From<T>(BankResult<T> result)
        where T : class
    {
        if (result.Value is { } value)
        {
            return TypedResults.Ok(value);
        }

        return result.Failure switch
        {
            BankFailure.Invalid or BankFailure.Betrag => InvalidInput.Fields(
                result.Errors.GroupBy(error => error.Field).ToDictionary(group => group.Key, group => group.Select(For).Distinct().ToArray())),
            BankFailure.Unlesbar => InvalidInput.WithTitle("Die Datei wurde nicht gelesen.", DateiFeld, [.. result.Lesefehler.Select(Lesefehler)]),
            BankFailure.NotFound => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Nicht gefunden",
                detail: "Dieses Konto, diese Bankzeile oder diese Regel gibt es in diesem Mandanten nicht (mehr)."),
            BankFailure.ZuGross => TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Datei zu groß",
                detail: "Ein Kontoauszug hat hier höchstens 5 MB. Bitte in Mein ELBA einen kürzeren Zeitraum exportieren."),
            BankFailure.AnderesKonto => Conflict(
                "Anderes Konto",
                $"Diese Datei gehört zum Konto mit der IBAN-Endung {result.DateiIbanEnde}, nicht zum gewählten Konto. Bitte oben das passende Konto wählen; importiert wurde nichts."),
            BankFailure.AndereDatei => Conflict(
                "Andere Datei",
                "Das ist nicht mehr die Datei der Vorschau. Bitte die Vorschau noch einmal ansehen; importiert wird genau, was sie zeigt."),
            BankFailure.NichtsNeues => Conflict(
                "Nichts Neues",
                "Alle Zeilen dieser Datei sind schon importiert. Es wurde nichts verdoppelt."),
            BankFailure.NurFraglich => Conflict(
                "Nur fragliche Zeilen",
                "Neu wären nur Zeilen, die vielleicht schon vorhanden sind, und keine davon ist zum Übernehmen angekreuzt. Importiert wurde nichts; wer sicher ist, dass es andere Bewegungen sind, kreuzt sie in der Vorschau an."),
            BankFailure.Stale => Conflict(
                "Inzwischen geändert",
                "Die Zeile oder das Konto wurde inzwischen an anderer Stelle geändert, oder es wurde gleichzeitig importiert. Bitte die Seite neu laden und noch einmal versuchen."),
            BankFailure.FalscherStand => Conflict(
                "Nicht möglich",
                "Diese Zeile ist schon geklärt, oder das Zurücknehmen geht nicht: Eine spätere Teilzahlung hat die Buchung vervollständigt (dann jene zuerst zurücknehmen). Bitte die Seite neu laden."),
            BankFailure.Uneinheitlich => Conflict(
                "Teilzahlungen in verschiedenen Zeiträumen",
                "Die Teilzahlungen dieser Buchung fallen in verschiedene Voranmeldungszeiträume oder Jahre. Ein einziger Zahlungstag würde einen Teil im falschen Zeitraum zählen. Bitte die Buchung in eine Buchung je Zahlung aufteilen und die Zeilen dann einzeln zuordnen."),
            BankFailure.Gemeldet => Conflict(
                "Festgeschrieben",
                "An dieser Zeile hängt eine Zahlung, die mit ihrem abgeschlossenen Jahr festgeschrieben ist. Sie bleibt stehen; korrigiert wird mit einem Storno oder einer neuen Buchung im offenen Jahr."),
            BankFailure.Bestaetigt => Conflict(
                "Schon gebucht",
                "Der Vorschlag aus dieser Zeile ist im Eingang bestätigt worden, und die Buchung liegt in einem abgeschlossenen Jahr. Die Zeile bleibt zugeordnet; korrigiert wird mit einem Storno oder einer neuen Buchung im offenen Jahr."),
            BankFailure.KontoInaktiv => Conflict(
                "Konto nicht aktiv",
                "Dieses Konto ist in den Stammdaten nicht aktiv. Bitte es dort aktivieren, um Auszüge zu importieren."),
            BankFailure.Rechnung => Conflict("Rechnung", Rechnung(result.Rechnung)),
            BankFailure.Buchung => Buchung(result),
            _ => throw UnexpectedOutcome.Of(result.Failure),
        };
    }

    /// <summary>A reason a file was not read, with where, in a sentence that says what to do.</summary>
    public static string Lesefehler(BankauszugFehler fehler)
    {
        ArgumentNullException.ThrowIfNull(fehler);
        var zeile = fehler.Zeile?.ToString(CultureInfo.InvariantCulture) ?? "?";
        var seite = fehler.Seite?.ToString(CultureInfo.InvariantCulture) ?? "?";
        const string CsvStatt = "Bitte in Mein ELBA die Umsätze als CSV exportieren.";
        return fehler.Grund switch
        {
            LesefehlerGrund.Leer => "Die Datei ist leer oder enthält keine Buchungszeile.",
            LesefehlerGrund.KeinText => $"Das ist weder eine CSV-Datei noch ein PDF von Mein ELBA. {CsvStatt}",
            LesefehlerGrund.Spaltenzahl => $"Zeile {zeile}: Erwartet wurden sechs durch Strichpunkt getrennte Spalten (Buchungsdatum; Text; Valuta; Betrag; Währung; Zeitstempel), gefunden {fehler.Gefunden?.ToString(CultureInfo.InvariantCulture) ?? "?"}.",
            LesefehlerGrund.OffenesAnfuehrungszeichen => $"Zeile {zeile}: Ein Anführungszeichen wird geöffnet, aber nicht wieder geschlossen.",
            LesefehlerGrund.Buchungsdatum => $"Zeile {zeile}: Das Buchungsdatum steht nicht in der Form TT.MM.JJJJ.",
            LesefehlerGrund.Valuta => $"Zeile {zeile}: Das Valutadatum steht nicht in der Form TT.MM.JJJJ.",
            LesefehlerGrund.Betrag => $"Zeile {zeile}: Der Betrag steht nicht in der Form -1234,56 (Komma, zwei Nachkommastellen).",
            LesefehlerGrund.Waehrung => $"Zeile {zeile}: Die Währung ist nicht EUR. Gelesen werden nur Euro-Konten.",
            LesefehlerGrund.Zeitstempel => $"Zeile {zeile}: Der Zeitstempel der Bank steht nicht in der Form TT.MM.JJJJ hh:mm:ss:mmm.",
            LesefehlerGrund.TextZuLang => fehler.Zeile is not null
                ? $"Zeile {zeile}: Der Buchungstext ist länger als {Buchungstext.MaxLength.ToString(CultureInfo.InvariantCulture)} Zeichen."
                : $"Seite {seite}: Ein Buchungstext ist länger als {Buchungstext.MaxLength.ToString(CultureInfo.InvariantCulture)} Zeichen.",
            LesefehlerGrund.ZuVieleZeilen => $"Die Datei hat {fehler.Gefunden?.ToString(CultureInfo.InvariantCulture) ?? "zu viele"} Zeilen; mehr als {Bankauszug.MaxZeilen.ToString(CultureInfo.InvariantCulture)} werden nicht auf einmal gelesen. Bitte einen kürzeren Zeitraum exportieren.",
            LesefehlerGrund.KeineTextschicht => $"Dieses PDF hat keine lesbare Textschicht (etwa ein Scan). Ohne zu raten lässt es sich nicht lesen. {CsvStatt}",
            LesefehlerGrund.PdfAufbau => $"Seite {seite} des PDF hat nicht den Aufbau der Umsatzliste von Mein ELBA (Spalten Datum, Buchungstext, Valuta, Betrag). {CsvStatt}",
            LesefehlerGrund.PdfZeile => $"Seite {seite}, Zeile {zeile} des PDF passt weder zu einer neuen Buchung noch zum Text der vorigen; verlässlich lesbar ist das nicht. {CsvStatt}",
            LesefehlerGrund.PdfZuGross => $"Dieses PDF ist für eine Umsatzliste viel zu umfangreich (Seiten, Wörter oder Lesezeit). {CsvStatt}",
            LesefehlerGrund.PdfSummen => $"Die Summen und Kontostände im PDF stimmen nicht mit den gelesenen Zeilen überein; verlässlich lesbar ist das nicht. {CsvStatt}",
            _ => CsvStatt,
        };
    }

    /// <summary>The sentence for a field, where the general one of the master data would not say enough.</summary>
    private static string For(FieldError error) => (error.Field, error.Code) switch
    {
        ("pruefsumme", FieldErrorCode.Required) => "Bitte zuerst die Vorschau ansehen; importiert wird genau die Datei der Vorschau.",
        ("fraglichUebernehmen", _) => "Eine der gewählten fraglichen Zeilen gibt es in dieser Datei nicht (mehr) als fraglich. Bitte die Vorschau neu laden.",
        ("zuordnungen", FieldErrorCode.Duplicate) => "Jede Bankzeile nur einmal nennen.",
        ("zuordnungen", _) => "Bitte eine bis 500 Bankzeilen auf einmal zuordnen.",
        ("posten", FieldErrorCode.Required) => "Bitte eine Buchung wählen, der die Zeile zugeordnet wird.",
        ("posten", FieldErrorCode.Duplicate) => "Bitte jede Buchung nur einmal wählen.",
        ("posten", FieldErrorCode.AmountsDoNotAddUp) => "Die Beträge der gewählten Buchungen ergeben zusammen nicht den Betrag der Bankzeile.",
        ("posten", FieldErrorCode.OutOfRange) => "Mit dieser Zeile wäre die Buchung überzahlt.",
        (var feld, FieldErrorCode.UnknownReference) when feld.EndsWith(".buchungId", StringComparison.Ordinal) =>
            "Diese Buchung kann die Zeile nicht nehmen: Sie ist nicht bestätigt, bar oder privat bezahlt, storniert oder schon ganz zugeordnet.",
        (var feld, FieldErrorCode.OutOfRange) when feld.EndsWith(".betrag", StringComparison.Ordinal) =>
            "Der Betrag passt nicht: höchstens der noch unbezahlte Betrag der Buchung, in ihrer Richtung (bei einer einzigen Buchung mit dem Vorzeichen der Bankzeile).",
        ("geschaeftspartnerId", FieldErrorCode.Required) => "Bitte den Geschäftspartner wählen; erkannt wurde keiner.",
        ("kategorieId", FieldErrorCode.Required) => "Bitte eine Kategorie wählen; weder eine gelernte Regel noch eine Vorlage noch der Geschäftspartner nennt eine passende.",
        ("steuerschluessel", FieldErrorCode.Required) => "Bitte einen Steuerschlüssel wählen.",
        ("steuerschluessel", FieldErrorCode.NoRegelwerk) => "Für das Jahr der Bankzeile gibt es noch kein Regelwerk.",
        ("positionen", FieldErrorCode.Inconsistent) => "Der Bruttobetrag der Buchung muss dem Betrag der Bankzeile entsprechen.",
        ("merken", _) => "Diese Zeile nennt weder IBAN noch Namen noch Referenz; daraus lässt sich keine Regel lernen.",
        ("grund", _) => "Bitte einen Grund wählen: Privat, Umbuchung oder Sonstiges.",
        ("gegenzeileId", _) => "Das ist keine Gegenbuchung: Sie braucht denselben Betrag mit umgekehrtem Vorzeichen auf demselben Konto.",
        ("buchung", FieldErrorCode.Required) => "Bitte die Buchung angeben.",
        _ => FieldErrorMessages.For(error),
    };

    private static string Rechnung(string? failure) => failure switch
    {
        "Stale" => "Die Rechnung wurde inzwischen geändert. Bitte die Seite neu laden.",
        "FalscherStatus" => "Die Rechnung ist nicht (mehr) offen; ihre Zahlung wird auf der Seite der Rechnung bestätigt oder zurückgenommen.",
        "NotFound" => "Diese Rechnung gibt es nicht (mehr).",
        _ => "Die Rechnung hat die Zahlung nicht angenommen. Bitte auf der Seite der Rechnung nachsehen.",
    };

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> Buchung<T>(BankResult<T> result)
        where T : class
    {
        var refusal = BuchungAnswers.Describe(
            result.Buchung!,
            new RefusalTexts("Die Zahlung dieser Buchung lässt sich hier nicht setzen. Bitte die Buchung in der Buchungsliste ansehen."));
        return refusal.IsValidation ? refusal.AsValidationProblem() : refusal.AsProblem();
    }

    private static ProblemHttpResult Conflict(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
