using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Regelwerk.RegelwerkBausteine;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Rules of the Veranlagungsjahr 2024, built on 3 December 2026 so that the Arbeitnehmerveranlagung 2024 can be entered and
/// compared with its Bescheid. The year opens for every Mandant; the business books of this application start with 2026 (the
/// Anlagen are taken over with their book value of 31 December 2025), so its business rules matter only for a look back.
/// Every value read in the RIS in the version valid in 2024 (NormDokument.wxe with FassungVom=2024-06-30, checked against
/// FassungVom=2024-12-31) or at the BMF and the SVS on 3 December 2026:
/// <list type="bullet">
/// <item>Rates 20 % and 10 % as in 2025 (§ 10 UStG). Nullsteuersatz for Photovoltaikmodule („USt0“) for supplies „nach dem
/// 31. Dezember 2023 und vor dem 1. Jänner 2026“ up to 35 kWp (§ 28 Abs. 62 UStG in the version of BGBl. I Nr. 201/2023, the
/// same at FassungVom=2024-12-31), so for the whole of 2024. Unlike 2025 the key feeds Kennzahl 000 and 015, as the BMF says
/// (<see cref="RegelwerkBausteine.Kz015"/>).</item>
/// <item>The U 30 2024 (BMF, https://formulare.bmf.gv.at/service/formulare/inter-Steuern/pdfs/2024/U30.pdf, „U 30-PDF-2024“,
/// pages „Version vom 30.06.2023“; Ausfüllhilfe U 30a 2024, „Version vom 14.04.2023“) has every Kennzahl of the form 2025:
/// 000, 001, 021, 022, 029, 070, 072, 060, 065, 067, 090, 095, with the same meaning; and 015 for the Nullsteuersatz. Due date and
/// quarterly period as in 2025 (§ 21 Abs. 1 and 2 UStG in the version of BGBl. I Nr. 103/2019, valid 1 January 2020 to
/// 31 December 2024: the 15th of the second following month, quarterly up to 100.000 € turnover of the year before).</item>
/// <item>Eigenverbrauch of PV electricity as in 2025: „EVohneUSt“ or „EVUSt20“, a stated choice for the Steuerberater.</item>
/// <item>Kilometergeld 0,42 € per km for a car and 0,05 € per passenger and km (§ 10 Abs. 3 and 4 Reisegebührenvorschrift
/// 1955 in the version of BGBl. I Nr. 205/2022, valid 1 January 2023 to 31 December 2024; RIS, Gesetzesnummer=10008156,
/// Paragraf=10, FassungVom=2024-06-30), at most 30.000 km a year (BMF, Steuerbuch 2025 for the Veranlagung 2024,
/// https://www.bmf.gv.at/dam/jcr:060eafef-ba40-43e1-bce2-ac046673681c/250506_Steuerbuch2025_DE_BF.2025-05-07-15-40-48.pdf:
/// „Das Pkw-Kilometergeld kann für höchstens 30.000 Kilometer jährlich lohnsteuerfrei ausbezahlt werden“, without a change
/// marked „ab 2025“; BMF, Kilometergeld, table „bis 31. Dezember 2024“).</item>
/// <item>Abschreibung by today's rules (<see cref="Abschreibungsregeln.Standard"/>, § 7 EStG in the version from 25 July 2020).</item>
/// <item>Geringwertige Wirtschaftsgüter up to 1.000 € (§ 13 EStG in the version of BGBl. I Nr. 10/2022, from 1 January 2023;
/// RIS, Paragraf=13, FassungVom=2024-06-30).</item>
/// <item>Grundfreibetrag: 15 % „für die ersten 33 000 Euro“, at most 4 950 € (§ 10 Abs. 1 EStG in the version of BGBl. I
/// Nr. 153/2023; RIS, Paragraf=10, FassungVom=2024-06-30 and 2024-12-31), first for business years beginning after
/// 31 December 2023 (§ 124b Z 438 EStG).</item>
/// <item>Outgoing invoices: Kleinbetragsrechnung up to 400 €, the recipient's UID above 10.000 € (<see cref="RegelwerkBausteine.Rechnungen2024"/>).
/// The Kleinunternehmerregelung of 2024 (35.000 € net with a tolerance once in five years, exceeded means the whole year
/// taxable; § 6 Abs. 1 Z 27 UStG in the versions of BGBl. I Nr. 110/2023 and 113/2024; usp.gv.at, Kleinunternehmen, updated
/// 1 January 2026) does not fit <see cref="Kleinunternehmerregel"/> and is not modelled: no counter for 2024, no invoice of a
/// Kleinunternehmer dated 2024. „KU“ stays among the keys, so that an income of a Kleinunternehmer can be booked.</item>
/// <item>No limits of the GSVG exemption (<see cref="Jahresregelwerk.GsvgAusnahme"/> is null): for 2024 they were twelve times
/// 518,44 € (6.221,28 €) and the Umsatzgrenze of § 6 Abs. 1 Z 27 UStG, 35.000 € net (§ 4 Abs. 1 Z 7 GSVG in the version of
/// BGBl. I Nr. 100/2018; SVS, https://www.svs.at/cdscontent/?contentid=10007.846813&amp;portal=svsportal: „2024 | EUR 6.221,28“,
/// „in den Jahren 2020 bis 2024 35.000 €“). The turnover side would need the net turnover the application does not count.</item>
/// </list>
/// </summary>
internal static class Regelwerk2024
{
    public static Jahresregelwerk Create() => new(
        2024,
        [
            USt20(),
            USt10(),
            new Steuerschluessel(
                "USt0",
                KategorieKind.Einnahme,
                0m,
                "0 % USt (Photovoltaikmodule)",
                "Nullsteuersatz für Lieferung und Installation von Photovoltaikmodulen bis 35 kWp; galt 2024 das ganze Jahr.",
                [new("000", UvaQuelle.Net), new("015", UvaQuelle.Net)]),
            RC(),
            KU(),
            EigenverbrauchOhneUmsatzsteuer(), EigenverbrauchMitUmsatzsteuer(),
            VSt20(),
            VSt10(),
            VSt0(),
            IGE20(),
        ],
        new UvaFormular([Kz000(), Kz001(), Kz021(), Kz015(), Kz022(), Kz029(), Kz070(), Kz072(), Kz060(), Kz065(), Kz067(), Kz090(), Kz095()]),
        new EinnahmenAusgabenGliederung(Auswertungszeilen()),
        NichtAnsetzbareKostenarten(),
        new Kilometergeld(ratePerKm: 0.42m, mitfahrerSurchargePerKm: 0.05m, maxKmPerJahr: 30_000),
        Abschreibungsregeln.Standard,
        new GeringwertigeWirtschaftsgueter(grenze: 1_000m),
        new GrundfreibetragRegel(Prozent: 15m, HoechstBemessungsgrundlage: 33_000m),
        Rechnungen2024())
    {
        Veranlagung = Veranlagung(),
    };

