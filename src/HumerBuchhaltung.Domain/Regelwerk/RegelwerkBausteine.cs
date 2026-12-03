using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Building blocks that several years share, so that a year names only what it takes and where it
/// differs. Each call returns new immutable data. Wording shown to users is German (Austria).
/// </summary>
internal static class RegelwerkBausteine
{
    // --- Steuerschluessel ---------------------------------------------------------------------

    public static Steuerschluessel USt20() => new(
        "USt20",
        KategorieKind.Einnahme,
        20m,
        "20 % USt",
        "Normalsteuersatz für Lieferungen und Leistungen im Inland, etwa den Verkauf gebrauchter Anlagenteile.",
        [new("000", UvaQuelle.Net), new("022", UvaQuelle.Net), new("022", UvaQuelle.Umsatzsteuer)]);

    public static Steuerschluessel USt10() => new(
        "USt10",
        KategorieKind.Einnahme,
        10m,
        "10 % USt",
        "Ermäßigter Steuersatz, etwa für Lebensmittel oder die Vermietung zu Wohnzwecken.",
        [new("000", UvaQuelle.Net), new("029", UvaQuelle.Net), new("029", UvaQuelle.Umsatzsteuer)]);

    /// <summary>
    /// Electricity sold to a reseller: the buyer owes the Umsatzsteuer (Übergang der Steuerschuld; as far as known
    /// § 19 Abs. 1c/1e UStG together with the Umsatzsteuerbetrugsbekämpfungsverordnung – Steuerberater: confirm the
    /// reference). The seller reports the net amount in 000 and again in 021, which takes it out of the taxed amounts.
    /// </summary>
    public static Steuerschluessel RC() => new(
        StromAnWiederverkaeufer,
        KategorieKind.Einnahme,
        0m,
        "Übergang der Steuerschuld (Stromlieferung)",
        "Strom an einen Wiederverkäufer: Die Umsatzsteuer schuldet der Abnehmer, auf der Gutschrift steht keine.",
        [new("000", UvaQuelle.Net), new("021", UvaQuelle.Net)]);

    /// <summary>
    /// The Eigenverbrauch of PV electricity booked as income without Umsatzsteuer, as a stated choice. It feeds no
    /// Kennzahl: the UVA stays untouched. Assumption for the Steuerberater: a business that deducted Vorsteuer on the
    /// plant normally owes Umsatzsteuer on such an Entnahme (Eigenverbrauch, § 3 Abs. 2 UStG), see
    /// <see cref="EigenverbrauchMitUmsatzsteuer"/>. The family has not reported it so far; whether that is right is an
    /// open question. This key only makes the choice visible and keeps it out of the UVA; it decides nothing. Reserved
    /// for Kategorien of the line „Eigenverbrauch“, so that no ordinary sale drops out of the UVA with it.
    /// </summary>
    public static Steuerschluessel EigenverbrauchOhneUmsatzsteuer() => new(
        Eigenverbrauch.EigenverbrauchJahr.SteuerschluesselOhneUmsatzsteuer,
        KategorieKind.Einnahme,
        0m,
        "Eigenverbrauch ohne USt (gewählte Behandlung)",
        "Nur für den Eigenverbrauch: als Einnahme ohne Umsatzsteuer angesetzt, wie bisher erklärt; geht nicht in die UVA. Ob Umsatzsteuer anfällt, ist eine offene Frage an den Steuerberater.",
        [],
        Eigenverbrauch.EigenverbrauchJahr.Auswertungszeile);

