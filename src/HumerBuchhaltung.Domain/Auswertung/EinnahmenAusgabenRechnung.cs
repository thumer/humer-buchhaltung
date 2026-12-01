using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>Where an item of the statement comes from.</summary>
public enum PostenQuelle
{
    /// <summary>A Position of a Buchung.</summary>
    Buchung,

    /// <summary>The depreciation of a Wirtschaftsgut in this year, from the asset register.</summary>
    Abschreibung,

    /// <summary>The remaining book value of a Wirtschaftsgut that leaves the business this year.</summary>
    Restbuchwert,
}

/// <summary>Something about an item that a person should look at; the item counts as shown all the same.</summary>
public enum PostenHinweis
{
    /// <summary>A person assigned the Buchung to the year it belongs to (regelmäßig wiederkehrend, paid within 15 days of the turn of the year): it counts there, not in the year paid.</summary>
    FuenfzehnTageRegel,

    /// <summary>The Buchung is the purchase of a Wirtschaftsgut, yet this Position feeds an expense line: the cost may count twice, as expense and as depreciation.</summary>
    AnschaffungAlsAusgabe,

    /// <summary>More than the limit for geringwertige Wirtschaftsgüter in a line where purchases of assets are easily booked by mistake.</summary>
    UeberGwgGrenze,

    /// <summary>The purchase Positionen of the Buchung add up to another amount than the cost of the Wirtschaftsgüter that name it.</summary>
    AnschaffungskostenWeichenAb,

    /// <summary>The Wirtschaftsgut left with proceeds, but no Buchung of the proceeds is named: they may be missing in the income.</summary>
    ErloesNichtGebucht,

    /// <summary>The Vorsteuer of this Ausgabe cannot be deducted (Kleinunternehmer): it counts gross, its Umsatzsteuer is part of the expense.</summary>
    OhneVorsteuerabzug,
}

/// <summary>Why a Position counts in no line of the year.</summary>
public enum NichtZugeordnetGrund
{
    /// <summary>The Kategorie names no line for this year.</summary>
    KeineZeile,

    /// <summary>The Kategorie names a line the rule set of the year does not have.</summary>
    ZeileNichtImRegelwerk,

    /// <summary>The line sums the other side: an Einnahme in a line of Ausgaben or the other way round.</summary>
    ZeilePasstNichtZurArt,

    /// <summary>The Kategorie is marked as not entered in these books.</summary>
    NichtAnsetzbar,
}

/// <summary>
/// One item of the statement. <see cref="Betrag"/> is what it counts with: for a Position the net
/// amount less the private share, rounded to the cent; negative on a Storno.
/// </summary>
/// <param name="Seite">Einnahme or Ausgabe; depreciation is an Ausgabe.</param>
/// <param name="Zahlungsdatum">The day of payment; for depreciation null.</param>
public sealed record EinnahmenAusgabenPosten(
    PostenQuelle Quelle,
    KategorieKind Seite,
    Guid? BuchungId,
    int? Nr,
    Guid? WirtschaftsgutId,
    Guid? KategorieId,
    Guid? TechnischeAnlageId,
    DateOnly? Zahlungsdatum,
    decimal Netto,
    decimal? PrivatanteilProzent,
    decimal Betrag,
    bool Storno,
    IReadOnlyList<PostenHinweis> Hinweise);

/// <summary>The part of a sum that belongs to one technische Anlage; null for items that name none.</summary>
public sealed record AnlageBetrag(Guid? TechnischeAnlageId, decimal Betrag);

/// <summary>One line of the statement: the line of the rule set, its sum and the items behind it.</summary>
/// <param name="NachAnlage">The sum split by technische Anlage; empty when no item names one.</param>
public sealed record EinnahmenAusgabenZeile(
    Auswertungszeile Zeile,
    decimal Summe,
    IReadOnlyList<EinnahmenAusgabenPosten> Posten,
    IReadOnlyList<AnlageBetrag> NachAnlage);

public sealed record NichtZugeordneterPosten(EinnahmenAusgabenPosten Posten, NichtZugeordnetGrund Grund);

/// <summary>The result of one technische Anlage (null: items that name none).</summary>
public sealed record AnlagenErgebnis(Guid? TechnischeAnlageId, decimal Einnahmen, decimal Ausgaben, decimal Abschreibung)
{
    public decimal Ergebnis => Einnahmen - Ausgaben - Abschreibung;
}

/// <summary>
/// A Buchung paid within 15 days of a turn of the year whose Leistung belongs to the other year and whose Kategorien are
/// regelmäßig wiederkehrend: it may be assigned to <see cref="Zieljahr"/>. <see cref="Zugeordnet"/> says whether a person did.
/// </summary>
/// <param name="Zieljahr">The year it may count in instead of the year of payment: the year of its Leistung.</param>
/// <param name="Betrag">What it counts with: the sum of its Positionen, net less private shares.</param>
public sealed record JahreswechselPosten(
    Guid BuchungId,
    KategorieKind Seite,
    DateOnly Zahlungsdatum,
    DateOnly Leistungsdatum,
    int Zieljahr,
    bool Zugeordnet,
    decimal Betrag)
{
    public int Zahlungsjahr => Zahlungsdatum.Year;
}

