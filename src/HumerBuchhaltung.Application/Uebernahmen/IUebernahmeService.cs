using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Uebernahmen;

namespace HumerBuchhaltung.Application.Uebernahmen;

/// <summary>Where a row of the file stands against what was taken over before.</summary>
public enum UebernahmeZeilenStatus
{
    /// <summary>Not taken over yet: becomes a Vorschlag.</summary>
    Neu,

    /// <summary>Taken over with the same content at the same place; nothing happens.</summary>
    SchonUebernommen,

    /// <summary>
    /// Taken over with the same content, now in another row of the workbook (a row above was deleted or inserted).
    /// The same document: nothing is booked, only the row it is known by moves with it.
    /// </summary>
    Verschoben,

    /// <summary>Taken over before, the row says something else now. Only reported; replaces an unconfirmed Vorschlag on request.</summary>
    Geaendert,

    /// <summary>Never taken over: Eigenleistung of the partners is no expense.</summary>
    NichtUebernommen,
}

/// <summary>What became of a row taken over before.</summary>
public enum UebernahmeVorschlagStand
{
    /// <summary>Still in the Eingang.</summary>
    Vorschlag,

    /// <summary>Confirmed by a person, its period not reported.</summary>
    Bestaetigt,

    /// <summary>
    /// Confirmed, and its period reported or a year it counts in closed: information – while its year is open it is still
    /// changed or deleted in the Buchungen; in a closed year it stays.
    /// </summary>
    Gemeldet,

    /// <summary>Rejected in the Eingang or deleted from the Buchungen: it counts nowhere.</summary>
    Entfernt,
}

/// <summary>One row of the file in the trial run.</summary>
/// <param name="Quelle">„Tabelle1!7“.</param>
/// <param name="Hinweise">What to look at before confirming (the file's notes of level „Prüfen“, the Storno links, a reported quarter), as sentences.</param>
/// <param name="Stand">For a row taken over before: what became of its Vorschlag.</param>
/// <param name="Ersetzbar">A changed row whose Vorschlag is still unconfirmed: it may replace it.</param>
/// <param name="Erneut">A row whose Vorschlag or Buchung was removed: on explicit wish it is handed in again.</param>
/// <param name="VorherQuelle">For a moved row: the row of the workbook it stood in before.</param>
public sealed record UebernahmeProbeZeile(
    string Key,
    string Quelle,
    UebernahmeAbschnitt Abschnitt,
    BuchungArt? Art,
    string? Partner,
    string? Bezeichnung,
    DateOnly? Zahlungsdatum,
    decimal Netto,
    decimal Umsatzsteuer,
    UebernahmeZeilenStatus Status,
    UebernahmeVorschlagStand? Stand,
    bool Ersetzbar,
    bool Erneut,
    string? VorherQuelle,
    IReadOnlyList<string> Hinweise);

/// <summary>
/// A row taken over before that the file no longer has (the file names its quarter): it was deleted or emptied in
/// the workbook. Nothing happens to it by itself; <see cref="Weg"/> says what a person does if it is not to count.
/// </summary>
public sealed record UebernahmeFehlendeZeile(
    string Key,
    int Quartal,
    string Quelle,
    string? Belegnummer,
    decimal Netto,
    decimal Umsatzsteuer,
    UebernahmeVorschlagStand Stand,
    string Weg);

/// <summary>A row of the workbook the tool could not read as a transaction: shown for information.</summary>
public sealed record UebernahmeNichtZugeordnet(string Quelle, string Grund, IReadOnlyList<string> Zellen);

/// <summary>The totals a workbook states (or, where it states none, the sum of its rows).</summary>
/// <param name="AusgabenNetto">The workbooks state no total of the expenses; this is the sum of their rows.</param>
public sealed record UebernahmeMappenSummen(decimal? EinnahmenNetto, decimal? AusgabenNetto, decimal? Vorsteuer);

/// <param name="NichtMehrInDerMappe">Rows of this quarter taken over before that the file no longer has.</param>
public sealed record UebernahmeProbeQuartal(
    int Quartal,
    string Bezeichnung,
    string? Datei,
    IReadOnlyList<UebernahmeProbeZeile> Zeilen,
    IReadOnlyList<UebernahmeNichtZugeordnet> NichtZugeordnet,
    IReadOnlyList<UebernahmeFehlendeZeile> NichtMehrInDerMappe,
    IReadOnlyList<string> Hinweise,
    UebernahmeMappenSummen Mappe);

/// <summary>An existing Geschäftspartner whose name resembles one of the file.</summary>
public sealed record UebernahmePartnerTreffer(Guid Id, string Name);