    /// <summary>
    /// The Eigenverbrauch with 20 % Umsatzsteuer: the net amount goes into Kennzahl 001 „zuzüglich Eigenverbrauch“ (not into
    /// 000, which holds the supplies without it), and with its tax into 022 like every supply at the normal rate. As far as
    /// known the U 30 asks exactly so (§ 1 Abs. 1 Z 2, § 3 Abs. 2 UStG) – Steuerberater: confirm. Reserved for Kategorien of
    /// the line „Eigenverbrauch“.
    /// </summary>
    public static Steuerschluessel EigenverbrauchMitUmsatzsteuer() => new(
        Eigenverbrauch.EigenverbrauchJahr.SteuerschluesselMitUmsatzsteuer,
        KategorieKind.Einnahme,
        20m,
        "Eigenverbrauch mit 20 % USt",
        "Nur für den Eigenverbrauch: steuerpflichtig mit 20 %; in der UVA als Eigenverbrauch (Kennzahl 001) und mit der Steuer in Kennzahl 022.",
        [new("001", UvaQuelle.Net), new("022", UvaQuelle.Net), new("022", UvaQuelle.Umsatzsteuer)],
        Eigenverbrauch.EigenverbrauchJahr.Auswertungszeile);
    /// <summary>
    /// The income of a Kleinunternehmer: exempt under § 6 Abs. 1 Z 27 UStG, invoiced without Umsatzsteuer. It feeds no
    /// Kennzahl: a Kleinunternehmer files no UVA. Should one ever be needed (the exemption ends during a year), the exempt
    /// turnovers would go into Kennzahl 016 of the U 30 – not modelled; Steuerberater: confirm when it happens.
    /// </summary>
    public static Steuerschluessel KU() => new(
        Kleinunternehmer,
        KategorieKind.Einnahme,
        0m,
        "Kleinunternehmer, ohne USt",
        "Einnahme eines Kleinunternehmers: umsatzsteuerfrei nach § 6 Abs. 1 Z 27 UStG, auf der Rechnung steht keine Umsatzsteuer, sondern der Hinweis auf die Befreiung. Geht in keine Kennzahl der UVA.",
        [],
        nurFuerUmsatzsteuer: UmsatzsteuerStatus.Kleinunternehmer);

    /// <summary>The code of <see cref="KU"/>.</summary>
    public const string Kleinunternehmer = "KU";

    /// <summary>The code of <see cref="RC"/>: the key of the feed-in credit notes of a PV business that sells to a reseller.</summary>
    public const string StromAnWiederverkaeufer = "RC";

    /// <summary>
    /// Outgoing invoices and the Kleinunternehmerregelung as they stand from 2025 (§ 6 Abs. 1 Z 27 and § 11 UStG, version
    /// in force since 1 January 2025, unchanged for 2026 as far as enacted law shows on 1 December 2026): Kleinbetragsrechnung
    /// up to 400 € gross, the recipient's UID above 10.000 € gross, the limit 55.000 € gross with a tolerance of 10 %.
    /// </summary>
    public static Rechnungsregeln RechnungenAb2025() => new(
        Kleinbetragsgrenze: 400m,
        EmpfaengerUidAb: 10_000m,
        new Kleinunternehmerregel(
            Umsatzgrenze: 55_000m,
            ToleranzProzent: 10m,
            NaehertSichAbProzent: 80m,
            Befreiungshinweis: "Umsatzsteuerfrei aufgrund der Kleinunternehmerregelung gemäß § 6 Abs. 1 Z 27 UStG."));

    /// <summary>
    /// Outgoing invoices in 2024 (§ 11 UStG in the version of BGBl. I Nr. 110/2023, valid 22 July 2023 to 31 December 2024; RIS,
    /// https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&amp;Gesetzesnummer=10004873&amp;Paragraf=11&amp;FassungVom=2024-06-30):
    /// Kleinbetragsrechnung for invoices „deren Gesamtbetrag 400 Euro nicht übersteigt“ (Abs. 6, Entgelt and tax in one sum),
    /// the recipient's UID for invoices „deren Gesamtbetrag 10 000 Euro übersteigt“ (Abs. 1 Z 3 lit. b) – the values of 2025.
    /// The Kleinunternehmerregelung of 2024 is not modelled (see <see cref="Rechnungsregeln.Kleinunternehmer"/>).
    /// </summary>
    public static Rechnungsregeln Rechnungen2024() => new(Kleinbetragsgrenze: 400m, EmpfaengerUidAb: 10_000m, Kleinunternehmer: null);

