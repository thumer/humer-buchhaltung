using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>
/// A hint of the Veranlagung: a stable code, how much it matters, and what it concerns. The German sentence is formed by the
/// application from the code; the Fachkern knows no wording.
/// </summary>
/// <param name="Zeile">The line it concerns, if any.</param>
/// <param name="Referenz">The position or piece of equipment it concerns, if any.</param>
/// <param name="Betrag">The amount it is about, if any (see the code).</param>
public sealed record VeranlagungHinweis(
    VeranlagungHinweisCode Code,
    PruefSchwere Schwere,
    VeranlagungZeile? Zeile = null,
    VeranlagungReferenz? Referenz = null,
    decimal? Betrag = null);

/// <summary>The hints of the Veranlagung. Codes are stable; the application words them.</summary>
public enum VeranlagungHinweisCode
{
    /// <summary>The rules of the year are partly carried forward (<see cref="RegelwerkBereich.Veranlagung"/>): compare the Kennzahlen with FinanzOnline.</summary>
    RegelwerkVorlaeufig,

    /// <summary>No Lohnzettel for the year: an Arbeitnehmerveranlagung needs at least one.</summary>
    KeinLohnzettel,

    /// <summary>Two Lohnzettel of the same body overlap in time; probably entered twice.</summary>
    LohnzettelUeberschneiden,

    /// <summary>A position or piece of equipment without a Beleg; keep proof for the tax office.</summary>
    OhneBeleg,

    /// <summary>The line is transmitted by the recipient; do not enter it, the Kennzahl is only for a differing amount. <c>Betrag</c>: the sum.</summary>
    AutomatischUebermittelt,

    /// <summary>Enter the line only as far as the employer did not already deduct it on the Lohnzettel.</summary>
    NurWennNichtImLohnzettel,

    /// <summary>The line exceeds its yearly maximum. <c>Betrag</c>: what is not deductible.</summary>
    HoechstbetragUeberschritten,

    /// <summary>Donations count at most up to 10 % of the Gesamtbetrag der Einkünfte, which is not checked here.</summary>
    SpendenHoechstbetragNichtGeprueft,

    /// <summary>The tax office deducts a Selbstbehalt that depends on the Einkommen (§ 34 Abs. 4 EStG); the effect is smaller.</summary>
    Selbstbehalt,

    /// <summary>
    /// Digital work equipment is reduced by the Telearbeitspauschale and its difference (2025, 2026). Enter the unreduced
    /// amount: the tax office reduces it. <c>Betrag</c>: the reduction.
    /// </summary>
    DigitaleArbeitsmittelGekuerzt,

    /// <summary>The difference to the Telearbeitspauschale is deducted automatically from the Lohnzettel; do not enter it. <c>Betrag</c>: the difference.</summary>
    TelearbeitDifferenzAutomatisch,

    /// <summary>From 2027 there is no Telearbeitspauschale, yet a Lohnzettel shows one paid tax-free. <c>Betrag</c>: the amount.</summary>
    TelearbeitspauschaleEntfallen,

    /// <summary>An Arbeitszimmer besides Telearbeit: the difference to the Telearbeitspauschale is not deducted; look at it.</summary>
    ArbeitszimmerUndTelearbeit,

    /// <summary>Furniture: fewer Telearbeitstage than required (2025, 2026); nothing deducted this year, carried forward. <c>Betrag</c>: carried forward.</summary>
    MobiliarZuWenigTelearbeitstage,

    /// <summary>Furniture: no agreement on work in the home (from 2027); nothing deducted this year, carried forward. <c>Betrag</c>: carried forward.</summary>
    MobiliarOhneVereinbarung,

    /// <summary>Furniture of earlier years is deducted from the carry-forward; the tax office does that itself, do not enter it. <c>Betrag</c>: used.</summary>
    MobiliarVortragNichtEintragen,

    /// <summary>Furniture is left for the following years. <c>Betrag</c>: the carry-forward into the next year.</summary>
    MobiliarVortragBleibt,

    /// <summary>The Werbungskosten that count against the Pauschale do not exceed it; entering them changes nothing. <c>Betrag</c>: their sum.</summary>
    WerbungskostenUnterPauschale,

    /// <summary>A position in a line of work equipment above the limit for geringwertige Wirtschaftsgüter; probably to be depreciated. <c>Betrag</c>: its amount.</summary>
    PositionUeberGwgGrenze,

    /// <summary>
    /// Work equipment left with a remaining book value (sale or scrapping); not deducted here, ask the Steuerberater.
    /// <c>Betrag</c>: the business share of the remaining book value.
    /// </summary>
    RestbuchwertBeiAbgang,

    /// <summary>The book value of a takeover differs from the plan; the plan goes on from the given value. <c>Betrag</c>: given less calculated.</summary>
    UebernahmeBuchwertWeichtAb,

    /// <summary>The sum of the line is negative (refunds exceed expenses); it counts as zero.</summary>
    ZeileNegativ,

    /// <summary>Nebeneinkünfte stay free of tax through the Veranlagungsfreibetrag. <c>Betrag</c>: their sum.</summary>
    NebeneinkuenfteSteuerfrei,

    /// <summary>Nebeneinkünfte exceed the allowance: a Pflichtveranlagung with the form E 1 instead of the L 1 alone. <c>Betrag</c>: what is taxed.</summary>
    NebeneinkuenfteMitE1,

    /// <summary>Payments of AMS (Arbeitslosengeld) can raise the tax on the rest of the year (§ 3 Abs. 2 EStG).</summary>
    HochrechnungMoeglich,

    /// <summary>A case of § 69 EStG (such as Krankengeld): the tax office assesses ex officio.</summary>
    VeranlagungVonAmtsWegen,

    /// <summary>A Pflichtveranlagung: a declaration is due by the deadline when the Einkommen exceeds the limit. <c>Betrag</c>: the limit.</summary>
    ErklaerungspflichtUeberGrenze,
}
