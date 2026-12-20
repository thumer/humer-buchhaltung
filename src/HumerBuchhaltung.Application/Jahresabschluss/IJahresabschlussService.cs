using HumerBuchhaltung.Application.Uva;

namespace HumerBuchhaltung.Application.Jahresabschluss;

/// <summary>
/// What a point of the checklist is about. The screen leads from each to the page where it is done: the Eingang, the UVA,
/// the Belegprüfung, the Buchungsliste (without Beleg, unpaid), the Anlagen, the Eigenverbrauch, the Fahrten, the Export,
/// the closing of the year before.
/// </summary>
public enum PruefpunktArt
{
    /// <summary>The year is over: closing is possible from 1 January of the next year.</summary>
    JahrVorbei,

    /// <summary>Vorschläge in the Eingang that would count in the year once confirmed.</summary>
    Eingang,

    /// <summary>The Voranmeldungszeiträume of the year: reported, and nothing changed since (no Berichtigung pending).</summary>
    Uva,

    /// <summary>Belege waiting for the Belegprüfung that came in up to the end of the year.</summary>
    Belege,

    /// <summary>Buchungen of the year without their Beleg (as the Buchungsliste shows them).</summary>
    OhneBeleg,

    /// <summary>Buchungen dated in the year and not paid: they count in the year of their payment and stay open.</summary>
    Unbezahlt,

    /// <summary>The asset register and the depreciation of the year.</summary>
    Anlagen,

    /// <summary>The Eigenverbrauch of the year per Standort, taken over into the books.</summary>
    Eigenverbrauch,

    /// <summary>The Fahrtenliste of the year, taken over into the books.</summary>
    Fahrten,

    /// <summary>The year before, when it has Buchungen and is not closed.</summary>
    Vorjahr,

    /// <summary>The Jahresmappe (Export) as the record of what was declared: a recommendation, not checked.</summary>
    Jahresmappe,

    /// <summary>The Prüflauf of the year: errors and hints to look at that are still open. A hint – the person decides.</summary>
    Pruefung,

    /// <summary>Imported bank lines dated in the year that nobody has cleared yet; only for a Mandant that imports statements.</summary>
    Bank,
}

/// <summary>
/// Erledigt: nothing to do. Hinweis: worth a look, closing is possible anyway. Hindert: closing is refused until it is done.
/// </summary>
public enum PruefpunktStand
{
    Erledigt,
    Hinweis,
    Hindert,
}

/// <summary>
/// One point of the checklist of a year, calculated by the server: what it is about, where it stands, a title and a sentence
/// that says what to do. <see cref="Anzahl"/> and <see cref="Betrag"/> where it counts something; <see cref="Zeitraum"/>
/// names the first UVA period concerned („2026-Q4“), so that the link opens it.
/// </summary>
public sealed record Pruefpunkt(
    PruefpunktArt Art,
    PruefpunktStand Stand,
    string Titel,
    string Text,
    int? Anzahl = null,
    decimal? Betrag = null,
    string? Zeitraum = null);

/// <summary>A closed year: when, by whom, the note and how many Buchungen were festgeschrieben with it.</summary>
public sealed record JahresabschlussView(DateTimeOffset AbgeschlossenAm, string? AbgeschlossenVon, string? Notiz, int Festgeschrieben);

/// <summary>
/// Where a year of the open Mandant stands. <see cref="Gewinnermittlung"/>: the Mandant determines a profit in the year (the
/// same rule as the menu: a Steuerprofil of the year with Gewinnermittlung; without any Steuerprofil every Mandant but a
/// Privatperson) – only then is there anything to close. <see cref="Abschluss"/> is set once the year is closed; then the
/// checklist is empty. Otherwise <see cref="Punkte"/> is the checklist, <see cref="Abschliessbar"/> says that no point
/// hinders, <see cref="Festzuschreiben"/> how many Buchungen closing now would festschreiben and <see cref="BleibenOffen"/>
/// how many unpaid ones of the year stay open. <see cref="Stand"/> identifies exactly this state: closing sends it back and is
/// refused when anything changed since it was read. <see cref="Heute"/> is today in Austria.
/// <see cref="UvaDifferenzen"/>: while the year is open, each reported period of it whose books differ from what was reported
/// (docs/JAHRESABSCHLUSS.md) – a note, never a hindrance; <see cref="UvaVergleich"/> the reported periods of the year added
/// up, as reported against the books (null while none is reported or the Mandant has no UVA in the year).
/// </summary>
public sealed record JahresabschlussStand(
    int Jahr,
    DateOnly Heute,
    bool Gewinnermittlung,
    DateOnly FruehestensAm,
    DateOnly AufbewahrenBis,
    JahresabschlussView? Abschluss,
    bool Abschliessbar,
    int Festzuschreiben,
    int BleibenOffen,
    IReadOnlyList<Pruefpunkt> Punkte,
    string Stand)
{
    public IReadOnlyList<JahresabschlussUvaDifferenz> UvaDifferenzen { get; init; } = [];

    public UvaVergleichView? UvaVergleich { get; init; }
}

