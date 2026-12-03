using HumerBuchhaltung.Domain.Anlagen;
using static HumerBuchhaltung.Domain.Regelwerk.RegelwerkBausteine;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Rules of the Veranlagungsjahr 2026. Differences to 2025:
/// <list type="bullet">
/// <item>No „USt0“: the Nullsteuersatz for Photovoltaikmodule no longer applies, and the PV-Firma has no other
/// supply at 0 %. A position with USt0 in 2026 fails with an unknown Steuerschluessel instead of being reported
/// somewhere. Steuerberater: confirm that no 0 % rate is needed for this business in 2026.</item>
/// <item>Eigenverbrauch of PV electricity as in 2025: „EVohneUSt“ or „EVUSt20“ (Kennzahl 001), a stated choice for the Steuerberater.</item>
/// <item>Kilometergeld unchanged (0,50 € per km, 0,15 € per passenger and km, 30.000 km): § 10 Reisegebührenvorschrift 1955
/// in the version from 1 July 2025 and the Kilometergeldverordnung, checked in the RIS on 1 December 2026.</item>
/// <item>Abschreibung unchanged (<see cref="Abschreibungsregeln.Standard"/>).</item>
/// <item>Geringwertige Wirtschaftsgüter unchanged at 1.000 € (§ 13 EStG in the version from 1 January 2023, checked on
/// 1 December 2026).</item>
/// <item>Since 1 July 2026 a rate of 4,9 % applies to listed foods (§ 10 Abs. 1a UStG, BGBl. I Nr. 37/2026; Kennzahlen 124
/// and 125 of the U 30 from 7/2026). Not modelled: neither Mandant sells such goods.</item>
/// <item>Innergemeinschaftlicher Erwerb at 20 % as in 2025 („IGE20“, Kennzahlen 070, 072 and 065).</item>
/// <item>Grundfreibetrag: 15 % of a profit up to 33.000 €, at most 4.950 € (§ 10 Abs. 1 Z 2 EStG as far as known; the
/// changes announced for the investment-based part from 2027 do not touch 2026).</item>
/// <item>Outgoing invoices and the Kleinunternehmerregelung as in 2025 (<see cref="RegelwerkBausteine.RechnungenAb2025"/>):
/// no change to § 6 Abs. 1 Z 27 or § 11 Abs. 6 UStG was enacted for 2026 as far as checked on 1 December 2026. The income of a
/// Kleinunternehmer carries „KU“.</item>
/// </list>
/// </summary>
internal static class Regelwerk2026
{
    public static Jahresregelwerk Create() => new(
        2026,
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
        // § 4 Abs. 1 Z 7 GSVG: the Geringfügigkeitsgrenze stayed at 551,10 € for 2026 (twelve times: 6.613,20 €), the
        // Umsatzgrenze of § 6 Abs. 1 Z 27 UStG at 55.000 €; the SVS lists both for 2026 (checked on 1 December 2026).
        GsvgAusnahme = new(Einkuenfte: 6_613.20m, Umsatz: 55_000m),
        Veranlagung = Veranlagung(),
    };

    /// <summary>
    /// The Arbeitnehmerveranlagung 2026 (sources in <see cref="VeranlagungBausteine"/>), the rules of 2025 with the numbers of
    /// § 41 EStG in the version from 24 December 2025 (BGBl. I Nr. 97/2025):
    /// <list type="bullet">
    /// <item>Kennzahlen of the form L 1 2026, the same as 2025 (BMF, Softwarehersteller, Stand 7 October 2026).</item>
    /// <item>Telearbeitspauschale and furniture as in 2025 (§ 26 Z 9 and § 16 Abs. 1 Z 7 and 7a EStG in the version of
    /// BGBl. I Nr. 97/2025, valid 24 December 2025 to 31 December 2026).</item>
    /// <item>Pflichtveranlagung: § 41 Abs. 1 Z 1, 2, 10 and 12 lit. f EStG; a declaration is due when the Einkommen exceeds
    /// 14 769 € in the cases of Z 1, 2, 4, 5, 9 and 12 (§ 42 Abs. 1 Z 3 EStG in the version from 1 January 2026).</item>
    /// </list>
    /// </summary>
    private static Veranlagungsregeln Veranlagung() => new(
        VeranlagungBausteine.ZeilenAb2025(),
        VeranlagungBausteine.Werbungskostenpauschale,
        VeranlagungBausteine.Telearbeit2025(),
        VeranlagungBausteine.Mobiliar2025(),
        VeranlagungBausteine.Freibetrag(),
        erklaerungsgrenze: 14_769m,
        [
            new(PflichtveranlagungGrund.Nebeneinkuenfte, "§ 41 Abs. 1 Z 1 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.MehrereBezuegeGleichzeitig, "§ 41 Abs. 1 Z 2 EStG", ErklaerungspflichtUeberGrenze: true),
            new(PflichtveranlagungGrund.BezuegeNach69, "§ 41 Abs. 1 Z 10 EStG", ErklaerungspflichtUeberGrenze: false),
            new(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, "§ 41 Abs. 1 Z 12 lit. f EStG", ErklaerungspflichtUeberGrenze: true),
        ],
        VeranlagungBausteine.Fristen());
}
