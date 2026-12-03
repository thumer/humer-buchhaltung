using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>
/// Everything the Arbeitnehmerveranlagung of one year is calculated from: plain values, no entity. Built by the application
/// from the data of a Mandant; the calculation reads no clock and no database.
/// </summary>
/// <param name="Jahr">The Veranlagungsjahr.</param>
/// <param name="Lohnzettel">The Lohnzettel of the year as the payers sent them to the tax office.</param>
/// <param name="Positionen">Expenses and income of the year, each in one line of the form.</param>
/// <param name="Arbeitsmittel">Work equipment that may have to be depreciated over several years.</param>
/// <param name="MobiliarVortrag">
/// Expenses for ergonomic furniture of earlier years not yet deducted because of the yearly maximum or a year without the
/// condition (§ 16 Abs. 1 Z 7a EStG); the <see cref="MobiliarErgebnis.VortragInsFolgejahr"/> of the year before.
/// </param>
/// <param name="TelearbeitVereinbart">
/// From 2027: whether the work in the home rests on an agreement with the employer, the condition for deducting furniture.
/// Not used in years that count Telearbeitstage instead.
/// </param>
public sealed record VeranlagungGrundlagen(
    int Jahr,
    IReadOnlyList<VeranlagungLohnzettel> Lohnzettel,
    IReadOnlyList<VeranlagungPosition> Positionen,
    IReadOnlyList<VeranlagungArbeitsmittel> Arbeitsmittel,
    decimal MobiliarVortrag = 0m,
    bool TelearbeitVereinbart = false);

/// <summary>What a Lohnzettel is for: it decides the cases of a Pflichtveranlagung.</summary>
public enum BezugsArt
{
    /// <summary>Wages from an employer (an active employment; the Werbungskostenpauschale applies).</summary>
    Arbeitgeber,

    /// <summary>A pension.</summary>
    Pension,

    /// <summary>Krankengeld paid by a social insurance (§ 69 Abs. 2 EStG).</summary>
    Krankengeld,

    /// <summary>Other payments of § 69 Abs. 3, 5, 6, 7, 8 or 9 EStG, such as Insolvenz-Entgelt.</summary>
    SonstigeBezuegeNach69,

    /// <summary>
    /// Tax-free payments of the AMS such as Arbeitslosengeld (§ 3 Abs. 1 Z 5 lit. a EStG). They can raise the tax on the
    /// other income of the year (§ 3 Abs. 2 EStG), but are no case of a Pflichtveranlagung of their own.
    /// </summary>
    Arbeitslosengeld,
}

/// <summary>One Lohnzettel (L 16) of the year.</summary>
/// <param name="Stelle">A label of the paying body as the person knows it; two Lohnzettel of the same body carry the same label.</param>
/// <param name="Von">First day of the period of the Lohnzettel, within the year.</param>
/// <param name="Bis">Last day of the period, within the year.</param>
/// <param name="SteuerpflichtigeBezuege">Kennzahl 245: the taxable payments.</param>
/// <param name="AnrechenbareLohnsteuer">Kennzahl 260: the Lohnsteuer withheld that is credited.</param>
/// <param name="Telearbeitstage">The Telearbeitstage the employer reported (§ 26 Z 9 lit. a EStG, 2025 and 2026).</param>
/// <param name="TelearbeitspauschaleSteuerfrei">The Telearbeitspauschale the employer paid tax-free.</param>
/// <param name="Pendlerpauschale">The Pendlerpauschale the employer considered, for information.</param>
/// <param name="Pendlereuro">The Pendlereuro the employer considered, for information.</param>
public sealed record VeranlagungLohnzettel(
    string Stelle,
    BezugsArt Art,
    DateOnly Von,
    DateOnly Bis,
    decimal SteuerpflichtigeBezuege,
    decimal AnrechenbareLohnsteuer,
    int Telearbeitstage = 0,
    decimal TelearbeitspauschaleSteuerfrei = 0m,
    decimal Pendlerpauschale = 0m,
    decimal Pendlereuro = 0m);

/// <summary>What a position or a Wirtschaftsgut comes from (a Buchung, a Beleg, an Anlage), for the Herleitung.</summary>
/// <param name="Id">The identity of the source in the application.</param>
/// <param name="Bezeichnung">A short label to show, never a personal detail.</param>
public sealed record VeranlagungReferenz(Guid Id, string Bezeichnung);

/// <summary>
/// One amount of the year in one line: an expense paid in the year (§ 19 EStG), or for <see cref="VeranlagungZeile.Nebeneinkuenfte"/>
/// the income of a source besides the wage (a loss negative).
/// </summary>
/// <param name="Datum">The day it was paid or received, within the year.</param>
/// <param name="Betrag">The gross amount in euros with at most two decimals; negative for a refund.</param>
/// <param name="PrivatanteilProzent">The private share in percent (0 to 100), null for none; not allowed for Nebeneinkünfte.</param>
/// <param name="MitBeleg">Whether a Beleg proves it.</param>
public sealed record VeranlagungPosition(
    VeranlagungZeile Zeile,
    DateOnly Datum,
    decimal Betrag,
    VeranlagungReferenz Referenz,
    decimal? PrivatanteilProzent = null,
    bool MitBeleg = true);

/// <summary>
/// A piece of work equipment (digital, other or ergonomic furniture). Equipment up to the limit for geringwertige
/// Wirtschaftsgüter or with a useful life of one year is deducted in the year it is put into use; dearer equipment is depreciated
/// over its useful life (§ 16 Abs. 1 Z 8 EStG with § 7 and § 13 EStG) by the same plan as an Anlage
/// (<see cref="Abschreibungsplan"/>); furniture is never depreciated (§ 16 Abs. 1 Z 7a EStG) and counts in full in its year.
/// </summary>
/// <param name="Zeile"><see cref="VeranlagungZeile.DigitaleArbeitsmittel"/>, <see cref="VeranlagungZeile.Arbeitsmittel"/> or <see cref="VeranlagungZeile.ErgonomischesMobiliar"/>.</param>
/// <param name="Inbetriebnahme">The day it was bought and put into use.</param>
/// <param name="Anschaffungskosten">The gross cost in euros with at most two decimals (an employee deducts no Vorsteuer).</param>
/// <param name="NutzungsdauerJahre">The useful life in whole years.</param>
/// <param name="PrivatanteilProzent">The private share of its use in percent.</param>
/// <param name="Anfangsbestand">The book value at the end of an earlier year, when it was bought before it was recorded here.</param>
/// <param name="Abgangsdatum">The day it was sold or scrapped, if it was.</param>
/// <param name="MitBeleg">Whether a Beleg proves the purchase.</param>
public sealed record VeranlagungArbeitsmittel(
    VeranlagungZeile Zeile,
    VeranlagungReferenz Referenz,
    DateOnly Inbetriebnahme,
    decimal Anschaffungskosten,
    int NutzungsdauerJahre,
    decimal PrivatanteilProzent = 0m,
    Anfangsbestand? Anfangsbestand = null,
    DateOnly? Abgangsdatum = null,
    bool MitBeleg = true);
