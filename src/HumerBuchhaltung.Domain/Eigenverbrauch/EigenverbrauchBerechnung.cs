using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// A technische Anlage of the Mandant as the plausibility checks see it: whether it stands at the site
/// of the calculation, whether it is a storage, its power, since when it runs and how it feeds in.
/// </summary>
/// <param name="Einspeisung">Null when it is not stated; such a plant counts like one with own consumption.</param>
public sealed record EigenverbrauchAnlage(string Name, bool AmStandort, bool IstSpeicher, decimal? PowerKwp, DateOnly? InBetriebSeit, Einspeisung? Einspeisung = null)
{
    /// <summary>Everything it produces is sold through its own meters; nothing of it can be Eigenverbrauch.</summary>
    public bool IstVolleinspeisung => Einspeisung == Stammdaten.Einspeisung.Volleinspeisung;
}

/// <summary>
/// Last year's figures of the same site, for the comparison: the chosen quantities and the price per kWh it was valued
/// with (<see cref="Durchschnittspreis"/>: the own value or the purchase price, rounded).
/// </summary>
public sealed record EigenverbrauchVorjahr(int Jahr, decimal? ZukaufKwh, decimal? ErzeugungKwh, decimal? VerkaufKwh, decimal? Durchschnittspreis, bool Uebernommen)
{
    public decimal? EigenverbrauchKwh => ErzeugungKwh is { } erzeugung && VerkaufKwh is { } verkauf ? erzeugung - verkauf : null;
}

/// <summary>
/// Everything the calculation of a year is made from: the settings that matter for the amount, the
/// sources and invoice lines as entered, and for the plausibility checks the plants of the Mandant and
/// last year's figures.
/// </summary>
/// <param name="UmsatzsteuerSatzProzent">
/// The rate of the Steuerschlüssel when the Eigenverbrauch is subject to Umsatzsteuer; 0 without Umsatzsteuer; null when the
/// chosen key does not exist for the Eigenverbrauch in the rule set of the year (then there is no result).
/// </param>
/// <param name="Steuerschluessel">The code of the chosen key, to name it when it is unknown.</param>
/// <param name="Heute">Today on the Austrian clock: a year is taken over only once it has ended.</param>
/// <param name="Methode">The chosen valuation.</param>
/// <param name="EigenerWert">The own value per kWh of <see cref="Bewertungsmethode.EigenerWert"/>; null while none is entered.</param>
public sealed record EigenverbrauchGrundlagen(
    int Jahr,
    EigenverbrauchUmsatzsteuer Umsatzsteuer,
    decimal? UmsatzsteuerSatzProzent,
    IReadOnlyList<EigenverbrauchQuelleSnapshot> Quellen,
    IReadOnlyList<EigenverbrauchRechnungszeileSnapshot> Rechnungszeilen,
    IReadOnlyList<EigenverbrauchAnlage> Anlagen,
    EigenverbrauchVorjahr? Vorjahr,
    DateOnly Heute,
    string? Steuerschluessel = null,
    Bewertungsmethode Methode = Bewertungsmethode.Durchschnittspreis,
    EigenverbrauchEigenerWert? EigenerWert = null);

/// <summary>
/// One source of a quantity next to the chosen one: <see cref="DifferenzKwh"/> is this source minus the
/// chosen one, <see cref="DifferenzProzent"/> that difference relative to the chosen one (two decimals).
/// Both are null for the chosen source itself and while none is chosen.
/// </summary>
public sealed record EigenverbrauchQuelleVergleich(
    Guid Id,
    EigenverbrauchQuellenArt Art,
    decimal Kwh,
    decimal? ZaehlerstandBeginn,
    decimal? ZaehlerstandEnde,
    DateOnly? Von,
    DateOnly? Bis,
    bool Gewaehlt,
    decimal? DifferenzKwh,
    decimal? DifferenzProzent,
    string? Note);

/// <summary>A quantity with its sources side by side; <see cref="Kwh"/> is the chosen one's, null while none is chosen.</summary>
public sealed record EigenverbrauchMengeStand(EigenverbrauchMenge Menge, decimal? Kwh, IReadOnlyList<EigenverbrauchQuelleVergleich> Quellen);

/// <summary>
/// One invoice line and the part of it that counts for the year: <see cref="TageImJahr"/> of its
/// <see cref="Tage"/> days lie in the year, and kWh and cost count in that proportion
/// (<see cref="KwhAngesetzt"/> to three decimals, <see cref="KostenAngesetzt"/> to the cent).
/// <see cref="Preis"/> is the line's own price per kWh (six decimals).
/// </summary>
public sealed record EigenverbrauchRechnungAnteil(
    Guid Id,
    DateOnly Von,
    DateOnly Bis,
    Guid LieferantId,
    string? LieferantName,
    decimal Kwh,
    decimal EnergiekostenNetto,
    int Tage,
    int TageImJahr,
    decimal KwhAngesetzt,
    decimal KostenAngesetzt,
    decimal Preis,
    Guid? BuchungId,
    Guid? BelegId,
    string? Note);