/// <summary>
/// A partner name of the file to assign once: to an existing Geschäftspartner or a new one, with a
/// Kategorie per Art it occurs with. The suggestion comes from the Stammdaten: the same name
/// (<see cref="GeschaeftspartnerId"/>), else partners with a similar name (<see cref="Aehnliche"/>, to choose from),
/// and the partner's default Kategorie and Vorlagen.
/// </summary>
public sealed record UebernahmePartnerVorschlag(
    string Name,
    string Normalisiert,
    int Einnahmen,
    int Ausgaben,
    Guid? GeschaeftspartnerId,
    Guid? KategorieEinnahmeId,
    Guid? KategorieAusgabeId,
    IReadOnlyList<UebernahmePartnerTreffer> Aehnliche);

/// <summary>A heading of an income block of the file (a site), to assign to a technische Anlage or to none.</summary>
public sealed record UebernahmeAnlageVorschlag(string Anlage, int Zeilen, Guid? TechnischeAnlageId);

/// <summary>
/// The trial run: what a hand-in would do with the file, row by row, and what has to be assigned
/// first. Nothing is stored. <see cref="Partner"/> and <see cref="Anlagen"/> name only what the rows
/// that may be handed in need. <see cref="Speichert"/> says whether a hand-in would store anything at
/// all: new, moved or chosen rows, or a file that differs from the last one taken over (its totals then count).
/// </summary>
public sealed record UebernahmeProbe(
    int Jahr,
    string DateiPruefsumme,
    IReadOnlyList<UebernahmeProbeQuartal> Quartale,
    IReadOnlyList<UebernahmePartnerVorschlag> Partner,
    IReadOnlyList<UebernahmeAnlageVorschlag> Anlagen,
    int Neu,
    int SchonUebernommen,
    int Verschoben,
    int Geaendert,
    int NichtUebernommen,
    int NichtMehrInDerMappe,
    bool Speichert);

/// <summary>A transfer file as uploaded, for the trial run.</summary>
public sealed record UebernahmePruefen(UebernahmeDatei? Datei);

/// <summary>
/// Assigning a partner name of the file: an existing Geschäftspartner, or <see cref="NeuAnlegen"/>
/// with the name as in the file; and the Kategorie for its Einnahmen and its Ausgaben.
/// </summary>
public sealed record UebernahmePartnerZuordnung(string? Normalisiert, Guid? GeschaeftspartnerId, bool NeuAnlegen, Guid? KategorieEinnahmeId, Guid? KategorieAusgabeId);

public sealed record UebernahmeAnlageZuordnung(string? Anlage, Guid? TechnischeAnlageId);

/// <summary>
/// Handing a file in: the file again, the assignments, the changed rows whose unconfirmed Vorschlag is to be
/// replaced, and the removed rows to hand in again (<see cref="UebernahmeProbeZeile.Erneut"/>).
/// </summary>
public sealed record UebernahmeEinreichen(
    UebernahmeDatei? Datei,
    IReadOnlyList<UebernahmePartnerZuordnung>? Partner,
    IReadOnlyList<UebernahmeAnlageZuordnung>? Anlagen,
    IReadOnlyList<string>? Ersetzen,
    IReadOnlyList<string>? Erneut = null);
/// <summary>What a hand-in did.</summary>
public sealed record UebernahmeErgebnis(
    Guid UebernahmeId,
    int Jahr,
    int Eingereicht,
    int Ersetzt,
    int Erneut,
    int Verschoben,
    int SchonUebernommen,
    int Geaendert,
    int NichtUebernommen,
    int NichtMehrInDerMappe,
    IReadOnlyList<string> NeuePartner);

public enum UebernahmeFailure
{
    /// <summary>The file or the assignments are wrong; see the errors.</summary>
    Invalid,

    /// <summary>The same file was taken over last already, and nothing is chosen to replace or hand in again.</summary>
    NichtsNeues,

    /// <summary>The Eingang refused the Vorschläge; see <see cref="UebernahmeResult.Vorschlaege"/>.</summary>
    Vorschlaege,

    /// <summary>Someone handed in the same rows at the same moment.</summary>
    Concurrent,

    /// <summary>The year of the file is closed (S1-14): nothing is taken over into it any more.</summary>
    JahrAbgeschlossen,
}

/// <summary>A refused Vorschlag of a hand-in, named by the row it came from.</summary>
public sealed record UebernahmeVorschlagFehler(string Ort, BuchungResult Result);

public sealed record UebernahmeProbeResult(UebernahmeProbe? Value, IReadOnlyList<UebernahmeFehler> Errors)
{
    public static UebernahmeProbeResult Ok(UebernahmeProbe value) => new(value, []);

