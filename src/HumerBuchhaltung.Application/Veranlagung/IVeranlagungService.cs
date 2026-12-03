using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Application.Veranlagung;

/// <summary>What a step of a Herleitung or a hint points to: a Buchung or a Wirtschaftsgut (work equipment).</summary>
public enum VeranlagungQuelle
{
    Buchung,
    Wirtschaftsgut,
}

/// <summary>A Buchung or Wirtschaftsgut a figure comes from, with a short label (never a personal detail).</summary>
public sealed record VeranlagungVerweis(VeranlagungQuelle Art, Guid Id, string Bezeichnung);

/// <summary>
/// One step of a Herleitung as the Fachkern calculated it (<see cref="VeranlagungSchritt"/>). <see cref="Datum"/> and
/// <see cref="MitBeleg"/> are those of the source (the day of payment of a Buchung, the Inbetriebnahme of work equipment), for
/// the list of Belege.
/// </summary>
public sealed record VeranlagungSchrittView(
    VeranlagungSchrittArt Art,
    decimal Betrag,
    decimal? Ausgangsbetrag,
    decimal? PrivatanteilProzent,
    decimal Rundung,
    int? Tage,
    ArbeitsmittelAbschreibung? Abschreibung,
    VeranlagungVerweis? Referenz,
    DateOnly? Datum,
    bool? MitBeleg);

/// <summary>One line of the form with its figures and how they came about.</summary>
/// <param name="Code">The stable code of the line.</param>
/// <param name="Kennzahl">The Kennzahl of the form of the year, null when the line has none.</param>
public sealed record VeranlagungZeileView(
    VeranlagungZeile Code,
    string? Kennzahl,
    string Name,
    VeranlagungGruppe Gruppe,
    VeranlagungErfassung Erfassung,
    decimal Summe,
    decimal Anzusetzen,
    decimal Einzutragen,
    IReadOnlyList<VeranlagungSchrittView> Herleitung);

/// <summary>A hint with the German sentence that says what to do.</summary>
public sealed record VeranlagungHinweisView(
    VeranlagungHinweisCode Code,
    PruefSchwere Schwere,
    string Text,
    VeranlagungZeile? Zeile,
    VeranlagungVerweis? Verweis,
    decimal? Betrag);

/// <summary>A case of a Pflichtveranlagung with its Fundstelle of the year and a German sentence.</summary>
public sealed record PflichtgrundView(PflichtveranlagungGrund Grund, string Fundstelle, bool ErklaerungspflichtUeberGrenze, string Text);

/// <summary>Whether the Veranlagung is compulsory, the deadlines, the one to watch (<see cref="Frist"/>) and a sentence about it.</summary>
public sealed record PflichtveranlagungView(
    bool Pflicht,
    IReadOnlyList<PflichtgrundView> Gruende,
    decimal Erklaerungsgrenze,
    DateOnly AbgabePapier,
    DateOnly AbgabeElektronisch,
    DateOnly AntragBis,
    DateOnly Frist,
    string Text);

/// <summary>Where the carry-forward of furniture into the year comes from.</summary>
public enum MobiliarVortragQuelle
{
    /// <summary>Entered in the settings of the year.</summary>
    Eingegeben,

    /// <summary>The carry-forward into the next year of the year before (from its valid Einreichung, else calculated now).</summary>
    AusVorjahr,

    /// <summary>None: no start value and no year before with rules and data.</summary>
    Keiner,
}

/// <summary>
/// Furniture of the year (<see cref="MobiliarErgebnis"/>) and where its carry-forward comes from: <see cref="VortragAusEinreichung"/>
/// when it was taken from the valid Einreichung of <see cref="VortragAusJahr"/>.
/// </summary>
public sealed record MobiliarView(
    decimal AufwandDesJahres,
    decimal VortragAusVorjahren,
    bool Voraussetzung,
    decimal VortragVerwendet,
    decimal AufwandVerwendet,
    decimal Anzusetzen,
    decimal VortragInsFolgejahr,
    MobiliarVortragQuelle VortragQuelle,
    int? VortragAusJahr,
    bool VortragAusEinreichung);

/// <summary>The settings of a year; <see cref="Version"/> 0 while nothing is stored (the defaults apply).</summary>
public sealed record VeranlagungEinstellungen(int Jahr, decimal? MobiliarVortragStart, bool TelearbeitVereinbart, string? Notiz, int Version);

/// <summary>The settings of a year as a person changes them; <see cref="Version"/> is the version read (0 for none stored yet).</summary>
public sealed record VeranlagungEinstellungenEingabe(decimal? MobiliarVortragStart, bool? TelearbeitVereinbart, string? Notiz, int? Version);