/// <summary>
/// The average price of the year: the sums of the invoice lines as they count, the exact quotient
/// (six decimals, as stored) and the price the amount is calculated with, rounded by
/// <see cref="EigenverbrauchRechner.Rundungsregel"/>. Both prices are null while no kWh count.
/// </summary>
public sealed record EigenverbrauchPreis(decimal KwhSumme, decimal KostenSumme, decimal? Exakt, decimal? Gerundet);

/// <summary>What is missing before a result exists. Each comes with a finding that says it in words.</summary>
public enum EigenverbrauchFehlt
{
    /// <summary>Zukauf has no chosen source.</summary>
    Zukauf,

    /// <summary>Erzeugung has no chosen source.</summary>
    Erzeugung,

    /// <summary>Verkauf has no chosen source.</summary>
    Verkauf,

    /// <summary>Valued by the purchase price, but no invoice line counts in the year, so there is no average price.</summary>
    Rechnungen,

    /// <summary>More fed in than produced: the self-consumption would be negative.</summary>
    VerkaufUeberErzeugung,

    /// <summary>As much fed in as produced: nothing was used privately, there is nothing to take over.</summary>
    KeinEigenverbrauch,

    /// <summary>The year has not ended yet: its Einnahme would count on a day still to come.</summary>
    JahrLaeuftNoch,

    /// <summary>The Umsatzsteuer treatment names a Steuerschlüssel the rule set of the year does not have for the Eigenverbrauch.</summary>
    Steuerschluessel,

    /// <summary>Valued by an own value per kWh, but none is entered yet.</summary>
    EigenerWert,

    /// <summary>The own value was carried over from last year and waits to be confirmed (or changed) for this year; the result is shown.</summary>
    EigenerWertPruefen,
}

/// <summary>How much a finding asks of a person. Findings never refuse anything.</summary>
public enum EigenverbrauchBefundStufe
{
    /// <summary>Worth knowing, nothing to do.</summary>
    Information,

    /// <summary>Unusual: please look at it before taking the year over.</summary>
    Pruefen,

    /// <summary>Something is missing or impossible; there is no result until it is fixed.</summary>
    Fehlt,
}

/// <summary>The place a finding concerns, so that the screen shows it there.</summary>
public enum EigenverbrauchBereich
{
    Zukauf,
    Erzeugung,
    Verkauf,
    Rechnungen,
    Ergebnis,
}

public enum EigenverbrauchBefundCode
{
    /// <summary>A quantity has no chosen source.</summary>
    QuelleFehlt,

    /// <summary>No invoice line counts in the year.</summary>
    RechnungenFehlen,

    /// <summary>Verkauf is greater than Erzeugung.</summary>
    VerkaufUeberErzeugung,

    /// <summary>The sources of a quantity differ from the chosen one.</summary>
    QuellenWeichenAb,

    /// <summary>The site has no PV plant with kWp in the master data, so the production cannot be checked per kWp.</summary>
    KeineLeistung,

    /// <summary>A plant of the site started (or stopped) during the year; production per kWp is not comparable.</summary>
    AnlageUnterjaehrig,

    /// <summary>Production per kWp inside the band.</summary>
    ErtragJeKwp,

    /// <summary>Production per kWp below the band.</summary>
    ErtragJeKwpNiedrig,

    /// <summary>Production per kWp above the band.</summary>
    ErtragJeKwpHoch,

    /// <summary>The production fits all PV plants of the Mandant together rather than those of the site.</summary>
    ErtragPasstZuAllenAnlagen,

    /// <summary>The self-consumed share of the production, inside or outside its band.</summary>
    Eigenverbrauchsanteil,

    /// <summary>The kWh of the invoices compared with the chosen Zukauf.</summary>
    RechnungenUndZukauf,

    /// <summary>The average price is outside what an energy price can be.</summary>
    PreisUngewoehnlich,

    /// <summary>A quantity or the price compared with last year.</summary>
    Vorjahr,

    /// <summary>An exact price would give another amount than the rounded one.</summary>
    ExakterPreis,

    /// <summary>Erzeugung equals Verkauf: nothing to take over.</summary>
    KeinEigenverbrauch,

    /// <summary>The year has not ended yet.</summary>
    JahrLaeuftNoch,

