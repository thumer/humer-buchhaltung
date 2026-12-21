using System.Globalization;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// The sentences the Mandant sees about its mailbox: what became of an attachment, what a fetch did, what needs attention,
/// and why something was refused. Every sentence is fixed here; nothing a language model wrote is ever shown.
/// </summary>
public static class PostfachTexte
{
    public const string OhneAnhang = "Ohne Anhang.";

    public const string NeuVerbinden = "Das Postfach muss neu verbunden werden; das macht ein Administrator unter Verwaltung › Postfach.";

    public const string OrdnerNichtLesbar = "Dieser Ordner ließ sich zuletzt nicht lesen – vielleicht gibt es ihn im Postfach nicht mehr. Ein Administrator wählt ihn unter Verwaltung › Postfach neu.";

    public const string NichtErreicht = "Das Postfach hat zuletzt nicht geantwortet; beim nächsten Abholen wird es wieder versucht.";

    public const string Weitere = "Es warten noch weitere E-Mails; sie kommen beim nächsten Abholen dazu.";

    /// <summary>Nothing of a shared folder is taken without a judgement; the mails wait in the mailbox until one is possible.</summary>
    public const string NichtBeurteilt = "Aus dem gemeinsamen Ordner wird erst wieder abgeholt, wenn die Prüfung „Beleg oder nicht“ wieder möglich ist – das Sprachmodell ist nicht eingerichtet, hat nicht geantwortet oder sein Monatslimit ist erreicht. Die E-Mails bleiben bis dahin im Postfach.";

    /// <summary>At a Beleg the language model assigned to this Mandant from a shared folder.</summary>
    public const string VomModellZugeordnet = "Vom Postfach dieser Firma zugeordnet. Bitte prüfen, ob die Firma stimmt.";

    /// <summary>At a Beleg that looks like one of another Mandant the person does not work in: the other Mandant is not named.</summary>
    public const string VielleichtAndereFirma = "Gehört vielleicht nicht zu dieser Firma.";

    /// <summary>At a Beleg that looks like one of another Mandant the person works in too.</summary>
    public static string AndereFirma(string name) => $"Sieht nach einem Beleg für {name} aus.";

    /// <summary>Why an attachment of a shared folder waits for a person, one fixed sentence per kind the model took it for.</summary>
    public static string Zuordnung(PostfachBelegArt? art) => art switch
    {
        PostfachBelegArt.Rechnung => "Vermutlich eine Rechnung – die Firma ist nicht sicher.",
        PostfachBelegArt.Gutschrift => "Vermutlich eine Gutschrift – die Firma ist nicht sicher.",
        PostfachBelegArt.Kassenbon => "Vermutlich ein Kassenbon – die Firma ist nicht sicher.",
        PostfachBelegArt.Zahlungsbestaetigung => "Vermutlich eine Zahlungsbestätigung – die Firma ist nicht sicher.",
        PostfachBelegArt.Mahnung => "Vermutlich eine Mahnung – die Firma ist nicht sicher.",
        PostfachBelegArt.Lieferschein => "Vermutlich ein Lieferschein – die Firma ist nicht sicher.",
        PostfachBelegArt.Angebot => "Vermutlich ein Angebot – die Firma ist nicht sicher.",
        null => "Konnte nicht beurteilt werden – bitte ansehen, ob es ein Beleg ist und zu welcher Firma er gehört.",
        _ => "Vielleicht ein Beleg – die Firma ist nicht sicher.",
    };

    /// <summary>Attachments of a shared folder wait that this person may not decide: only someone working in all its firms may.</summary>
    public static string ZuordnenVerborgen(int anzahl) =>
        $"{Zahl(anzahl, "Anhang aus dem gemeinsamen Ordner wartet", "Anhänge aus dem gemeinsamen Ordner warten")} darauf, einer Firma zugeordnet zu werden. Das kann nur jemand, der für alle Firmen dieses Ordners zuständig ist.";

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-AT");