/// <summary>One line of an Einreichung as it was submitted.</summary>
public sealed record VeranlagungEinreichungZeileView(VeranlagungZeile Code, string? Kennzahl, string Name, decimal Einzutragen, decimal Anzusetzen);

/// <summary>What has changed since the Einreichung.</summary>
public enum VeranlagungAbweichungArt
{
    /// <summary>What is to be entered in a line (<see cref="VeranlagungAbweichung.Zeile"/>).</summary>
    Zeile,
    LohnzettelAnzahl,
    SteuerpflichtigeBezuege,
    AnrechenbareLohnsteuer,
    MobiliarVortrag,
}

/// <summary>A figure that differs between the valid Einreichung and today's calculation.</summary>
public sealed record VeranlagungAbweichung(
    VeranlagungAbweichungArt Art,
    VeranlagungZeile? Zeile,
    string? Kennzahl,
    string Bezeichnung,
    decimal Eingereicht,
    decimal Jetzt);

/// <summary>
/// An Einreichung: the figures as submitted, who marked it when, and whether it was taken back. <see cref="Gueltig"/> for the
/// one that counts now.
/// </summary>
public sealed record VeranlagungEinreichungView(
    Guid Id,
    int Jahr,
    DateOnly EingereichtAm,
    string EingetragenVon,
    DateTimeOffset EingetragenAm,
    IReadOnlyList<VeranlagungEinreichungZeileView> Zeilen,
    int LohnzettelAnzahl,
    decimal SteuerpflichtigeBezuege,
    decimal AnrechenbareLohnsteuer,
    decimal MobiliarVortragInsFolgejahr,
    Guid? BerichtigtEinreichungId,
    DateTimeOffset? ZurueckgenommenAm,
    string? ZurueckgenommenVon,
    string? ZuruecknahmeGrund,
    bool Gueltig);

/// <summary>The valid Einreichung of the year and what differs from it today; <see cref="Abweichungen"/> empty when nothing does.</summary>
public sealed record VeranlagungEingereicht(VeranlagungEinreichungView Einreichung, IReadOnlyList<VeranlagungAbweichung> Abweichungen);

/// <summary>What is to be entered in a line this year and the year before.</summary>
public sealed record VeranlagungVergleichZeile(VeranlagungZeile Code, string? Kennzahl, string Name, decimal Vorjahr, decimal Jahr);

/// <summary>The comparison with the year before, when it can be calculated (rules and data).</summary>
public sealed record VeranlagungVorjahr(int Jahr, IReadOnlyList<VeranlagungVergleichZeile> Zeilen);

/// <summary>Buchungen of the year whose Kategorie has no line of the Veranlagung: they do not count.</summary>
public sealed record VeranlagungOhneZeile(int Anzahl, decimal Summe);

/// <summary>
/// Confirmed Buchungen dated in the year without a day of payment that have a Position in a line: they count nowhere until
/// paid (§ 19 EStG). <see cref="Summe"/> is the gross amount of those Positionen, signed as they would count (an expense
/// positive, a refund negative). A purchase of work equipment is not among them.
/// </summary>
public sealed record VeranlagungNichtBezahlt(int Anzahl, decimal Summe);

/// <summary>
/// The Ausfüllhilfe of the Arbeitnehmerveranlagung (form L 1) of one year: what the Fachkern calculated from the Lohnzettel,
/// the Buchungen and the work equipment of the year, with German sentences. Without rules for the year
/// (<see cref="RegelnVorhanden"/> false) only the years with rules and the settings are set.
/// </summary>
/// <param name="JahreMitRegeln">The years the application has rules of the Veranlagung for.</param>
/// <param name="Einreichungen">Every Einreichung of the year, the newest first, taken back ones included.</param>
/// <param name="Vorlaeufig">The provisional points of the rules of the year for the Veranlagung, as sentences.</param>
/// <param name="NichtBezahlt">Buchungen dated in the year that are not paid; set also in a year without rules.</param>
public sealed record VeranlagungView(
    int Jahr,
    bool RegelnVorhanden,
    IReadOnlyList<int> JahreMitRegeln,
    VeranlagungEinstellungen Einstellungen,
    IReadOnlyList<VeranlagungZeileView> Zeilen,
    IReadOnlyList<VeranlagungGruppenSumme> Gruppen,
    WerbungskostenErgebnis? Werbungskosten,
    TelearbeitErgebnis? Telearbeit,
    MobiliarView? Mobiliar,
    NebeneinkuenfteErgebnis? Nebeneinkuenfte,
    PflichtveranlagungView? Pflichtveranlagung,
    LohnzettelSummen? Lohnzettel,
    IReadOnlyList<VeranlagungHinweisView> Hinweise,
    VeranlagungEingereicht? Eingereicht,
    IReadOnlyList<VeranlagungEinreichungView> Einreichungen,
    VeranlagungVorjahr? Vorjahr,
    VeranlagungOhneZeile OhneZeile,
    IReadOnlyList<string> Vorlaeufig,
    VeranlagungNichtBezahlt NichtBezahlt);

