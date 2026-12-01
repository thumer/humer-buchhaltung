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
/// <item>Kilometergeld unchanged as far as known (0,50 € per km, 0,15 € per passenger and km, 30.000 km); fairly sure, but
/// to be confirmed for 2026.</item>
/// <item>Abschreibung unchanged (<see cref="Abschreibungsregeln.Standard"/>).</item>
/// <item>Geringwertige Wirtschaftsgüter unchanged at 1.000 € as far as known; to be confirmed for 2026.</item>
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
        new UvaFormular([Kz000(), Kz001(), Kz021(), Kz022(), Kz029(), Kz070(), Kz072(), Kz060(), Kz065(), Kz095()]),
        new EinnahmenAusgabenGliederung(Auswertungszeilen()),
        NichtAnsetzbareKostenarten(),
        new Kilometergeld(ratePerKm: 0.50m, mitfahrerSurchargePerKm: 0.15m, maxKmPerJahr: 30_000),
        Abschreibungsregeln.Standard,
        new GeringwertigeWirtschaftsgueter(grenze: 1_000m),
        new GrundfreibetragRegel(Prozent: 15m, HoechstBemessungsgrundlage: 33_000m),
        RechnungenAb2025());
}