/// <summary>
/// A reported period of the year whose books differ from its latest report: Kennzahl 095 as reported and by the books, each
/// signed (positive Zahllast, negative Guthaben), and the difference (by the books minus reported). <see cref="Differenz"/>
/// is zero when only Kennzahlen moved and 095 stays the same.
/// </summary>
public sealed record JahresabschlussUvaDifferenz(string Kennung, string Bezeichnung, decimal Gemeldet, decimal LautBuechern, decimal Differenz);

/// <summary>
/// Closing a year: <see cref="Bestaetigt"/> must be true (the person read that it cannot be taken back), <see cref="Stand"/>
/// is the <see cref="JahresabschlussStand.Stand"/> the person saw. <see cref="Notiz"/> is optional.
/// </summary>
public sealed record JahresabschlussEingabe(bool? Bestaetigt, string? Stand, string? Notiz);

public enum JahresabschlussFailure
{
    /// <summary>The input has errors; see <see cref="JahresabschlussResult.Errors"/>.</summary>
    Invalid,

    /// <summary>The Mandant determines no profit in the year: there is nothing to close.</summary>
    KeineGewinnermittlung,

    /// <summary>The year is closed already.</summary>
    Abgeschlossen,

    /// <summary>A point of the checklist hinders; see <see cref="JahresabschlussResult.Hindernisse"/>.</summary>
    Hindert,

    /// <summary>Something changed since the state was read; read it again and look once more.</summary>
    Stale,
}

public sealed record JahresabschlussResult(
    JahresabschlussStand? Value,
    JahresabschlussFailure? Failure,
    IReadOnlyList<Domain.Stammdaten.FieldError> Errors,
    IReadOnlyList<Pruefpunkt> Hindernisse)
{
    public static JahresabschlussResult Ok(JahresabschlussStand value) => new(value, null, [], []);

    public static JahresabschlussResult Failed(JahresabschlussFailure failure) => new(null, failure, [], []);

    public static JahresabschlussResult Invalid(IReadOnlyList<Domain.Stammdaten.FieldError> errors) => new(null, JahresabschlussFailure.Invalid, errors, []);

    public static JahresabschlussResult Hindert(IReadOnlyList<Pruefpunkt> hindernisse) => new(null, JahresabschlussFailure.Hindert, [], hindernisse);
}

/// <summary>
/// Closing a Veranlagungsjahr of the Mandant open in the current request (S1-14, J-03, J-04), and the one answer to „is this
/// year closed?“ that every part of the books asks. Closing festschreibt the Buchungen of the year and records the closing
/// in the same transaction; it is never taken back.
/// </summary>
public interface IJahresabschlussService
{
    /// <summary>The state of the year with its checklist; null for a year outside 2000 to 2100.</summary>
    Task<JahresabschlussStand?> GetAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>Closes the year, when nothing hinders and the state is the one the person saw.</summary>
    Task<JahresabschlussResult> AbschliessenAsync(int jahr, JahresabschlussEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Whether the year is closed for the open Mandant.</summary>
    Task<bool> IstAbgeschlossenAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>
    /// The year before today's that could be closed now (nothing hinders, it has Buchungen, it is not closed), for a quiet
    /// hint on the start page; null otherwise.
    /// </summary>
    Task<int?> AbschliessbaresVorjahrAsync(CancellationToken cancellationToken);
}
