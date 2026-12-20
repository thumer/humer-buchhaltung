using System.Globalization;

namespace HumerBuchhaltung.Application.Jahresabschluss;

/// <summary>
/// The sentences of the checklist (<see cref="Pruefpunkt"/>), in one place: what stands, and what to do. Amounts are not part
/// of a sentence; the screen shows them beside it.
/// </summary>
public static class JahresabschlussTexte
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-AT");

    public static Pruefpunkt JahrVorbei(int jahr, bool vorbei) =>
        vorbei
            ? new(PruefpunktArt.JahrVorbei, PruefpunktStand.Erledigt, "Jahr vorbei", F($"Das Jahr {jahr} ist zu Ende; abschließen geht seit 1. Jänner {jahr + 1}."))
            : new(PruefpunktArt.JahrVorbei, PruefpunktStand.Hindert, "Jahr läuft noch", F($"Abschließen geht ab 1. Jänner {jahr + 1}, wenn die Erklärungen für {jahr} abgegeben sind."));

    public static Pruefpunkt Eingang(int jahr, int anzahl) =>
        anzahl == 0
            ? new(PruefpunktArt.Eingang, PruefpunktStand.Erledigt, "Eingang", F($"Im Eingang wartet nichts, das in {jahr} zählen würde."))
            : new(
                PruefpunktArt.Eingang,
                PruefpunktStand.Hindert,
                "Vorschläge im Eingang",
                F($"{Zahl(anzahl, "Ein Vorschlag", "Vorschläge")} im Eingang {(anzahl == 1 ? "würde" : "würden")} in {jahr} zählen. Bitte bestätigen oder verwerfen."),
                anzahl);

    public static Pruefpunkt UvaNichtGemeldet(int jahr, IReadOnlyList<string> zeitraeume, string erster) =>
        new(
            PruefpunktArt.Uva,
            PruefpunktStand.Hindert,
            "UVA nicht gemeldet",
            F($"{(zeitraeume.Count == 1 ? "Der Zeitraum" : "Die Zeiträume")} {Liste(zeitraeume)} {(zeitraeume.Count == 1 ? "ist" : "sind")} noch nicht als gemeldet markiert. Zuerst die UVA melden, dann das Jahr {jahr} abschließen."),
            zeitraeume.Count,
            Zeitraum: erster);

    /// <summary>
    /// Reported periods whose books differ from the report: a note, never a hindrance (docs/AENDERN-STATT-STORNO.md). Said with
    /// the difference of Kennzahl 095 for the year (<paramref name="differenz"/>: by the books minus reported).
    /// </summary>
    public static Pruefpunkt UvaAbweichung(IReadOnlyList<string> zeitraeume, string erster, decimal differenz) =>
        new(
            PruefpunktArt.Uva,
            PruefpunktStand.Hinweis,
            "Unterschied zur Meldung",
            F($"In {Liste(zeitraeume)} weichen die Bücher von der Meldung ab{Unterschied(differenz)}. Das hindert den Abschluss nicht; die Seite „UVA“ zeigt gemeldet, laut Büchern und den Unterschied. Eine Berichtigung meldet ihn, sonst gleicht ihn die Jahreserklärung aus. Nach dem Abschluss bleiben die Buchungen so, wie sie sind."),
            zeitraeume.Count,
            differenz == 0m ? null : differenz,
            Zeitraum: erster);

    public static Pruefpunkt UvaGemeldet(int jahr) =>
        new(PruefpunktArt.Uva, PruefpunktStand.Erledigt, "UVA", F($"Alle Voranmeldungszeiträume von {jahr} sind gemeldet, und die Bücher stimmen mit den Meldungen überein."));

    private static string Unterschied(decimal differenz) => differenz switch
    {
        > 0m => F($", über das Jahr {Betrag(differenz)} mehr Zahllast (oder weniger Guthaben)"),
        < 0m => F($", über das Jahr {Betrag(-differenz)} weniger Zahllast (oder mehr Guthaben)"),
        _ => " (in einzelnen Kennzahlen; die Zahllast bleibt gleich)",
    };

    public static Pruefpunkt Belege(int jahr, int anzahl) =>
        anzahl == 0
            ? new(PruefpunktArt.Belege, PruefpunktStand.Erledigt, "Belegprüfung", F($"Aus {jahr} wartet kein Beleg auf die Prüfung."))
            : new(
                PruefpunktArt.Belege,
                PruefpunktStand.Hinweis,
                "Belege in der Belegprüfung",
                F($"{Zahl(anzahl, "Ein Beleg", "Belege")} {(anzahl == 1 ? "ist" : "sind")} bis Ende {jahr} eingegangen und noch nicht geprüft. Was zu {jahr} gehört, vor dem Abschluss buchen; danach nur noch im offenen Jahr."),
                anzahl);

    public static Pruefpunkt OhneBeleg(int jahr, int anzahl, decimal summe) =>
        anzahl == 0
            ? new(PruefpunktArt.OhneBeleg, PruefpunktStand.Erledigt, "Belege vollständig", F($"Jede Buchung von {jahr} hat ihren Beleg."))
            : new(
                PruefpunktArt.OhneBeleg,
                PruefpunktStand.Hinweis,
                "Buchungen ohne Beleg",
                F($"{Zahl(anzahl, "Eine Buchung", "Buchungen")} von {jahr} ohne Beleg. Ein Beleg lässt sich auch nach dem Abschluss noch zuordnen, dann aber nicht mehr lösen."),
                anzahl,
                summe);

    public static Pruefpunkt Unbezahlt(int jahr, int anzahl, decimal summe) =>
        anzahl == 0
            ? new(PruefpunktArt.Unbezahlt, PruefpunktStand.Erledigt, "Alles bezahlt", F($"Alle Buchungen von {jahr} sind bezahlt."))
            : new(
                PruefpunktArt.Unbezahlt,
                PruefpunktStand.Hinweis,
                "Unbezahlte Buchungen",
                F($"{Zahl(anzahl, "Eine Buchung", "Buchungen")} mit Datum in {jahr} {(anzahl == 1 ? "ist" : "sind")} nicht bezahlt. Sie zählen erst im Jahr der Zahlung und bleiben nach dem Abschluss offen."),
                anzahl,
                summe);

    public static Pruefpunkt Anlagen(int jahr, int anzahl, decimal abschreibung, int abweichungen) =>
        (anzahl, abweichungen) switch
        {
            (0, _) => new(PruefpunktArt.Anlagen, PruefpunktStand.Erledigt, "Anlagenverzeichnis", F($"Im Anlagenverzeichnis steht für {jahr} nichts.")),
            (_, > 0) => new(
                PruefpunktArt.Anlagen,
                PruefpunktStand.Hinweis,
                "Anlagen prüfen",
                F($"Bei {Zahl(abweichungen, "einem Wirtschaftsgut", "Wirtschaftsgütern")} weicht der übernommene Buchwert vom berechneten ab. Bitte vor dem Abschluss prüfen: Danach ändert sich an der Abschreibung {jahr} nichts mehr."),
                abweichungen),
            _ => new(
                PruefpunktArt.Anlagen,
                PruefpunktStand.Erledigt,
                "Anlagenverzeichnis",
                F($"{Zahl(anzahl, "Ein Wirtschaftsgut", "Wirtschaftsgüter")} mit der Abschreibung {jahr} laut Verzeichnis. Nach dem Abschluss ändert sich daran nichts mehr."),
                anzahl,
                abschreibung),
        };

    public static Pruefpunkt Eigenverbrauch(int jahr, int offen, int standorte) =>
        offen == 0
            ? new(PruefpunktArt.Eigenverbrauch, PruefpunktStand.Erledigt, "Eigenverbrauch", F($"Der Eigenverbrauch {jahr} ist in die Buchhaltung übernommen."))
            : new(
                PruefpunktArt.Eigenverbrauch,
                PruefpunktStand.Hinweis,
                "Eigenverbrauch",
                standorte == 1
                    ? F($"Der Eigenverbrauch {jahr} ist noch nicht in die Buchhaltung übernommen. Nach dem Abschluss geht das für {jahr} nicht mehr.")
                    : F($"Der Eigenverbrauch {jahr} ist für {offen} von {standorte} Standorten noch nicht übernommen. Nach dem Abschluss geht das für {jahr} nicht mehr."),
                offen);

    public static Pruefpunkt Fahrten(int jahr, int fahrten, bool uebernommen) =>
        (fahrten, uebernommen) switch
        {
            (_, true) => new(PruefpunktArt.Fahrten, PruefpunktStand.Erledigt, "Fahrtenliste", F($"Die Fahrtenliste {jahr} ist in die Buchhaltung übernommen."), fahrten),
            (0, false) => new(PruefpunktArt.Fahrten, PruefpunktStand.Erledigt, "Fahrtenliste", F($"Für {jahr} sind keine Fahrten eingetragen.")),
            _ => new(
                PruefpunktArt.Fahrten,
                PruefpunktStand.Hinweis,
                "Fahrtenliste",
                F($"{Zahl(fahrten, "Eine Fahrt", "Fahrten")} von {jahr} {(fahrten == 1 ? "ist" : "sind")} noch nicht in die Buchhaltung übernommen. Nach dem Abschluss geht das nicht mehr."),
                fahrten),
        };

    public static Pruefpunkt VorjahrOffen(int vorjahr) =>
        new(PruefpunktArt.Vorjahr, PruefpunktStand.Hinweis, "Vorjahr offen", F($"Das Jahr {vorjahr} hat Buchungen und ist nicht abgeschlossen. Üblich ist, die Jahre der Reihe nach abzuschließen."));

    public static Pruefpunkt Pruefung(int jahr, int fehler, int ansehen) =>
        fehler + ansehen == 0
            ? new(PruefpunktArt.Pruefung, PruefpunktStand.Erledigt, "Prüfung", F($"Die Prüfung findet in {jahr} keinen offenen Fehler und nichts, was angesehen werden sollte."))
            : new(
                PruefpunktArt.Pruefung,
                PruefpunktStand.Hinweis,
                "Prüfung",
                F($"Die Prüfung findet in {jahr} {Zahl(fehler, "einen Fehler", "Fehler")} und {Zahl(ansehen, "einen Punkt", "Punkte")} zum Ansehen. Vor dem Abschluss berichtigen oder bewusst so entscheiden; danach lässt sich im Jahr nichts mehr ändern."),
                fehler + ansehen);

    public static Pruefpunkt Bank(int jahr, int offen) =>
        offen == 0
            ? new(PruefpunktArt.Bank, PruefpunktStand.Erledigt, "Bank", F($"Jede Bankzeile von {jahr} ist geklärt."))
            : new(
                PruefpunktArt.Bank,
                PruefpunktStand.Hinweis,
                "Bankzeilen zu klären",
                F($"{Zahl(offen, "Eine Bankzeile", "Bankzeilen")} von {jahr} {(offen == 1 ? "ist" : "sind")} noch keiner Buchung zugeordnet. Was zu {jahr} gehört, vor dem Abschluss buchen; danach nur noch im offenen Jahr."),
                offen);

    public static Pruefpunkt Jahresmappe(int jahr) =>
        new(PruefpunktArt.Jahresmappe, PruefpunktStand.Hinweis, "Jahresmappe herunterladen", F($"Vor dem Abschluss die Jahresmappe {jahr} herunterladen und mit den Erklärungen ablegen: Sie hält fest, wie das Jahr abgeschlossen wurde."));

    /// <summary>„Eine Buchung“ for one (the phrase given), „3 Buchungen“ for more.</summary>
    private static string Zahl(int anzahl, string eine, string mehrere) =>
        anzahl == 1 ? eine : string.Create(Deutsch, $"{anzahl} {mehrere}");

    private static string Liste(IReadOnlyList<string> teile) =>
        teile.Count <= 1 ? string.Join(string.Empty, teile) : $"{string.Join(", ", teile.Take(teile.Count - 1))} und {teile[^1]}";

    private static string Betrag(decimal betrag) => string.Create(Deutsch, $"{betrag:#,##0.00} €");

    private static string F(FormattableString text) => text.ToString(Deutsch);
}
