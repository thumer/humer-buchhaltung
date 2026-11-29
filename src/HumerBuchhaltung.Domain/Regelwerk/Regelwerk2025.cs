using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Regelwerk.RegelwerkBausteine;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Rules of the Veranlagungsjahr 2025.
/// <list type="bullet">
/// <item>Rates 20 % and 10 % (§ 10 UStG). Nullsteuersatz for Photovoltaikmodule (§ 28 Abs. 62 UStG, „USt0“): as far as
/// known only for supplies up to 31 March 2025, ended early by the Budgetsanierungsmaßnahmengesetz 2025. Steuerberater:
/// confirm the end date and the Kennzahl besides 000 for such a supply; this rule set puts it into 000 only.</item>
/// <item>Kilometergeld: 0,50 € per km for a car and 0,15 € per passenger and km since 1 January 2025, at most 30.000 km
/// a year (§ 26 Z 4 EStG). Steuerberater: confirm the passenger surcharge as a Betriebsausgabe of the partners.</item>
/// <item>Geringwertige Wirtschaftsgüter up to 1.000 € (§ 13 EStG, since 2023).</item>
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
            VSt20(),
            VSt10(),
            VSt0(),
        ],
        new UvaFormular([Kz000(), Kz021(), Kz022(), Kz029(), Kz060(), Kz095()]),
        new EinnahmenAusgabenGliederung(Auswertungszeilen()),
        NichtAnsetzbareKostenarten(),
        new Kilometergeld(ratePerKm: 0.50m, mitfahrerSurchargePerKm: 0.15m, maxKmPerJahr: 30_000),
        new AbschreibungsRegeln(geringwertigeWirtschaftsgueterGrenze: 1_000m));
}
