namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Building blocks of the Arbeitnehmerveranlagung that several years share. Sources, all read on 2 and 3 December 2026:
/// <list type="bullet">
/// <item>Kennzahlen 2025 and 2026: BMF, „FinanzOnline / Softwarehersteller – Arbeitnehmerveranlagung 2025, Allgemeines“
/// (Stand 8 October 2025, https://www.bmf.gv.at/dam/jcr:d3ad1562-2905-4195-b08c-22f3780919fc/BMF_Allgemeines_Arbeitnehmerveranlagung_2025.pdf)
/// and „… 2026“ (Stand 7 October 2026, https://www.bmf.gv.at/dam/jcr:eb55cf73-a1a9-40d1-9398-9976eb867158/BMF_Allgemeines_Arbeitnehmerveranlagung_2026.pdf):
/// the same Kennzahlen in both years. The form for 2027 is not published.</item>
/// <item>What is entered and what is transmitted: BMF, Steuerbuch 2025 (https://www.bmf.gv.at/dam/jcr:0c40b589-5eef-44fa-88e5-e61f3ad6f3be/241218_Steuerbuch2025_DE_BF.pdf),
/// pages 77–82 (Sonderausgaben, transmission by the recipient), 106 (Telearbeit), 109 and 117 (Selbstbehalt) and 192–195
/// (filling in the L 1).</item>
/// <item>Werbungskostenpauschale 132 € and the lines without Anrechnung: § 16 Abs. 3 EStG (RIS,
/// https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&amp;Gesetzesnummer=10004570&amp;Paragraf=16, versions of
/// BGBl. I Nr. 144/2024, 97/2025 and 62/2026).</item>
/// <item>Kirchenbeitrag at most 600 € a year, Steuerberatung without a maximum: § 18 Abs. 1 Z 5 and 6 EStG in the version of
/// BGBl. I Nr. 113/2024, the latest through 2027 (RIS, Paragraf=18).</item>
/// <item>Selbstbehalt and the lines without one: § 34 Abs. 4 and 6 EStG (RIS, Paragraf=34).</item>
/// <item>Veranlagungsfreibetrag 730 €: § 39 Abs. 5 EStG in the version of BGBl. I Nr. 113/2024, the latest through 2027 (RIS, Paragraf=39).</item>
/// <item>Antragsveranlagung within five years: § 41 Abs. 2 EStG in every version 2025 to 2027 (RIS, Paragraf=41).</item>
/// <item>Deadlines end of April, end of June electronically: § 134 Abs. 1 BAO in the version of BGBl. I Nr. 113/2024 (RIS,
/// https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&amp;Gesetzesnummer=10003940&amp;Paragraf=134).</item>
/// </list>
/// </summary>
internal static class VeranlagungBausteine
{
    /// <summary>
    /// The lines of the L 1 and L 1d with the Kennzahlen of the forms 2025 and 2026. Digital work equipment is entered
    /// without the reduction by the Telearbeitspauschale (the tax office reduces it), furniture with the expenses of the year
    /// only (the tax office carries what exceeds 300 € itself). Kirchenbeitrag, domestic donations and voluntary continued
    /// insurance are transmitted by the recipient (§ 18 Abs. 8 EStG); 458 and 284 are only for a differing amount.
    /// </summary>
    public static IReadOnlyList<VeranlagungZeileRegel> ZeilenAb2025() =>
    [
        new(VeranlagungZeile.Berufsverbaende, "717", "Gewerkschaftsbeiträge, sonstige Beiträge zu Berufsverbänden und Interessenvertretungen", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.EintragenWennNichtImLohnzettel),
        new(VeranlagungZeile.ErgonomischesMobiliar, "158", "Ergonomisch geeignetes Mobiliar für Telearbeit", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen),
        new(VeranlagungZeile.Pflichtbeitraege, "274", "Pflichtbeiträge auf Grund einer geringfügigen Beschäftigung", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.EintragenWennNichtImLohnzettel),
        new(VeranlagungZeile.DigitaleArbeitsmittel, "169", "Digitale Arbeitsmittel", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Arbeitsmittel, "719", "Arbeitsmittel", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Fachliteratur, "720", "Fachliteratur", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Reisekosten, "721", "Beruflich veranlasste Reisekosten", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Fortbildung, "722", "Fortbildungs-, Ausbildungs- und Umschulungskosten", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Familienheimfahrten, "300", "Kosten für Familienheimfahrten", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.DoppelteHaushaltsfuehrung, "723", "Kosten für doppelte Haushaltsführung", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Arbeitszimmer, "159", "Arbeitszimmer", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.SonstigeWerbungskosten, "724", "Sonstige Werbungskosten", VeranlagungGruppe.Werbungskosten, VeranlagungErfassung.Eintragen, AufPauschaleAngerechnet: true),
        new(VeranlagungZeile.Kirchenbeitrag, "458", "Kirchenbeitrag", VeranlagungGruppe.Sonderausgaben, VeranlagungErfassung.AutomatischUebermittelt, Hoechstbetrag: 600m),
        new(VeranlagungZeile.Spenden, null, "Spenden an begünstigte Spendenempfänger im Inland", VeranlagungGruppe.Sonderausgaben, VeranlagungErfassung.AutomatischUebermittelt),
        new(VeranlagungZeile.FreiwilligeWeiterversicherung, "284", "Freiwillige Weiterversicherung und Nachkauf von Versicherungszeiten", VeranlagungGruppe.Sonderausgaben, VeranlagungErfassung.AutomatischUebermittelt),
        new(VeranlagungZeile.Steuerberatungskosten, "460", "Steuerberatungskosten", VeranlagungGruppe.Sonderausgaben, VeranlagungErfassung.Eintragen),
        new(VeranlagungZeile.RentenDauerndeLasten, "280", "Renten oder dauernde Lasten", VeranlagungGruppe.Sonderausgaben, VeranlagungErfassung.Eintragen),
        new(VeranlagungZeile.Krankheitskosten, "730", "Krankheitskosten (inklusive Zahnersatz)", VeranlagungGruppe.AussergewoehnlicheBelastungen, VeranlagungErfassung.Eintragen, MitSelbstbehalt: true),
        new(VeranlagungZeile.Begraebniskosten, "731", "Begräbniskosten", VeranlagungGruppe.AussergewoehnlicheBelastungen, VeranlagungErfassung.Eintragen, MitSelbstbehalt: true),
        new(VeranlagungZeile.Kurkosten, "734", "Kurkosten", VeranlagungGruppe.AussergewoehnlicheBelastungen, VeranlagungErfassung.Eintragen, MitSelbstbehalt: true),
        new(VeranlagungZeile.SonstigeAussergewoehnlicheBelastungen, "735", "Sonstige außergewöhnliche Belastungen", VeranlagungGruppe.AussergewoehnlicheBelastungen, VeranlagungErfassung.Eintragen, MitSelbstbehalt: true),
        new(VeranlagungZeile.Katastrophenschaeden, "475", "Katastrophenschäden", VeranlagungGruppe.AussergewoehnlicheBelastungen, VeranlagungErfassung.Eintragen),
        new(VeranlagungZeile.Nebeneinkuenfte, null, "Nebeneinkünfte ohne Lohnsteuerabzug", VeranlagungGruppe.Einkuenfte, VeranlagungErfassung.AndereErklaerung),
    ];