    public static Steuerschluessel VSt20() => new(
        "VSt20",
        KategorieKind.Ausgabe,
        20m,
        "20 % Vorsteuer",
        "Rechnung mit 20 % Umsatzsteuer; sie wird ohne Privatanteil als Vorsteuer vom Finanzamt zurückgeholt.",
        [new("060", UvaQuelle.AbziehbareVorsteuer)]);

    public static Steuerschluessel VSt10() => new(
        "VSt10",
        KategorieKind.Ausgabe,
        10m,
        "10 % Vorsteuer",
        "Rechnung mit 10 % Umsatzsteuer, etwa Speisen im Gasthaus; sie wird ohne Privatanteil als Vorsteuer zurückgeholt.",
        [new("060", UvaQuelle.AbziehbareVorsteuer)]);

    public static Steuerschluessel VSt0() => new(
        "VSt0",
        KategorieKind.Ausgabe,
        0m,
        "Ohne Vorsteuer",
        "Keine Umsatzsteuer auf dem Beleg, etwa Versicherungen, Bankspesen oder Gebühren.",
        []);

    /// <summary>
    /// An innergemeinschaftlicher Erwerb at 20 %: goods from a supplier in another EU state, invoiced without Umsatzsteuer to
    /// the UID of the business (Art. 1 Binnenmarktregelung, annex to the UStG). The acquirer owes the Erwerbsteuer and, with the
    /// right to deduct Vorsteuer, deducts it again at the same time (Art. 12 Abs. 1 Z 3 BMR): the net amount goes into 070 and
    /// 072, the Erwerbsteuer next to 072, and the same tax without the Privatanteil into 065. Fully deductible, the Zahllast
    /// does not change, but the purchase must be reported. Rates of 10 % and 13 % (073, 008) are not modelled: the parts the
    /// family buys are taxed at 20 %.
    /// </summary>
    public static Steuerschluessel IGE20() => new(
        "IGE20",
        KategorieKind.Ausgabe,
        0m,
        "Innergemeinschaftlicher Erwerb 20 %",
        "Rechnung eines Lieferanten aus einem anderen EU-Land ohne Umsatzsteuer, mit eurer UID. Die Erwerbsteuer rechnet die Anwendung und zieht sie zugleich als Vorsteuer ab.",
        [new("070", UvaQuelle.Net), new("072", UvaQuelle.Net), new("072", UvaQuelle.Erwerbsteuer), new("065", UvaQuelle.AbziehbareErwerbsteuer)],
        erwerbsteuerProzent: 20m);

    // --- UVA (U 30) ---------------------------------------------------------------------------

    public static UvaKennzahl Kz000() => new(
        "000",
        UvaKennzahlRole.Bemessungsgrundlage,
        "Gesamtbetrag der Lieferungen und sonstigen Leistungen",
        "Alle Einnahmen des Zeitraums ohne Umsatzsteuer, auch jene mit Übergang der Steuerschuld, ohne den Eigenverbrauch (Kennzahl 001).");

    public static UvaKennzahl Kz001() => new(
        "001",
        UvaKennzahlRole.Bemessungsgrundlage,
        "Zuzüglich Eigenverbrauch",
        "Der Wert dessen, was die Beteiligten dem Betrieb privat entnommen haben, etwa den selbst verbrauchten Strom, wenn er steuerpflichtig behandelt wird.");

    public static UvaKennzahl Kz021() => new(
        "021",
        UvaKennzahlRole.Bemessungsgrundlage,
        "Abzüglich Umsätze mit Übergang der Steuerschuld",
        "Einnahmen, für die der Abnehmer die Umsatzsteuer schuldet, hier die Gutschriften für den gelieferten Strom.")
    { TeilVon = "000" };