    /// <summary>The Steuerschlüssel of the settings is unknown in the year.</summary>
    SteuerschluesselUnbekannt,

    /// <summary>Two invoice lines cover the same days.</summary>
    RechnungenUeberschneiden,

    /// <summary>The chosen source of a quantity covers only part of the year.</summary>
    QuelleDecktJahrNichtAb,

    /// <summary>Valued by an own value per kWh, but none is entered.</summary>
    EigenerWertFehlt,

    /// <summary>The own value was carried over from last year: please check it for this year.</summary>
    EigenerWertPruefen,

    /// <summary>With an own value: what the purchase price of the entered invoices would give instead.</summary>
    Bewertungsvergleich,

    /// <summary>The production fits the plants of the site only together with those with Volleinspeisung: the Eigenverbrauch may be too high.</summary>
    ErtragPasstNurMitVolleinspeisung,

    /// <summary>The site has nothing but Volleinspeisung, yet Erzeugung − Verkauf leaves an Eigenverbrauch.</summary>
    NurVolleinspeisung,
}

/// <summary>
/// A finding of the plausibility checks (requirement N-14): a hint at the place it concerns, never a
/// refusal. <see cref="Text"/> is the German sentence shown on the screen and printed in the annex.
/// </summary>
public sealed record EigenverbrauchBefund(EigenverbrauchBefundCode Code, EigenverbrauchBefundStufe Stufe, EigenverbrauchBereich Bereich, string Text);

/// <summary>
/// The whole calculation of a year and site, as the screen shows it, the transfer stores it in its
/// snapshot and the PDF annex prints it – one object, so that all three say the same.
/// </summary>
/// <param name="StandortverbrauchKwh">Zukauf + Erzeugung − Verkauf, null while one of them has no chosen source.</param>
/// <param name="EigenverbrauchKwh">Erzeugung − Verkauf, null while one of them has no chosen source.</param>
/// <param name="EigenverbrauchsanteilProzent">Eigenverbrauch ÷ Erzeugung in percent, one decimal.</param>
/// <param name="LeistungKwp">The kWp the production is checked against: the PV plants of the site running all year, without those with Volleinspeisung (unless there are no others); null when unknown.</param>
/// <param name="ErtragJeKwp">Erzeugung ÷ <paramref name="LeistungKwp"/>, whole kWh.</param>
/// <param name="Ergebnis">The result, null while something is missing (<paramref name="Fehlt"/>).</param>
/// <param name="Preis">The purchase price of the invoice lines: the price of the valuation by the purchase price, otherwise for comparison.</param>
/// <param name="BetragMitExaktemPreis">kWh × the exact price of the valuation, rounded to cents: for information only.</param>
/// <param name="Rundungsregel">The rounding rule in words, as it was when calculated; kept with a transfer.</param>
/// <param name="Methode">The chosen valuation. A snapshot taken before there was a choice was valued by the purchase price.</param>
/// <param name="EigenerWert">The own value per kWh of <see cref="Bewertungsmethode.EigenerWert"/>, null while none is entered.</param>
/// <param name="BetragMitZukaufspreis">With an own value: kWh × the rounded purchase price of the invoices, net, for comparison.</param>
/// <param name="Bewertung">The valuation in one sentence – kind, value, source, „gewählte Bewertung, mit dem Steuerberater klären“.</param>
public sealed record EigenverbrauchBerechnung(
    int Jahr,
    IReadOnlyList<EigenverbrauchMengeStand> Mengen,
    decimal? StandortverbrauchKwh,
    decimal? EigenverbrauchKwh,
    decimal? EigenverbrauchsanteilProzent,
    decimal? LeistungKwp,
    decimal? ErtragJeKwp,
    IReadOnlyList<EigenverbrauchRechnungAnteil> Rechnungen,
    EigenverbrauchPreis Preis,
    EigenverbrauchUmsatzsteuer Umsatzsteuer,
    decimal UmsatzsteuerSatzProzent,
    EigenverbrauchErgebnis? Ergebnis,
    decimal? BetragMitExaktemPreis,
    IReadOnlyList<EigenverbrauchFehlt> Fehlt,
    IReadOnlyList<EigenverbrauchBefund> Befunde,
    string? Rundungsregel = null,
    Bewertungsmethode Methode = Bewertungsmethode.Durchschnittspreis,
    EigenverbrauchEigenerWert? EigenerWert = null,
    decimal? BetragMitZukaufspreis = null,
    string? Bewertung = null)
{
    public EigenverbrauchMengeStand Menge(EigenverbrauchMenge menge) => Mengen.First(stand => stand.Menge == menge);
}
