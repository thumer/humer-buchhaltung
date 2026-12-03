using HumerBuchhaltung.Domain.Anlagen;
using static HumerBuchhaltung.Domain.Regelwerk.RegelwerkBausteine;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Rules of the Veranlagungsjahr 2027, built on 1 December 2026 from the law in force on 1 January 2027 as the RIS shows it
/// then, the Bundesgesetzblatt 2026 and the BMF. Every value is that of 2026; what was checked:
/// <list type="bullet">
/// <item>Umsatzsteuer: 20 %, 10 %, 13 % and, since 1 July 2026, 4,9 % for listed foods (§ 10 UStG in the version of BGBl. I
/// Nr. 37/2026; no version from 2027). The keys are those of 2026. The 4,9 % rate (Kennzahlen 124 and 125 of the U 30 since
/// 7/2026) is not modelled: neither Mandant sells such goods, and a purchase at 4,9 % is not expected; Steuerberater: say if
/// one occurs. Innergemeinschaftlicher Erwerb at 20 % as before („IGE20“).</item>
/// <item>The form U 30 for 2027 is not published yet (1 December 2026): the Kennzahlen are those of the form 2026, marked as
/// provisional (<see cref="Jahresregelwerk.Vorlaeufig"/>). Due date and quarterly period unchanged (§ 21 Abs. 1 and 2 UStG
/// in the version from 1 January 2027, BGBl. I Nr. 97/2025: the 15th of the second following month, quarterly up to
/// 100.000 € turnover of the year before; moved past weekends and holidays by § 210 Abs. 3 BAO).</item>
/// <item>Eigenverbrauch of PV electricity as in 2026: „EVohneUSt“ or „EVUSt20“, a stated choice for the Steuerberater.</item>
/// <item>Kilometergeld unchanged: 0,50 € per km, 0,15 € per passenger and km (§ 10 Reisegebührenvorschrift 1955 in the
/// version from 1 July 2025, BGBl. I Nr. 26/2025; no later version), at most 30.000 km a year (Kilometergeldverordnung,
/// BGBl. II Nr. 289/2024, unchanged).</item>
/// <item>Abschreibung unchanged (§ 7 EStG in the version from 25 July 2020; <see cref="Abschreibungsregeln.Standard"/>).</item>
/// <item>Geringwertige Wirtschaftsgüter: 1.000 € (§ 13 EStG in the version from 1 January 2023; no later version).</item>
/// <item>Grundfreibetrag: 15 % of a profit up to 33.000 €, at most 4.950 € (§ 10 Abs. 1 Z 3 EStG in the version from
/// 1 January 2027, BGBl. I Nr. 62/2026). The Budgetbegleitgesetz 2027–2028 limits only the investment-based Gewinnfreibetrag
/// to real investments (Wertpapiere no longer, for business years starting 2027 to 2029); that part is not modelled.</item>
/// <item>The Abgabenänderungsgesetz 2026 (723 d.B., passed by the Finanzausschuss on 24 November 2026, not published yet)
/// assigns income from a PV plant of minor importance to another source of income (§ 32 Abs. 5 EStG, from 2027) and raises
/// the limit of the Touristenexport; neither touches a value here. The PV-Firma runs the PV plants as its business.</item>
/// <item>On the stage-2 branch the year also needs <c>KU()</c> among the keys and <c>RechnungenAb2025()</c>: § 6 Abs. 1 Z 27
/// UStG (55.000 € gross, 10 % tolerance) and § 11 Abs. 1 Z 3 lit. b and Abs. 6 UStG (10.000 €, 400 €) have no version from
/// 2027.</item>
/// </list>
/// </summary>
internal static class Regelwerk2027
{
    public static Jahresregelwerk Create() => new(
        2027,
        [USt20(), USt10(), RC(), KU(), EigenverbrauchOhneUmsatzsteuer(), EigenverbrauchMitUmsatzsteuer(), VSt20(), VSt10(), VSt0(), IGE20()],
        new UvaFormular([Kz000(), Kz001(), Kz021(), Kz022(), Kz029(), Kz070(), Kz072(), Kz060(), Kz065(), Kz067(), Kz090(), Kz095()]),
        new EinnahmenAusgabenGliederung(Auswertungszeilen()),
        NichtAnsetzbareKostenarten(),
        new Kilometergeld(ratePerKm: 0.50m, mitfahrerSurchargePerKm: 0.15m, maxKmPerJahr: 30_000),
        Abschreibungsregeln.Standard,
        new GeringwertigeWirtschaftsgueter(grenze: 1_000m),
        new GrundfreibetragRegel(Prozent: 15m, HoechstBemessungsgrundlage: 33_000m),
        RechnungenAb2025())
    {
        // § 4 Abs. 1 Z 7 GSVG: the Geringfügigkeitsgrenze 2027 stays at 551,10 € by the Budgetbegleitgesetz 2027–2028 as
        // announced (KPMG, Forvis Mazars, October 2026), but the values of 2027 were not published in the Bundesgesetzblatt by
        // 1 December 2026, and the SVS lists no value for 2027 yet: carried forward from 2026 as provisional.
        GsvgAusnahme = new(Einkuenfte: 6_613.20m, Umsatz: 55_000m),
        Vorlaeufig =
        [
            new VorlaeufigerPunkt(
                RegelwerkBereich.Uva,
                "Regelwerk 2027 vorläufig: Das Formular U 30 für 2027 ist noch nicht veröffentlicht (Stand 1. Dezember 2026). Die Kennzahlen folgen dem Formular 2026; bitte vor der ersten Meldung 2027 mit FinanzOnline vergleichen."),
            new VorlaeufigerPunkt(
                RegelwerkBereich.Sozialversicherung,
                "Einkunftsgrenze 2027 vorläufig: Die Geringfügigkeitsgrenze 2027 ist noch nicht kundgemacht (Stand 1. Dezember 2026). Verwendet wird der Wert von 2026, 6.613,20 € im Jahr (12 × 551,10 €); angekündigt ist, dass er gleich bleibt. Bitte mit dem Wert der SVS vergleichen."),
            new VorlaeufigerPunkt(
                RegelwerkBereich.Veranlagung,
                "Arbeitnehmerveranlagung 2027 vorläufig: Das Formular L 1 für 2027 ist noch nicht veröffentlicht (Stand 3. Dezember 2026). Die Kennzahlen folgen dem Formular 2026; bitte vor dem Ausfüllen mit FinanzOnline vergleichen."),
        ],
        Veranlagung = Veranlagung(),
    };