    /// <summary>
    /// Kennzahl 015 „Davon steuerfrei MIT Vorsteuerabzug bzw. Nullsatz“ of the U 30 2024: where the BMF puts the supply of
    /// Photovoltaikmodule at 0 % besides 000 (https://www.bmf.gv.at/themen/steuern/fuer-unternehmen/umsatzsteuer/informationen/steuersatz-fuer-photovoltaikmodule.html,
    /// updated 1 January 2026: „Lieferungen und Installationen sind in den KZ 000 und 015“). Only the rule set 2024 has it.
    /// </summary>
    public static UvaKennzahl Kz015() => new(
        "015",
        UvaKennzahlRole.Bemessungsgrundlage,
        "Davon steuerfrei mit Vorsteuerabzug bzw. Nullsatz",
        "Einnahmen ohne Umsatzsteuer, für die die Vorsteuer trotzdem abgezogen werden darf, hier die Lieferung von Photovoltaikmodulen mit 0 %.")
    { TeilVon = "000" };

    public static UvaKennzahl Kz022() => new(
        "022",
        UvaKennzahlRole.BemessungsgrundlageMitSteuer,
        "Davon zu versteuern mit 20 % (Normalsteuersatz)",
        "Einnahmen mit 20 % Umsatzsteuer ohne die Steuer; daneben steht die Umsatzsteuer darauf.")
    { TeilVon = "000" };

    public static UvaKennzahl Kz029() => new(
        "029",
        UvaKennzahlRole.BemessungsgrundlageMitSteuer,
        "Davon zu versteuern mit 10 % (ermäßigter Steuersatz)",
        "Einnahmen mit 10 % Umsatzsteuer ohne die Steuer; daneben steht die Umsatzsteuer darauf.")
    { TeilVon = "000" };

    public static UvaKennzahl Kz060() => new(
        "060",
        UvaKennzahlRole.Vorsteuer,
        "Gesamtbetrag der Vorsteuern",
        "Die Umsatzsteuer auf den Ausgaben, die vom Finanzamt zurückgeholt werden kann, ohne Privatanteile.");

    public static UvaKennzahl Kz070() => new(
        "070",
        UvaKennzahlRole.Bemessungsgrundlage,
        "Gesamtbetrag der Bemessungsgrundlagen für innergemeinschaftliche Erwerbe",
        "Einkäufe von Lieferanten aus anderen EU-Ländern, die ohne Umsatzsteuer an eure UID geliefert haben, netto.");

    public static UvaKennzahl Kz072() => new(
        "072",
        UvaKennzahlRole.BemessungsgrundlageMitSteuer,
        "Davon zu versteuern mit 20 % (innergemeinschaftlicher Erwerb)",
        "Die Erwerbe zu 20 % netto; daneben steht die Erwerbsteuer darauf, die ihr schuldet.")
    { TeilVon = "070" };

    public static UvaKennzahl Kz065() => new(
        "065",
        UvaKennzahlRole.Vorsteuer,
        "Vorsteuern aus dem innergemeinschaftlichen Erwerb",
        "Dieselbe Erwerbsteuer, als Vorsteuer wieder abgezogen, ohne Privatanteile.");

    /// <summary>
    /// Kennzahl 067, the correction of the Vorsteuer („Berichtigung gemäß § 16“): where the Vorsteuer of a Kennzahl is negative
    /// in a period, the Kennzahl is reported as zero and the amount here with the sign turned (see <see cref="NegativeBetraege"/>).
    /// </summary>
    public static UvaKennzahl Kz067() => new(
        "067",
        UvaKennzahlRole.VorsteuerBerichtigung,
        "Berichtigung gemäß § 16",
        "Ist die Vorsteuer einer Kennzahl im Zeitraum insgesamt negativ, etwa durch die Gutschrift eines Lieferanten, wird dort Null gemeldet und der Betrag hier mit Plus: Er verringert die Vorsteuer.");

    /// <summary>
    /// Kennzahl 090, the correction of the Umsatzsteuer: where the Bemessungsgrundlage of a Kennzahl is negative in a period,
    /// the Kennzahl is reported as zero and the negative tax here (see <see cref="NegativeBetraege"/>).
    /// </summary>
    public static UvaKennzahl Kz090() => new(
        "090",
        UvaKennzahlRole.UmsatzsteuerBerichtigung,
        "Sonstige Berichtigungen",
        "Ist die Bemessungsgrundlage einer Kennzahl im Zeitraum negativ, wird dort Null gemeldet und die negative Steuer hier, mit Minus.");

