using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Auswertung;

/// <summary>
/// One item behind a sum, with what the screen shows of it: for a Position of a Buchung the partner,
/// the Belegnummer and the text; for depreciation the Wirtschaftsgut. <see cref="Betrag"/> is what it
/// counts with; <see cref="Netto"/> and <see cref="PrivatanteilProzent"/> show how it came about.
/// </summary>
/// <param name="Datum">The day of payment; null for depreciation and while unpaid.</param>
/// <param name="Text">The text of the Position, else the name of its Kategorie; for depreciation the Wirtschaftsgut.</param>
/// <param name="Anlage">The technische Anlage with its site: "PV Tracker, Musterwiese".</param>
public sealed record EinnahmenAusgabenPostenView(
    PostenQuelle Quelle,
    KategorieKind Seite,
    Guid? BuchungId,
    int? Nr,
    Guid? WirtschaftsgutId,
    DateOnly? Datum,
    DateOnly? Belegdatum,
    string? Belegnummer,
    string? Partner,
    string Text,
    string? Kategorie,
    Guid? TechnischeAnlageId,
    string? Anlage,
    decimal Netto,
    decimal? PrivatanteilProzent,
    decimal Betrag,
    bool Storno,
    IReadOnlyList<PostenHinweis> Hinweise);

/// <summary>The part of a sum that belongs to one technische Anlage; <see cref="TechnischeAnlageId"/> null for „ohne Anlage“.</summary>
public sealed record AnlageBetragView(Guid? TechnischeAnlageId, string? Anlage, decimal Betrag);

/// <summary>One line of the statement with the wording of the rule set of the year.</summary>
public sealed record EinnahmenAusgabenZeileView(
    string Code,
    KategorieKind Art,
    string Bezeichnung,
    string Erklaerung,
    decimal Summe,
    IReadOnlyList<EinnahmenAusgabenPostenView> Posten,
    IReadOnlyList<AnlageBetragView> NachAnlage);

public sealed record AnlagenErgebnisView(Guid? TechnischeAnlageId, string? Anlage, decimal Einnahmen, decimal Ausgaben, decimal Abschreibung, decimal Ergebnis);

public sealed record NichtZugeordnetView(EinnahmenAusgabenPostenView Posten, NichtZugeordnetGrund Grund);

public sealed record AnteilView(Guid PersonId, string Name, decimal Prozent);

public sealed record VerteilungsAbschnittView(DateOnly Von, DateOnly Bis, int Tage, IReadOnlyList<AnteilView> Anteile);

public sealed record GewinnanteilView(Guid PersonId, string Name, decimal Betrag, decimal Grundfreibetrag);

/// <param name="Grundfreibetrag">The rule of the information on the Grundfreibetrag; null when none is known for the year.</param>
public sealed record GewinnverteilungView(
    int TageImJahr,
    int TageVerteilt,
    bool Unterjaehrig,
    IReadOnlyList<VerteilungsAbschnittView> Abschnitte,
    IReadOnlyList<GewinnanteilView> Anteile,
    GrundfreibetragRegel? Grundfreibetrag);

/// <summary>
/// The Einnahmen-Ausgaben-Rechnung of a year as the screen shows it; every amount is the domain's
/// (<see cref="EinnahmenAusgabenRechnung"/>). <see cref="Vollstaendig"/> is false while a Position of
/// the year counts in no line.
/// </summary>
public sealed record EinnahmenAusgabenView(
    int Jahr,
    bool Vollstaendig,
    decimal SummeEinnahmen,
    decimal SummeAusgaben,
    decimal SummeAbschreibung,
    decimal Ergebnis,
    IReadOnlyList<EinnahmenAusgabenZeileView> Zeilen,
    IReadOnlyList<AnlagenErgebnisView> NachAnlage,
    IReadOnlyList<NichtZugeordnetView> NichtZugeordnet,
    IReadOnlyList<EinnahmenAusgabenPostenView> Anlagenzugaenge,
    IReadOnlyList<EinnahmenAusgabenPostenView> NichtBezahlt,
    IReadOnlyList<EinnahmenAusgabenPostenView> Vorschlaege,
    GewinnverteilungView Verteilung);

/// <summary>
/// The Einnahmen-Ausgaben-Rechnung of the Mandant that is open in the current request. Read only:
/// it is an evaluation of the Buchungen, the asset register and the Beteiligungen, calculated anew
/// each time by the domain with the rules of the year.
/// </summary>
public interface IEinnahmenAusgabenService
{
    /// <summary>The statement of <paramref name="jahr"/>; null when there is no rule set for that year.</summary>
    Task<EinnahmenAusgabenView?> GetAsync(int jahr, CancellationToken cancellationToken);
}