    public static UebernahmeProbeResult Invalid(IReadOnlyList<UebernahmeFehler> errors) => new(null, errors);
}

public sealed record UebernahmeResult(
    UebernahmeErgebnis? Value,
    UebernahmeFailure? Failure,
    IReadOnlyList<UebernahmeFehler> Errors,
    IReadOnlyList<UebernahmeVorschlagFehler> Vorschlaege)
{
    public static UebernahmeResult Ok(UebernahmeErgebnis value) => new(value, null, [], []);

    public static UebernahmeResult Invalid(IReadOnlyList<UebernahmeFehler> errors) => new(null, UebernahmeFailure.Invalid, errors, []);

    public static UebernahmeResult Failed(UebernahmeFailure failure) => new(null, failure, [], []);

    public static UebernahmeResult Refused(IReadOnlyList<UebernahmeVorschlagFehler> vorschlaege) => new(null, UebernahmeFailure.Vorschlaege, [], vorschlaege);
}

/// <summary>
/// One line of the comparison of a quarter: the workbook's figure, the sum of the confirmed
/// Buchungen of the quarter, and the Kennzahl of the UVA where there is one.
/// </summary>
/// <param name="MappeQuelle">„Tabelle1!D27“, or „Summe der Zeilen“ where the workbook states no total.</param>
/// <param name="Stimmt">The workbook's figure equals the Buchungen and (where there is one) the Kennzahl.</param>
public sealed record UebernahmeVergleichsZeile(
    UebernahmeBedeutung Bedeutung,
    string Bezeichnung,
    decimal? Mappe,
    string? MappeQuelle,
    decimal Buchungen,
    string? Kennzahl,
    decimal? Uva,
    bool Stimmt,
    decimal? Differenz);

/// <summary>
/// A row that explains part of a difference: still unconfirmed, rejected or deleted, counted in another period than its
/// workbook's (by its date, or its Vorsteuer caught up later), changed when confirmed, or a Buchung of the quarter that
/// does not come from the takeover.
/// </summary>
public sealed record UebernahmeErklaerung(string Quelle, string Text, decimal Netto, decimal Umsatzsteuer);

/// <param name="Offen">Rows of this quarter's workbook whose Vorschlag is still in the Eingang: confirm them before the quarter is reported.</param>
/// <param name="OffenImGemeldeten">Always 0 now: a Vorschlag of a reported period is confirmed like any other and shows as a difference to the report (docs/AENDERN-STATT-STORNO.md). Kept so the shape stays.</param>
/// <param name="Entfernt">Rows whose Vorschlag was rejected or whose Buchung was deleted.</param>
public sealed record UebernahmeVergleichQuartal(
    int Quartal,
    string Kennung,
    string Bezeichnung,
    UvaZeitraumStatus? UvaStatus,
    int Zeilen,
    int Offen,
    int OffenImGemeldeten,
    int Bestaetigt,
    int Entfernt,
    IReadOnlyList<UebernahmeVergleichsZeile> Werte,
    IReadOnlyList<UebernahmeErklaerung> Erklaerungen)
{
    public bool Stimmt => Werte.All(wert => wert.Stimmt);
}

public sealed record UebernahmeEintrag(Guid Id, DateTimeOffset EingereichtAm, string EingereichtVon, int Eingereicht, int Ersetzt);

/// <summary>The takeovers of a year and, per quarter taken over, the comparison with the books.</summary>
public sealed record UebernahmeVergleich(int Jahr, IReadOnlyList<UebernahmeEintrag> Uebernahmen, IReadOnlyList<UebernahmeVergleichQuartal> Quartale);

/// <summary>
/// The takeover of the records kept before the application (S1-11, docs/UEBERNAHME.md) for the
/// Mandant open in the current request: a transfer file is checked (trial run, nothing stored),
/// handed in after partners, Kategorien and Anlagen are assigned (rows become Vorschläge in the
/// Eingang, all or none), and each quarter is compared with the books once the Vorschläge are
/// confirmed. Nothing counts before a person confirms it.
/// </summary>
public interface IUebernahmeService
{
    Task<UebernahmeProbeResult> PruefenAsync(UebernahmeDatei? datei, CancellationToken cancellationToken);

    Task<UebernahmeResult> EinreichenAsync(UebernahmeEinreichen eingabe, CancellationToken cancellationToken);

    /// <summary>The takeovers of the year and the comparison per quarter; null for a year outside 2000 to 2100.</summary>
    Task<UebernahmeVergleich?> VergleichAsync(int jahr, CancellationToken cancellationToken);

}