    public static UvaKennzahl Kz095() => new(
        "095",
        UvaKennzahlRole.Ergebnis,
        "Zahllast oder Guthaben",
        "Umsatzsteuer abzüglich Vorsteuer: Ein Plus ist eine Zahllast an das Finanzamt, ein Minus ein Guthaben am Abgabenkonto.");

    // --- Einnahmen-Ausgaben-Rechnung ----------------------------------------------------------

    public static IReadOnlyList<Auswertungszeile> Auswertungszeilen() =>
    [
        new("Erloese", KategorieKind.Einnahme, "Erlöse",
            "Einnahmen aus dem Verkauf von Strom und aus anderen Lieferungen und Leistungen, ohne Umsatzsteuer."),
        new("Eigenverbrauch", KategorieKind.Einnahme, "Eigenverbrauch",
            "Der Wert des Stroms, den die Beteiligten privat verbrauchen; er wird wie eine Einnahme angesetzt."),
        new("UebrigeErtraege", KategorieKind.Einnahme, "Übrige Erträge",
            "Andere betriebliche Einnahmen, etwa Versicherungsentschädigungen oder der Verkauf gebrauchter Anlagenteile."),
        new("Material", KategorieKind.Ausgabe, "Wareneinsatz und Material",
            "Material und Ersatzteile, die verbraucht werden und kein eigenes Wirtschaftsgut im Anlagenverzeichnis sind."),
        new("Instandhaltung", KategorieKind.Ausgabe, "Instandhaltung",
            "Wartung, Reparatur und Reinigung der Anlagen."),
        new("ReiseUndFahrtspesen", KategorieKind.Ausgabe, "Reise- und Fahrtspesen",
            "Fahrten für den Betrieb, etwa das Kilometergeld aus der Fahrtenliste."),
        new("VersicherungenGebuehrenZinsen", KategorieKind.Ausgabe, "Versicherungen, Gebühren und Zinsen",
            "Versicherungsprämien, Bankspesen, behördliche Gebühren und Zinsen."),
        new(GeringwertigeWirtschaftsgueter.Zeile, KategorieKind.Ausgabe, "Geringwertige Wirtschaftsgüter",
            "Wirtschaftsgüter bis zur Grenze des Jahres (netto), im Jahr der Zahlung ganz als Ausgabe angesetzt statt abgeschrieben. In der Erklärung stehen sie gemeinsam mit der Abschreibung."),
        new("Abschreibung", KategorieKind.Ausgabe, "Abschreibung",
            "Der Wertverlust der Anlagen laut Anlagenverzeichnis, verteilt über ihre Nutzungsdauer."),
        new("UebrigeAufwendungen", KategorieKind.Ausgabe, "Übrige Aufwendungen",
            "Alle anderen Ausgaben des Betriebs, etwa Netzkosten, Telefon, Steuerberatung oder Büromaterial."),
    ];

    public static IReadOnlyList<NichtAnsetzbareKostenart> NichtAnsetzbareKostenarten() =>
    [
        new("EigeneArbeitsleistung", "Eigene Arbeitsleistung der Beteiligten",
            "Die eigene Arbeit der Beteiligten ist keine Ausgabe des Betriebs: Sie wird nicht angesetzt und gibt keine Vorsteuer, erfasst wird sie nur zur Information. Angesetzt werden nur tatsächlich bezahlte Kosten, etwa Material oder die Arbeit eines fremden Betriebs."),
        new("Grundstueckskosten", "Kosten des Grundstücks oder Gebäudes",
            "Kosten des Grundstücks oder Gebäudes, auf dem die Anlage steht, etwa Grundsteuer oder Gebäudeversicherung, werden nicht angesetzt und geben keine Vorsteuer; erfasst werden sie nur zur Information. Kosten, die unmittelbar die Anlage betreffen, werden normal gebucht."),
    ];
}