/// <summary>A year marked as submitted: the day in FinanzOnline, and for a correction the Einreichung it corrects.</summary>
public sealed record VeranlagungEinreichungEingabe(int? Jahr, DateOnly? Datum, Guid? BerichtigtEinreichungId);

/// <summary>Taking an Einreichung back needs a reason.</summary>
public sealed record VeranlagungZuruecknahmeEingabe(string? Grund);

/// <summary>A standard Kategorie of the Arbeitnehmerveranlagung that was created or found.</summary>
public sealed record StandardkategorieView(Guid Id, string Name, KategorieKind Kind, VeranlagungZeile? VeranlagungZeile);

/// <summary>What <see cref="IVeranlagungService.StandardkategorienAsync"/> created and what was there already.</summary>
public sealed record StandardkategorienErgebnis(IReadOnlyList<StandardkategorieView> Angelegt, IReadOnlyList<StandardkategorieView> Vorhanden);

/// <summary>What is open about the Veranlagung of the year before, for the start page of a Privatperson.</summary>
public enum VeranlagungOffenArt
{
    /// <summary>There are Lohnzettel or Buchungen that count, and nothing is marked as submitted.</summary>
    Offen,

    /// <summary>There are Buchungen or work equipment that count, but no Lohnzettel (reminded from March on).</summary>
    LohnzettelFehlt,
}

/// <summary>The point of the start page: „Veranlagung 2025 offen“ with the deadline to watch, or „Lohnzettel 2025 fehlt“.</summary>
public sealed record VeranlagungOffen(VeranlagungOffenArt Art, int Jahr, string Titel, DateOnly? FaelligAm, int? TageBis);

public enum VeranlagungFailure
{
    /// <summary>The input has errors; see <see cref="VeranlagungResult{T}.Errors"/>.</summary>
    Invalid,

    NotFound,

    /// <summary>Changed or submitted meanwhile, or the year has a valid Einreichung already.</summary>
    Conflict,

    /// <summary>The year has no rules of the Veranlagung; nothing can be calculated or submitted.</summary>
    KeinRegelwerk,
}

public sealed record VeranlagungResult<T>(T? Value, VeranlagungFailure? Failure, IReadOnlyList<FieldError> Errors)
    where T : class
{
    public static VeranlagungResult<T> Ok(T value) => new(value, null, []);

    public static VeranlagungResult<T> Failed(VeranlagungFailure failure) => new(null, failure, []);

    public static VeranlagungResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, VeranlagungFailure.Invalid, errors);
}

/// <summary>
/// The Arbeitnehmerveranlagung of the Mandant open in the current request: collects the Lohnzettel, the Buchungen whose
/// Kategorie has a line and the work equipment of a year, lets the Fachkern (<see cref="VeranlagungRechner"/>) calculate, and
/// answers with the result in German. Calculates no amount itself. Open to every Mandant; the menu offers it to a Privatperson.
/// </summary>
public interface IVeranlagungService
{
    /// <summary>The Ausfüllhilfe of the year; null for a year outside 2000 to 2100.</summary>
    Task<VeranlagungView?> GetAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>Stores the settings of the year; refused with <see cref="VeranlagungFailure.Conflict"/> when the version is not the stored one.</summary>
    Task<VeranlagungResult<VeranlagungEinstellungen>> SetEinstellungenAsync(int jahr, VeranlagungEinstellungenEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the year as submitted with the figures calculated now. Refused with <see cref="VeranlagungFailure.Conflict"/> when the
    /// year has a valid Einreichung already and the input does not name it as the one corrected, or names another.
    /// </summary>
    Task<VeranlagungResult<VeranlagungEinreichungView>> EinreichenAsync(VeranlagungEinreichungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes an Einreichung back with a reason; only the valid one, once.</summary>
    Task<VeranlagungResult<VeranlagungEinreichungView>> ZuruecknehmenAsync(Guid id, VeranlagungZuruecknahmeEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Creates the standard Kategorien of an Arbeitnehmerveranlagung the Mandant does not have yet; changes none.</summary>
    Task<StandardkategorienErgebnis> StandardkategorienAsync(CancellationToken cancellationToken);

    /// <summary>
    /// What is open about the Veranlagung of the year before <paramref name="heute"/>, for a Privatperson only; null for
    /// every other Mandant and when nothing is open.
    /// </summary>
    Task<VeranlagungOffen?> OffenAsync(DateOnly heute, CancellationToken cancellationToken);
}
