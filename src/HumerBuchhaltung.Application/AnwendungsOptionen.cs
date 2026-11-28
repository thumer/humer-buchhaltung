namespace HumerBuchhaltung.Application;

/// <summary>Betriebsart der Anwendung.</summary>
public enum Betriebsmodus
{
    /// <summary>Echter Betrieb mit Datenbank, Anmeldung und Außendiensten.</summary>
    Normal = 0,

    /// <summary>
    /// Vorführung und Browser-Tests: fiktive Mandanten, automatische Anmeldung,
    /// keine Außendienste (E-Mail, KI, Postfach). Niemals mit echten Daten verwenden.
    /// </summary>
    Demo = 1,
}

public sealed class AnwendungsOptionen
{
    public const string Abschnitt = "Anwendung";

    public Betriebsmodus Modus { get; set; } = Betriebsmodus.Normal;
}