    /// <summary>The Werbungskostenpauschale of § 16 Abs. 3 EStG, unchanged 2025 to 2027.</summary>
    public const decimal Werbungskostenpauschale = 132m;

    /// <summary>The Veranlagungsfreibetrag of § 39 Abs. 5 EStG, unchanged 2025 to 2027.</summary>
    public static Veranlagungsfreibetrag Freibetrag() => new(730m);

    /// <summary>Five years for an Antragsveranlagung (§ 41 Abs. 2 EStG).</summary>
    public static VeranlagungFristen Fristen() => new(AntragsfristJahre: 5);

    /// <summary>
    /// § 26 Z 9 lit. a EStG in the versions of 2025 and 2026 (BGBl. I Nr. 144/2024 and 97/2025; the version from 17 October 2026,
    /// BGBl. I Nr. 88/2026, leaves Z 9 unchanged): up to 3 € per Telearbeitstag, at most 100 days a year.
    /// </summary>
    public static TelearbeitRegel Telearbeit2025() => new(BetragJeTag: 3m, HoechstTage: 100);

    /// <summary>
    /// § 16 Abs. 1 Z 7a lit. a EStG in the versions of 2025 and 2026: up to 300 € a year, when the person worked at least 26
    /// Telearbeitstage of § 26 Z 9 lit. a EStG in the year.
    /// </summary>
    public static MobiliarRegel Mobiliar2025() => new(Hoechstbetrag: 300m, MindestTelearbeitstage: 26, VereinbarungErforderlich: false);

    /// <summary>
    /// § 16 Abs. 1 Z 7a EStG in the version of the Budgetbegleitgesetz 2027–2028 (BGBl. I Nr. 62/2026, first for the Veranlagung
    /// 2027 by § 124b Z 497 EStG): up to 300 € a year, when the work in the home rests on an agreement with the employer; no
    /// number of days.
    /// </summary>
    public static MobiliarRegel Mobiliar2027() => new(Hoechstbetrag: 300m, MindestTelearbeitstage: null, VereinbarungErforderlich: true);
}