    /// <summary>What became of one attachment, as one sentence.</summary>
    public static string Ergebnis(PostfachAnhangErgebnis ergebnis, PostfachBelegArt? art) => ergebnis switch
    {
        PostfachAnhangErgebnis.Uebernommen => "Als Beleg übernommen.",
        PostfachAnhangErgebnis.SchonVorhanden => "Schon als Beleg vorhanden; nichts doppelt abgelegt.",
        PostfachAnhangErgebnis.KeinBeleg => KeinBeleg(art),
        PostfachAnhangErgebnis.NichtUnterstuetzt => "Nicht übernommen: weder PDF noch Bild (JPEG, PNG, WebP).",
        PostfachAnhangErgebnis.ZuGross => $"Nicht übernommen: größer als {BelegFiles.MaxBytes / (1024 * 1024)} MB.",
        PostfachAnhangErgebnis.ZuViele => "Nicht übernommen: Die E-Mail hat zu viele Anhänge. Wird er gebraucht, bitte selbst hochladen.",
        PostfachAnhangErgebnis.NichtLesbar => "Nicht übernommen: leer, beschädigt oder im Postfach nicht mehr abrufbar.",
        PostfachAnhangErgebnis.Verschoben => "In einen anderen Mandanten verschoben.",
        _ => throw new ArgumentOutOfRangeException(nameof(ergebnis), ergebnis, "Unknown outcome of an attachment."),
    };

    /// <summary>The sentence for an attachment the pre-check held back, one per kind it took it for.</summary>
    public static string KeinBeleg(PostfachBelegArt? art) => art switch
    {
        PostfachBelegArt.Agb => "Kein Beleg: Allgemeine Geschäftsbedingungen.",
        PostfachBelegArt.Werbung => "Kein Beleg: Werbung.",
        PostfachBelegArt.Angebot => "Kein Beleg: Angebot.",
        PostfachBelegArt.Lieferschein => "Kein Beleg: Lieferschein.",
        PostfachBelegArt.Mahnung => "Kein Beleg: Mahnung.",
        PostfachBelegArt.Zahlungsbestaetigung => "Kein Beleg: Zahlungsbestätigung.",
        PostfachBelegArt.Rechnung => "Laut Vorprüfung kein Beleg, obwohl es nach einer Rechnung aussieht.",
        PostfachBelegArt.Gutschrift => "Laut Vorprüfung kein Beleg, obwohl es nach einer Gutschrift aussieht.",
        PostfachBelegArt.Kassenbon => "Laut Vorprüfung kein Beleg, obwohl es nach einem Kassenbon aussieht.",
        PostfachBelegArt.Sonstiges => "Kein Beleg: ein sonstiges Schreiben.",
        _ => "Kein Beleg laut Vorprüfung.",
    };

    /// <summary>
    /// What one fetch did: „2 Belege aus 3 E-Mails übernommen.“, „Nichts Neues.“, with a further sentence when something was
    /// not taken over and when attachments of a shared folder now wait to be assigned to a firm.
    /// </summary>
    public static string Abgeholt(int nachrichten, int belege, int nichtUebernommen, int zuzuordnen = 0)
    {
        var zuordnen = zuzuordnen == 0
            ? null
            : $"{Zahl(zuzuordnen, "Anhang aus dem gemeinsamen Ordner ist", "Anhänge aus dem gemeinsamen Ordner sind")} einer Firma zuzuordnen.";
        if (nachrichten == 0)
        {
            return zuordnen ?? "Nichts Neues.";
        }

        var satz = belege == 0
            ? $"{Zahl(nachrichten, "neue E-Mail", "neue E-Mails")}, kein Beleg übernommen."
            : $"{Zahl(belege, "Beleg", "Belege")} aus {Zahl(nachrichten, "E-Mail", "E-Mails")} übernommen.";
        if (nichtUebernommen > 0)
        {
            satz = $"{satz} {Zahl(nichtUebernommen, "Anhang ist", "Anhänge sind")} unter „Aus dem Postfach“ zu klären.";
        }

        return zuordnen is null ? satz : $"{satz} {zuordnen}";
    }

    /// <summary>The monthly limit of recognitions of fetched Belege is reached; the rest waits.</summary>
    public static string Monatslimit(int limit) =>
        $"Die Belegerkennung hat diesen Monat schon {Zahl(limit, "abgeholten Beleg", "abgeholte Belege")} gelesen. Weitere liest sie ab dem nächsten Monat; einzeln geht es jederzeit beim Beleg.";

