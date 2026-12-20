using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>The sentences the screens show about the same business case booked twice (docs/DOPPELTE.md).</summary>
public static class DoppelteTexte
{
    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    /// <summary>A reason of the rule in a few words.</summary>
    public static string Grund(GeschaeftsfallGrund grund) => grund switch
    {
        GeschaeftsfallGrund.GleicherBetrag => "gleicher Betrag auf den Cent",
        GeschaeftsfallGrund.GleicheBelegnummer => "gleiche Belegnummer",
        GeschaeftsfallGrund.BelegnummerInBankzeile => "die Belegnummer steht im Text der Bankzeile",
        GeschaeftsfallGrund.GleicherPartner => "gleicher Geschäftspartner",
        GeschaeftsfallGrund.GleichesBelegdatum => "gleiches Belegdatum",
        GeschaeftsfallGrund.NahesBelegdatum => "Belegdatum höchstens drei Tage auseinander",
        GeschaeftsfallGrund.ZahlungKurzDanach => "bezahlt kurz nach dem Belegdatum",
        GeschaeftsfallGrund.ZahlungSpaeter => "bezahlt einige Wochen nach dem Belegdatum",
        GeschaeftsfallGrund.ErgaenzenSich => "die eine hat den Beleg, die andere die Zahlung",
        _ => grund.ToString(),
    };

    public static IReadOnlyList<DoppeltGrund> Gruende(IEnumerable<GeschaeftsfallGrund> gruende) =>
        [.. gruende.Select(grund => new DoppeltGrund(grund, Grund(grund)))];

    /// <summary>
    /// The sentence that stops a second Buchung of the same business case: what exists, and the two ways on – lay the Beleg or
    /// line to it, or say it is something else.
    /// </summary>
    public static string Gestoppt(BuchungKurzform bestehend, bool gleicheNummer)
    {
        ArgumentNullException.ThrowIfNull(bestehend);
        var was = Beschreibung(bestehend);
        return gleicheNummer
            ? $"Zu diesem Partner gibt es schon eine Buchung mit der Belegnummer {bestehend.Belegnummer} vom {Datum(bestehend.Belegdatum)} ({was}). Ein Beleg, der zweimal gebucht wird, zählt doppelt. Ist es wirklich ein anderer Beleg, bitte „Trotzdem speichern“ wählen."
            : $"Diesen Geschäftsfall gibt es wahrscheinlich schon: {bestehend.PartnerName}, {bestehend.Belegnummer} vom {Datum(bestehend.Belegdatum)} über {Betrag(bestehend.Brutto)} ({was}). Zweimal gebucht zählt er doppelt. Gehört der Beleg oder die Bankzeile zu dieser Buchung, bitte dort zuordnen; ist es wirklich etwas anderes, „Trotzdem speichern“ wählen.";
    }

    /// <summary>„mit Beleg, bezahlt am 12.10.2026 über die Bank“.</summary>
    public static string Beschreibung(BuchungKurzform buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        var beleg = buchung.HatBeleg ? "mit Beleg" : "ohne Beleg";
        var zahlung = buchung.Zahlungsdatum is { } tag
            ? $"bezahlt am {Datum(tag)}{(buchung.HatBankzeile ? " laut Bankzeile" : string.Empty)}"
            : "nicht bezahlt";
        return $"{beleg}, {zahlung}";
    }

    /// <summary>Which payment the staying Buchung has afterwards, and where it then counts.</summary>
    public static string Folgen(ZahlungNachZusammenfuehren zahlung, DateOnly? zahlungsdatum, Zahlungsweg zahlungsweg, string? zeitraum, int jahr)
    {
        var wo = zeitraum is null ? string.Create(Austrian, $"im Jahr {jahr}") : $"im Zeitraum {zeitraum}";
        return (zahlung, zahlungsdatum) switch
        {
            (_, null) => "Die Buchung bleibt unbezahlt und zählt erst mit ihrer Zahlung.",
            (ZahlungNachZusammenfuehren.Uebernommen, { } tag) => $"Es zählt die Zahlung der anderen Buchung: am {Datum(tag)} ({Weg(zahlungsweg)}), {wo}.",
            (_, { } tag) => $"Es zählt die eigene Zahlung am {Datum(tag)} ({Weg(zahlungsweg)}), {wo}.",
        };
    }