    /// <summary>
    /// The Arbeitnehmerveranlagung 2024 (sources in <see cref="VeranlagungBausteine"/>), the rules of 2025 under the name
    /// Homeoffice and with the numbers of 2024:
    /// <list type="bullet">
    /// <item>Kennzahlen of the form L 1 2024, the same as 2025; line 158 „für Homeoffice“ (<see cref="VeranlagungBausteine.Zeilen2024"/>).
    /// Kirchenbeitrag at most 600 € already for 2024.</item>
    /// <item>Homeoffice-Pauschale 3 € per Homeoffice-Tag, at most 100 days (§ 26 Z 9 lit. a EStG); digital work equipment is
    /// reduced by it and by the difference (§ 16 Abs. 1 Z 7 and Z 7a lit. b EStG); ergonomic furniture up to 300 € a year with
    /// at least 26 Homeoffice-Tage, the excess carried forward (§ 16 Abs. 1 Z 7a lit. a EStG).</item>
    /// <item>Pflichtveranlagung: § 41 Abs. 1 Z 1, 2, 3 (Bezüge nach § 69) and 13 („ein Homeoffice-Pauschale gemäß § 26 Z 9 in
    /// einer insgesamt nicht zustehenden Höhe steuerfrei belassen“) EStG in the versions of BGBl. I Nr. 200/2023 and 144/2024,
    /// both the same in Abs. 1. A declaration is due when the Einkommen exceeds 13 981 € in the cases of „§ 41 Abs. 1 Z 1, 2,
    /// 5, 6, 7, 12, 13, 14, 15, 16, 17 oder 18“ – Z 3 is not among them (§ 42 Abs. 1 Z 3 EStG in the version of BGBl. I
    /// Nr. 188/2023, valid 1 January to 9 October 2024; RIS, Paragraf=42, FassungVom=2024-06-30; 12 816 € for an Einkommen
    /// without wages, which a Lohnzettel excludes here).</item>
    /// <item>Deadlines: 30 April 2025 on paper, 30 June 2025 through FinanzOnline (§ 134 Abs. 1 BAO), an Antragsveranlagung up
    /// to 31 December 2029 (§ 41 Abs. 2 EStG).</item>
    /// </list>
    /// </summary>
    private static Veranlagungsregeln Veranlagung() => new(
        VeranlagungBausteine.Zeilen2024(),
        VeranlagungBausteine.Werbungskostenpauschale,
        VeranlagungBausteine.Telearbeit2024(),
        VeranlagungBausteine.Mobiliar2024(),
        VeranlagungBausteine.Freibetrag(),
        erklaerungsgrenze: 13_981m,
        [
            new(PflichtveranlagungGrund.Nebeneinkuenfte, "§ 41 Abs. 1 Z 1 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.BezuegeNach69, "§ 41 Abs. 1 Z 3 EStG", ErklaerungspflichtUeberGrenze: false),
            new(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, "§ 41 Abs. 1 Z 13 EStG", ErklaerungspflichtUeberGrenze: true),
        ],
        VeranlagungBausteine.Fristen());
}