/// <summary>
/// The Grundfreibetrag deducted from the result: the rule of the year, the base (the profit, at most the highest base,
/// zero for a loss) and the amount. Only the Grundfreibetrag; an investment-based Gewinnfreibetrag is not part of it.
/// </summary>
public sealed record GrundfreibetragAbzug(GrundfreibetragRegel Regel, decimal Bemessungsgrundlage, decimal Betrag);

/// <summary>
/// The Einnahmen-Ausgaben-Rechnung of one year by the net method and the Zufluss-Abfluss-Prinzip: what
/// counts, in which line, the result and how it is divided among the Beteiligte, together with what
/// is left out and why.
/// </summary>
/// <param name="Zeilen">Every line of the year's Gliederung in its order, also those without items.</param>
/// <param name="SummeEinnahmen">The sum of the lines of Einnahmen.</param>
/// <param name="SummeAusgaben">The sum of the lines of Ausgaben without the line of depreciation.</param>
/// <param name="SummeAbschreibung">The line of depreciation: the register of the year and what is booked to that line.</param>
/// <param name="Ergebnis">Einnahmen minus Ausgaben minus Abschreibung: Gewinn when positive, Verlust when negative.</param>
/// <param name="NachAnlage">The result per technische Anlage; empty when no item names one.</param>
/// <param name="NichtZugeordnet">Positions of the year that count in no line by mistake. While there are any, the statement is incomplete.</param>
/// <param name="Anlagenzugaenge">Purchases of Wirtschaftsgüter paid in the year: no expense, they count through the depreciation.</param>
/// <param name="NichtBezahlt">Dated up to the end of the year, but not paid by then: they count in the year they are paid.</param>
/// <param name="Vorschlaege">Prepared but not confirmed by a person: they count nowhere until they are.</param>
/// <param name="Grundfreibetrag">The Grundfreibetrag deducted from the result (<see cref="ErgebnisNachGrundfreibetrag"/>).</param>
/// <param name="Jahreswechsel">Buchungen that may be assigned to the neighbouring year, or were.</param>
/// <param name="NichtAngesetzt">
/// Positions of the year on a Kategorie marked „nicht ansetzbar“: deliberately not entered, so they count in no line and
/// the statement is complete with them. Listed for information, with their kind of cost.
/// </param>
public sealed record EinnahmenAusgabenRechnung(
    int Jahr,
    IReadOnlyList<EinnahmenAusgabenZeile> Zeilen,
    decimal SummeEinnahmen,
    decimal SummeAusgaben,
    decimal SummeAbschreibung,
    decimal Ergebnis,
    IReadOnlyList<AnlagenErgebnis> NachAnlage,
    IReadOnlyList<NichtZugeordneterPosten> NichtZugeordnet,
    IReadOnlyList<EinnahmenAusgabenPosten> Anlagenzugaenge,
    IReadOnlyList<EinnahmenAusgabenPosten> NichtBezahlt,
    IReadOnlyList<EinnahmenAusgabenPosten> Vorschlaege,
    Gewinnverteilung Verteilung,
    GrundfreibetragAbzug Grundfreibetrag,
    IReadOnlyList<JahreswechselPosten> Jahreswechsel,
    IReadOnlyList<EinnahmenAusgabenPosten> NichtAngesetzt)
{
    /// <summary>The result less the Grundfreibetrag; for a loss the result itself.</summary>
    public decimal ErgebnisNachGrundfreibetrag => Ergebnis - Grundfreibetrag.Betrag;

    /// <summary>The code of the line that takes the depreciation of the asset register.</summary>
    public const string AbschreibungZeile = "Abschreibung";

    /// <summary>
    /// Every Position of the year counts in a line or is deliberately not entered (<see cref="NichtAngesetzt"/>); otherwise
    /// the result is not final.
    /// </summary>
    public bool Vollstaendig => NichtZugeordnet.Count == 0;

    public EinnahmenAusgabenZeile Zeile(string code) =>
        Zeilen.FirstOrDefault(zeile => zeile.Zeile.Code == code) ?? throw new KeyNotFoundException($"The statement {Jahr} has no line {code}.");

    /// <summary>The statement of the year of <paramref name="regelwerk"/>; see <see cref="EinnahmenAusgabenRechner"/>.</summary>
    public static EinnahmenAusgabenRechnung Berechnen(Jahresregelwerk regelwerk, EinnahmenAusgabenGrundlagen grundlagen) =>
        EinnahmenAusgabenRechner.Berechnen(regelwerk, grundlagen);
}
