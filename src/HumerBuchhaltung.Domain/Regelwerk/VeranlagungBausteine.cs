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
/// https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&amp;Gesetzesnummer=10003940&amp;Paragraf=134), valid from
/// 20 July 2024 and so for the declaration 2024 (RIS, FassungVom=2025-04-30).</item>
/// <item>The year 2024, read on 3 December 2026: the RIS in the versions valid in 2024 (FassungVom=2024-06-30 and
/// FassungVom=2024-12-31 of § 16, 18, 26, 39, 41, 42 and 124b EStG) and the BMF documents for software makers 2024, named at
/// each value below.</item>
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

    /// <summary>
    /// The lines of the L 1 2024: the Kennzahlen of 2025, and the line 158 still „für Homeoffice“. BMF, „FinanzOnline /
    /// Softwarehersteller – ArbeitnehmerInnenveranlagung 2024, Allgemeines“ (Stand 2 October 2024,
    /// https://www.bmf.gv.at/dam/jcr:59b21231-3da6-4437-9ce0-41f8896ebad5/BMF_Allgemeines_Arbeitnehmerveranlagung_2024.2024-10-02-11-15-44.pdf:
    /// KZ 158 „Gesamte Ausgaben für ergonomisch geeignetes Mobiliar für Homeoffice“) and the XSD of the same day
    /// (https://www.bmf.gv.at/dam/jcr:2b483742-3726-4b40-93f9-fac621c6e48d/BMF_XSD_Schema_Arbeitnehmerveranlagung_2024.2024-10-02-11-15-44.xsd):
    /// every Kennzahl of <see cref="ZeilenAb2025"/> exists in 2024 with the same meaning. The form L 1 2024 as printed in the
    /// BMF Steuerbuch 2025 (https://www.bmf.gv.at/dam/jcr:060eafef-ba40-43e1-bce2-ac046673681c/250506_Steuerbuch2025_DE_BF.2025-05-07-15-40-48.pdf,
    /// „L 1, Seite 3, Version vom 04.10.2024“) enters 169 „ohne Kürzung um ein allfälliges Homeoffice-Pauschale“. Kirchenbeitrag
    /// at most 600 € already for 2024 (§ 18 Abs. 1 Z 5 EStG in the version of BGBl. I Nr. 12/2024, first for the Veranlagung
    /// 2024 by § 124b Z 448 EStG; RIS, Paragraf=18, FassungVom=2024-06-30).
    /// </summary>
    public static IReadOnlyList<VeranlagungZeileRegel> Zeilen2024() =>
    [
        .. ZeilenAb2025().Select(regel => regel.Zeile == VeranlagungZeile.ErgonomischesMobiliar
            ? regel with { Name = "Ergonomisch geeignetes Mobiliar für Homeoffice" }
            : regel),
    ];

    /// <summary>
    /// The Werbungskostenpauschale of § 16 Abs. 3 EStG, unchanged 2024 to 2027 (for 2024: RIS, Paragraf=16, FassungVom=2024-06-30,
    /// version of BGBl. I Nr. 153/2023, and FassungVom=2024-12-31, version of BGBl. I Nr. 144/2024).
    /// </summary>
    public const decimal Werbungskostenpauschale = 132m;

    /// <summary>
    /// The Veranlagungsfreibetrag, unchanged 2024 to 2027: 730 €, less what the other income exceeds 730 €. For 2024 it stood
    /// in § 41 Abs. 3 EStG up to 19 July 2024 (version of BGBl. I Nr. 200/2023, RIS, Paragraf=41, FassungVom=2024-06-30) and
    /// with the same content in § 39 Abs. 5 EStG from 20 July 2024 (BGBl. I Nr. 113/2024, RIS, Paragraf=39,
    /// FassungVom=2024-12-31), which § 124b Z 460 EStG applies to every case not yet finally assessed, so to 2024.
    /// </summary>
    public static Veranlagungsfreibetrag Freibetrag() => new(730m);

    /// <summary>
    /// Five years for an Antragsveranlagung (§ 41 Abs. 2 EStG; in 2024 in the version of BGBl. I Nr. 200/2023, unchanged in
    /// substance by BGBl. I Nr. 144/2024).
    /// </summary>
    public static VeranlagungFristen Fristen() => new(AntragsfristJahre: 5);

    /// <summary>
    /// § 26 Z 9 lit. a EStG in the versions valid in 2024 (BGBl. I Nr. 108/2022, valid 20 July 2022 to 9 October 2024, RIS,
    /// Paragraf=26, FassungVom=2024-06-30; BGBl. I Nr. 144/2024, valid 10 October to 31 December 2024, FassungVom=2024-12-31,
    /// the same wording): „Das Homeoffice-Pauschale beträgt bis zu drei Euro pro Tag“ for a day worked „ausschließlich in der
    /// Wohnung“ on an agreement with the employer, „für höchstens 100 Tage im Kalenderjahr“. The amounts are those of 2025;
    /// the law and the forms say „Homeoffice“ (renamed to Telearbeit from the Veranlagung 2025 by BGBl. I Nr. 110/2024,
    /// § 124b Z 453 EStG). § 124b Z 373 EStG (BGBl. I Nr. 52/2021) applies the rule from 1 January 2021 without an end date.
    /// </summary>
    public static TelearbeitRegel Telearbeit2024() => new(BetragJeTag: 3m, HoechstTage: 100) { Begriffe = TelearbeitBegriffe.Homeoffice };

    /// <summary>
    /// § 16 Abs. 1 Z 7a lit. a EStG in the versions valid in 2024 (BGBl. I Nr. 153/2023 and 144/2024; RIS, Paragraf=16,
    /// FassungVom=2024-06-30 and 2024-12-31): up to 300 € a calendar year „wenn der Arbeitnehmer zumindest 26
    /// Homeoffice-Tage“ worked; the excess „ab dem Folgejahr“ within the maximum. Digital work equipment is reduced by the
    /// Homeoffice-Pauschale and the difference of lit. b (Z 7). § 124b Z 374 EStG applies the rule from the Veranlagung 2020
    /// without an end date. The same rule as 2025 with the 26 days named Homeoffice-Tage.
    /// </summary>
    public static MobiliarRegel Mobiliar2024() => new(Hoechstbetrag: 300m, MindestTelearbeitstage: 26, VereinbarungErforderlich: false);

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