    /// <summary>
    /// The Arbeitnehmerveranlagung 2027 (sources in <see cref="VeranlagungBausteine"/>), checked on 3 December 2026:
    /// <list type="bullet">
    /// <item>The form L 1 for 2027 is not published: the Kennzahlen are those of 2026, marked as provisional.</item>
    /// <item>No Telearbeitspauschale: the Budgetbegleitgesetz 2027–2028 (BGBl. I Nr. 62/2026, published 29 July 2026, first
    /// for the Veranlagung 2027 by § 124b Z 497 EStG) limits § 26 Z 9 EStG to digital equipment the employer provides,
    /// deletes the reduction of digital work equipment in § 16 Abs. 1 Z 7 and the difference of § 16 Abs. 1 Z 7a lit. b EStG,
    /// and repeals § 41 Abs. 1 Z 12 lit. f EStG.</item>
    /// <item>Ergonomic furniture up to 300 € a year when the work in the home rests on an agreement with the employer, without
    /// a number of days; the excess is carried forward as before (§ 16 Abs. 1 Z 7a EStG in the new version).</item>
    /// <item>Pflichtveranlagung: § 41 Abs. 1 Z 1, 2 and 10 EStG in the version from 1 January 2027 (BGBl. I Nr. 88/2026);
    /// a declaration is due when the Einkommen exceeds 15 104 € (§ 42 Abs. 1 Z 3 EStG, amount for 2027 by
    /// BGBl. II Nr. 260/2026).</item>
    /// <item>Werbungskostenpauschale, Kirchenbeitrag, Veranlagungsfreibetrag and deadlines unchanged (§ 16 Abs. 3, § 18,
    /// § 39 Abs. 5, § 41 Abs. 2 EStG, § 134 BAO: no version for 2027 that changes them).</item>
    /// </list>
    /// </summary>
    private static Veranlagungsregeln Veranlagung() => new(
        VeranlagungBausteine.ZeilenAb2025(),
        VeranlagungBausteine.Werbungskostenpauschale,
        telearbeit: null,
        VeranlagungBausteine.Mobiliar2027(),
        VeranlagungBausteine.Freibetrag(),
        erklaerungsgrenze: 15_104m,
        [
            new(PflichtveranlagungGrund.Nebeneinkuenfte, "§ 41 Abs. 1 Z 1 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.BezuegeNach69, "§ 41 Abs. 1 Z 10 EStG", ErklaerungspflichtUeberGrenze: false),
        ],
        VeranlagungBausteine.Fristen());
}
