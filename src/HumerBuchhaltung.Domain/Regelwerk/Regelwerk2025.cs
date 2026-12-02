using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Regelwerk.RegelwerkBausteine;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Rules of the Veranlagungsjahr 2025.
/// <list type="bullet">
/// <item>Rates 20 % and 10 % (§ 10 UStG). Nullsteuersatz for Photovoltaikmodule (§ 28 Abs. 62 UStG, „USt0“): as far as
/// known only for supplies up to 31 March 2025, ended early by the Budgetsanierungsmaßnahmengesetz 2025. Steuerberater:
/// confirm the end date and the Kennzahl besides 000 for such a supply; this rule set puts it into 000 only.</item>
/// <item>Eigenverbrauch of PV electricity: „EVohneUSt“ for the stated choice without Umsatzsteuer (outside the UVA), the
/// taxable choice with „EVUSt20“ into Kennzahl 001 and 022 (<see cref="RegelwerkBausteine.EigenverbrauchMitUmsatzsteuer"/>); both only on
/// Kategorien of the line „Eigenverbrauch“. Steuerberater: decide which applies.</item>
/// <item>Kilometergeld: 0,50 € per km for a car and 0,15 € per passenger and km since 1 January 2025, at most 30.000 km
/// a year (§ 26 Z 4 EStG). Steuerberater: confirm the passenger surcharge as a Betriebsausgabe of the partners.</item>
/// <item>Abschreibung by today's rules (<see cref="Abschreibungsregeln.Standard"/>): Halbjahresregel of § 7 Abs. 2 EStG
/// in the first year and, mirrored, in the year of an Abgang.</item>
/// <item>Geringwertige Wirtschaftsgüter up to 1.000 € (§ 13 EStG, since 2023).</item>
/// <item>Innergemeinschaftlicher Erwerb at 20 % („IGE20“): the base into Kennzahl 070 and 072, the Erwerbsteuer beside 072
/// and as Vorsteuer into 065 (Art. 1, 3 and 12 Binnenmarktregelung). 10 % and 13 % (073, 008) are not modelled.</item>
/// <item>Grundfreibetrag: 15 % of a profit up to 33.000 €, at most 4.950 € (§ 10 Abs. 1 Z 2 EStG; the base was raised from
/// 30.000 € to 33.000 € from 2024).</item>
/// <item>Kleinunternehmerregelung new from 2025: 55.000 € gross with a tolerance of 10 % (§ 6 Abs. 1 Z 27 UStG, UStR 2000
/// Rz 994–999); invoices up to 400 € gross as Kleinbetragsrechnung, the recipient's UID above 10.000 € gross
/// (<see cref="RegelwerkBausteine.RechnungenAb2025"/>). The income of a Kleinunternehmer carries „KU“.</item>
/// </list>
/// </summary>
internal static class Regelwerk2025
{
    public static Jahresregelwerk Create() => new(
        2025,
        [
            USt20(),
            USt10(),
            new Steuerschluessel(
                "USt0",
                KategorieKind.Einnahme,
                0m,
                "0 % USt (Photovoltaikmodule)",
                "Nullsteuersatz für Lieferung und Installation von Photovoltaikmodulen bis 35 kWp; galt nur bis 31. März 2025.",
                [new("000", UvaQuelle.Net)]),
            RC(),
            KU(),
            EigenverbrauchOhneUmsatzsteuer(), EigenverbrauchMitUmsatzsteuer(),
            VSt20(),
            VSt10(),
            VSt0(),
            IGE20(),
        ],
        new UvaFormular([Kz000(), Kz001(), Kz021(), Kz022(), Kz029(), Kz070(), Kz072(), Kz060(), Kz065(), Kz067(), Kz090(), Kz095()]),
        new EinnahmenAusgabenGliederung(Auswertungszeilen()),
        NichtAnsetzbareKostenarten(),
        new Kilometergeld(ratePerKm: 0.50m, mitfahrerSurchargePerKm: 0.15m, maxKmPerJahr: 30_000),
        Abschreibungsregeln.Standard,
        new GeringwertigeWirtschaftsgueter(grenze: 1_000m),
        new GrundfreibetragRegel(Prozent: 15m, HoechstBemessungsgrundlage: 33_000m),
        RechnungenAb2025())
    {
        // § 4 Abs. 1 Z 7 GSVG: twelve times the Geringfügigkeitsgrenze 2025 (551,10 €), and the Umsatzgrenze of § 6 Abs. 1 Z 27
        // UStG (55.000 € since 2025); values as the SVS lists them for 2025.
        GsvgAusnahme = new(Einkuenfte: 6_613.20m, Umsatz: 55_000m),
        Veranlagung = Veranlagung(),
    };

    /// <summary>
    /// The Arbeitnehmerveranlagung 2025 (sources in <see cref="VeranlagungBausteine"/>):
    /// <list type="bullet">
    /// <item>Kennzahlen of the form L 1 2025 (BMF, Softwarehersteller, Stand 8 October 2025).</item>
    /// <item>Telearbeitspauschale 3 € per day, at most 100 days (§ 26 Z 9 lit. a EStG, BGBl. I Nr. 144/2024); digital work
    /// equipment is reduced by it and by the difference deducted as Werbungskosten (§ 16 Abs. 1 Z 7 and Z 7a lit. b EStG).</item>
    /// <item>Ergonomic furniture up to 300 € a year with at least 26 Telearbeitstage, the excess carried forward (§ 16 Abs. 1 Z 7a
    /// lit. a EStG).</item>
    /// <item>Pflichtveranlagung: § 41 Abs. 1 Z 1, 2, 3 and 13 EStG in the version valid 1 January to 23 December 2025
    /// (BGBl. I Nr. 144/2024); a declaration is due when the Einkommen exceeds 14 517 € in the cases of Z 1, 2, 5, 6, 7 and 12 to 18
    /// (§ 42 Abs. 1 Z 3 EStG in the same version, RIS Paragraf=42, FassungVom=30.06.2025).</item>
    /// </list>
    /// </summary>
    private static Veranlagungsregeln Veranlagung() => new(
        VeranlagungBausteine.ZeilenAb2025(),
        VeranlagungBausteine.Werbungskostenpauschale,
        VeranlagungBausteine.Telearbeit2025(),
        VeranlagungBausteine.Mobiliar2025(),
        VeranlagungBausteine.Freibetrag(),
        erklaerungsgrenze: 14_517m,
        [
            new(PflichtveranlagungGrund.Nebeneinkuenfte, "§ 41 Abs. 1 Z 1 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.BezuegeNach69, "§ 41 Abs. 1 Z 3 EStG", ErklaerungspflichtUeberGrenze: false),
            new(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, "§ 41 Abs. 1 Z 13 EStG", ErklaerungspflichtUeberGrenze: true),
        ],
        VeranlagungBausteine.Fristen());
}