    /// <summary>Why merging is not possible, and what works instead.</summary>
    public static string Ablehnung(ZusammenfuehrungHindernis grund, BuchungKurzform? betroffen = null, BuchungKurzform? andere = null, int? jahr = null) => grund switch
    {
        ZusammenfuehrungHindernis.Selbe =>
            "Eine Buchung lässt sich nicht mit sich selbst zusammenführen. Bitte die andere Buchung wählen.",
        ZusammenfuehrungHindernis.ArtVerschieden =>
            "Die eine ist eine Einnahme, die andere eine Ausgabe – das ist nicht derselbe Geschäftsfall. Ist eine davon falsch, bitte sie in der Buchungsliste richtigstellen.",
        ZusammenfuehrungHindernis.BetragVerschieden =>
            $"Die Beträge sind verschieden ({Betrag(betroffen?.Brutto)} und {Betrag(andere?.Brutto)}). Zusammengeführt wird nur, was auf den Cent gleich ist. Stimmt eine der Buchungen nicht, bitte sie zuerst richtigstellen.",
        ZusammenfuehrungHindernis.Vorschlag =>
            $"{Name(betroffen)} ist ein Vorschlag im Eingang und zählt noch nicht. Bitte ihn im Eingang ablehnen, wenn er doppelt ist.",
        ZusammenfuehrungHindernis.Storno =>
            $"{Name(betroffen)} ist storniert oder selbst ein Storno. Buchung und Storno bleiben als Paar stehen; zusammengeführt wird nur, was zählt.",
        ZusammenfuehrungHindernis.Gemeldet =>
            $"{Name(betroffen)} ist gemeldet oder liegt in einem gemeldeten Zeitraum und bleibt stehen. Ist sie doppelt, wird mit einem Storno im laufenden Zeitraum korrigiert; Beleg oder Bankzeile lassen sich der bleibenden Buchung zuordnen.",
        ZusammenfuehrungHindernis.JahrAbgeschlossen =>
            string.Create(Austrian, $"{Name(betroffen)} zählt im abgeschlossenen Jahr {jahr}. Dort wird nichts mehr geändert oder gelöscht; korrigiert wird mit einem Storno oder einer neuen Buchung im offenen Jahr."),
        ZusammenfuehrungHindernis.AusRechnung =>
            $"{Name(betroffen)} gehört zu einer ausgestellten Rechnung und bleibt mit ihr stehen. Bitte sie als bleibende Buchung wählen und die andere mit ihr zusammenführen.",
        ZusammenfuehrungHindernis.RechnungUnbezahlt =>
            $"{Name(betroffen)} gehört zu einer Rechnung; ihre Zahlung wird auf der Seite „Rechnungen“ mit „bezahlt am“ bestätigt. Bitte dort die Zahlung eintragen, danach lassen sich die beiden zusammenführen.",
        ZusammenfuehrungHindernis.AusJahresuebernahme =>
            $"{Name(betroffen)} stammt aus einer Jahresübernahme (Fahrtenliste oder Eigenverbrauch) und wird nur dort geändert oder zurückgenommen.",
        ZusammenfuehrungHindernis.Wirtschaftsgut =>
            $"Zu {Name(betroffen)} gehört ein Wirtschaftsgut im Anlagenverzeichnis. Bitte sie als bleibende Buchung wählen und die andere mit ihr zusammenführen.",
        ZusammenfuehrungHindernis.BeideBankzeilen =>
            "Beide Buchungen haben eigene Bankzeilen – das sind zwei Zahlungen. Ist eine der Zeilen falsch zugeordnet, bitte sie zuerst auf der Seite „Bank“ zurücknehmen.",
        ZusammenfuehrungHindernis.InVerwendung =>
            $"Auf {Name(betroffen)} verweist noch etwas anderes, deshalb lässt sie sich nicht löschen. Bitte die beiden einzeln in der Buchungsliste ansehen.",
        _ =>
            "Die Zahlung der anderen Buchung lässt sich so nicht übernehmen. Bitte die beiden einzeln in der Buchungsliste ansehen.",
    };

    public static string Datum(DateOnly tag) => tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Betrag(decimal? betrag) => string.Create(Austrian, $"{betrag ?? 0m:#,##0.00} €");

    private static string Name(BuchungKurzform? buchung) =>
        buchung is null ? "Eine der Buchungen" : $"Die Buchung {buchung.Belegnummer} vom {Datum(buchung.Belegdatum)}";

    private static string Weg(Zahlungsweg weg) => weg switch
    {
        Zahlungsweg.Bank => "Bank",
        Zahlungsweg.Bar => "bar",
        Zahlungsweg.PrivatAusgelegt => "privat ausgelegt",
        _ => "Entnahme",
    };
}
