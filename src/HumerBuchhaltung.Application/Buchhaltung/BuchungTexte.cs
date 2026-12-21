using System.Globalization;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// The sentences about what can be done with a Buchung, one place for the Buchung view (<see cref="BuchungView.Sperrgrund"/>),
/// the answers of the steps and the other functions that refuse a step for the same reason (docs/AENDERN-STATT-STORNO.md).
/// </summary>
public static class BuchungTexte
{
    /// <summary>The one lock: a year the Buchung counts or would count in is closed (S1-14).</summary>
    public static string JahrAbgeschlossen(int jahr) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Das Jahr {jahr} ist abgeschlossen. Dort wird nichts mehr gebucht, geändert oder gelöscht. Korrekturen laufen als Storno oder als neue Buchung mit einem Datum im offenen Jahr.");

    /// <summary>Festgeschrieben without a closed year known (data from before the Jahresabschluss was a record of its own).</summary>
    public const string Festgeschrieben =
        "Diese Buchung ist mit der Jahreserklärung festgeschrieben und lässt sich nicht mehr ändern oder löschen. Korrekturen laufen als Storno oder als neue Buchung im offenen Jahr.";

    /// <summary>A Storno for a Buchung whose year is open: change or delete it instead.</summary>
    public const string AenderbarStattStorno =
        "Die Buchung lässt sich ändern oder löschen, solange ihr Jahr nicht abgeschlossen ist – auch wenn ihr Zeitraum schon gemeldet ist. Ein Storno braucht es dafür nicht; die gemeldeten Werte bleiben gespeichert, die Seite „UVA“ zeigt den Unterschied.";

    /// <summary>The view of a Storno.</summary>
    public const string Storno =
        "Ein Storno wird nicht geändert. Solange sein Jahr offen ist, lässt es sich löschen; dann gilt die ursprüngliche Buchung wieder.";

    /// <summary>The view of a Buchung cancelled by a Storno (from before docs/AENDERN-STATT-STORNO.md, or after its year was closed).</summary>
    public static string Storniert(DateOnly stornoAm) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Diese Buchung ist mit dem Storno vom {stornoAm:dd.MM.yyyy} aufgehoben und wird nicht mehr geändert. Solange das Jahr des Stornos offen ist, lässt sich das Storno löschen.");

    /// <summary>The view of the Buchung of an issued invoice or Stornorechnung.</summary>
    public static string AusRechnung(BuchungRechnung rechnung)
    {
        ArgumentNullException.ThrowIfNull(rechnung);
        var was = rechnung.Stornorechnung ? "Stornorechnung" : "Rechnung";
        return $"Diese Buchung gehört zur {was} {rechnung.Nummer}. Die Zahlung wird auf der Seite „Rechnungen“ bestätigt; korrigiert wird eine Rechnung dort mit einer Stornorechnung.";
    }

    /// <summary>The view of the Buchung of a yearly transfer.</summary>
    public static string AusJahresuebernahme(BuchungJahresuebernahme herkunft)
    {
        ArgumentNullException.ThrowIfNull(herkunft);
        var jahr = herkunft.Jahr.ToString(CultureInfo.InvariantCulture);
        var (woher, seite) = herkunft.Art switch
        {
            JahresuebernahmeArt.Fahrtenliste => ($"der Fahrtenliste {jahr}", "„Fahrten“"),
            _ => ($"der Berechnung „Eigenverbrauch {jahr}“", "„Eigenverbrauch“"),
        };
        return $"Diese Buchung stammt aus {woher}. Zum Korrigieren auf der Seite {seite} die Übernahme zurücknehmen, ändern und neu übernehmen – das geht, solange das Jahr nicht abgeschlossen ist, auch wenn der Zeitraum schon gemeldet ist.";
    }
}