    /// <summary>The sentence for a refusal, when the service gave none of its own.</summary>
    public static string Fehler(PostfachImportFailure failure) => failure switch
    {
        PostfachImportFailure.NotFound => "Das gibt es in diesem Mandanten nicht (mehr).",
        PostfachImportFailure.KeinOrdner => "Diesem Mandanten ist weder ein eigener noch ein gemeinsamer Ordner eines Postfachs zugeordnet. Das macht ein Administrator unter Verwaltung › Postfach.",
        PostfachImportFailure.LaeuftGerade => "Gerade wird schon abgeholt. Bitte einen Moment warten und die Seite neu laden.",
        PostfachImportFailure.PostfachGestoert => NeuVerbinden,
        PostfachImportFailure.NichtErreichbar => "Das Postfach antwortet gerade nicht. Bitte später noch einmal versuchen; im Hintergrund wird regelmäßig abgeholt.",
        PostfachImportFailure.NichtMehrVorhanden => "Die E-Mail oder der Anhang ist im Postfach nicht mehr vorhanden.",
        PostfachImportFailure.NichtUebernehmbar => "Dieser Anhang lässt sich nicht übernehmen: Er ist schon ein Beleg oder keine Datei, die als Beleg passt.",
        PostfachImportFailure.KeinPostfachBeleg => "Verschoben wird nur ein Beleg, der per E-Mail gekommen ist. Andere Belege bitte im richtigen Mandanten neu hochladen.",
        PostfachImportFailure.NichtVerschiebbar => "Dieser Beleg kann den Mandanten nicht mehr verlassen.",
        PostfachImportFailure.VorschlagDerErkennung => "Aus diesem Beleg liegt ein Vorschlag der Belegerkennung im Eingang. Verschieben lehnt diesen Vorschlag mit ab.",
        PostfachImportFailure.ZielNichtGefunden => "Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet.",
        PostfachImportFailure.Conflict => "Der Beleg wurde gerade anderswo geändert. Bitte die Seite neu laden und es noch einmal versuchen.",
        PostfachImportFailure.SchonEntschieden => "Über diesen Anhang hat schon jemand entschieden. Bitte die Seite neu laden.",
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Unknown failure of the Postfachimport."),
    };

    /// <summary>Why a Beleg cannot leave the Mandant: the reason endgültiges Löschen would give, said for moving.</summary>
    public static string NichtVerschiebbar(BelegFailure grund) => grund switch
    {
        BelegFailure.BelegtBuchung => "Der Beleg belegt eine bestätigte Buchung und bleibt in diesem Mandanten. Gehört er nicht dazu, ihn zuerst von der Buchung lösen.",
        BelegFailure.BelegteGemeldeteBuchung => "Der Beleg hat eine Buchung belegt, die gemeldet ist oder war oder festgeschrieben ist. Er bleibt in diesem Mandanten aufbewahrt.",
        BelegFailure.Festgeschrieben => "Der Beleg belegt eine Buchung eines abgeschlossenen Jahres oder hat sie belegt und bleibt in diesem Mandanten aufbewahrt.",
        BelegFailure.GehoertZuVorschlag => "Der Beleg gehört zu einem Vorschlag im Eingang. Bitte den Vorschlag zuerst ablehnen; danach lässt sich der Beleg verschieben.",
        BelegFailure.VorschlagInVerwendung => "Zum Vorschlag dieses Belegs gehört schon ein Storno oder ein Wirtschaftsgut. Bitte das zuerst im Eingang lösen.",
        BelegFailure.ErkennungLaeuft => "Gerade wird ein Beleg dieses Mandanten gelesen. Bitte einen Moment warten und es dann noch einmal versuchen.",
        BelegFailure.BeimEigenverbrauch => "Der Beleg ist beim Eigenverbrauch als Nachweis einer Stromrechnung eingetragen und bleibt deshalb in diesem Mandanten.",
        BelegFailure.BeimLohnzettel => "Der Beleg ist als PDF eines Lohnzettels eingetragen und bleibt deshalb in diesem Mandanten.",
        BelegFailure.BelegEinerRechnung => "Der Beleg ist das PDF einer ausgestellten Rechnung und bleibt bei ihrer Buchung.",
        BelegFailure.Erzeugt => "Diesen Beleg hat die Anwendung selbst erzeugt; er bleibt in diesem Mandanten.",
        _ => Fehler(PostfachImportFailure.NichtVerschiebbar),
    };

    private static string Zahl(int anzahl, string einzahl, string mehrzahl) =>
        anzahl == 1 ? $"1 {einzahl}" : $"{anzahl.ToString(Deutsch)} {mehrzahl}";
}
