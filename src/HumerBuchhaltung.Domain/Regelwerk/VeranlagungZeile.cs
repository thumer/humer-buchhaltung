namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// A line of the Arbeitnehmerveranlagung (form L 1 and its supplement L 1d) that the application collects amounts for. The
/// names are stable codes; the Kennzahl of a line hangs on the year (<see cref="VeranlagungZeileRegel.Kennzahl"/>). Children
/// and the Familienbonus (L 1k) and income from capital (E 1kv) are not part of this list.
/// </summary>
public enum VeranlagungZeile
{
    /// <summary>Digital work equipment such as a computer, a tablet or software (§ 16 Abs. 1 Z 7 EStG).</summary>
    DigitaleArbeitsmittel,

    /// <summary>Ergonomically suitable furniture for working at home (§ 16 Abs. 1 Z 7a lit. a EStG).</summary>
    ErgonomischesMobiliar,

    /// <summary>Other work equipment such as tools or work clothing (§ 16 Abs. 1 Z 7 EStG).</summary>
    Arbeitsmittel,

    /// <summary>Professional literature.</summary>
    Fachliteratur,

    /// <summary>Travel for work (§ 16 Abs. 1 Z 9 EStG).</summary>
    Reisekosten,

    /// <summary>Further and vocational training and retraining (§ 16 Abs. 1 Z 10 EStG).</summary>
    Fortbildung,

    /// <summary>Journeys home to the family when keeping a second household.</summary>
    Familienheimfahrten,

    /// <summary>Keeping a second household for work.</summary>
    DoppelteHaushaltsfuehrung,

    /// <summary>A room used only for work inside the home (§ 20 Abs. 1 Z 2 lit. d EStG).</summary>
    Arbeitszimmer,

    /// <summary>Werbungskosten that belong to no other line.</summary>
    SonstigeWerbungskosten,

    /// <summary>Union fees and other contributions to professional associations and representations (§ 16 Abs. 1 Z 3 EStG).</summary>
    Berufsverbaende,

    /// <summary>Compulsory insurance contributions because of a marginal employment (§ 16 Abs. 1 Z 4 EStG).</summary>
    Pflichtbeitraege,

    /// <summary>Contributions to a church or religious society in Austria (§ 18 Abs. 1 Z 5 EStG).</summary>
    Kirchenbeitrag,

    /// <summary>Donations to beneficiary organisations in Austria (§ 18 Abs. 1 Z 7 EStG).</summary>
    Spenden,

    /// <summary>Voluntary continued insurance and purchase of insurance periods (§ 18 Abs. 1 Z 1a EStG).</summary>
    FreiwilligeWeiterversicherung,

    /// <summary>Fees of a tax adviser (§ 18 Abs. 1 Z 6 EStG).</summary>
    Steuerberatungskosten,

    /// <summary>Annuities and permanent burdens (§ 18 Abs. 1 Z 1 EStG).</summary>
    RentenDauerndeLasten,

    /// <summary>Costs of illness including dentures (§ 34 EStG, with Selbstbehalt).</summary>
    Krankheitskosten,

    /// <summary>Funeral costs (§ 34 EStG, with Selbstbehalt).</summary>
    Begraebniskosten,

    /// <summary>Costs of a cure (§ 34 EStG, with Selbstbehalt).</summary>
    Kurkosten,

    /// <summary>Other außergewöhnliche Belastungen with Selbstbehalt (§ 34 EStG).</summary>
    SonstigeAussergewoehnlicheBelastungen,

    /// <summary>Removing damage from a natural disaster (§ 34 Abs. 6 EStG, without Selbstbehalt).</summary>
    Katastrophenschaeden,

    /// <summary>
    /// Income besides the wage on which no Lohnsteuer was withheld (Nebeneinkünfte); the form E 1 declares it, not the L 1.
    /// The Veranlagungsfreibetrag (§ 39 Abs. 5 EStG) and the Pflichtveranlagung (§ 41 Abs. 1 Z 1 EStG) depend on it.
    /// </summary>
    Nebeneinkuenfte,
}

/// <summary>The part of the Veranlagung a line belongs to.</summary>
public enum VeranlagungGruppe
{
    Werbungskosten,
    Sonderausgaben,
    AussergewoehnlicheBelastungen,
    Einkuenfte,
}

/// <summary>How the amount of a line reaches the tax office.</summary>
public enum VeranlagungErfassung
{
    /// <summary>The person enters the amount in the Kennzahl of the line.</summary>
    Eintragen,

    /// <summary>
    /// The recipient transmits the amount to the tax office (§ 18 Abs. 8 EStG); the Kennzahl is only for an amount that
    /// differs from the transmitted one. Domestic donations have no Kennzahl at all.
    /// </summary>
    AutomatischUebermittelt,

    /// <summary>Entered only as far as the employer did not already deduct it on the Lohnzettel.</summary>
    EintragenWennNichtImLohnzettel,

    /// <summary>Not a line of the L 1: the amount belongs into another form (the E 1 for Nebeneinkünfte).</summary>
    AndereErklaerung,
}

/// <summary>
/// One line of the Veranlagung in one year: its Kennzahl, its name on the form, its group and how it is treated.
/// </summary>
/// <param name="Kennzahl">The Kennzahl of the form of the year; null when the line has none (domestic donations, Nebeneinkünfte).</param>
/// <param name="Name">The name of the line in German, as the form calls it.</param>
/// <param name="AufPauschaleAngerechnet">
/// Whether the line counts against the Werbungskostenpauschale (§ 16 Abs. 3 EStG); lines without are deducted in addition to it.
/// Only Werbungskosten lines can be true.
/// </param>
/// <param name="Hoechstbetrag">A fixed yearly maximum of the line (Kirchenbeitrag 600 €), null when there is none.</param>
/// <param name="MitSelbstbehalt">
/// Whether the line is reduced by the Selbstbehalt of § 34 Abs. 4 EStG, which depends on the Einkommen and is not calculated
/// here; the tax office deducts it.
/// </param>
public sealed record VeranlagungZeileRegel(
    VeranlagungZeile Zeile,
    string? Kennzahl,
    string Name,
    VeranlagungGruppe Gruppe,
    VeranlagungErfassung Erfassung,
    bool AufPauschaleAngerechnet = false,
    decimal? Hoechstbetrag = null,
    bool MitSelbstbehalt = false);
