import type { LohnzettelArt, LohnzettelView } from '../api/lohnzettel.ts'
import type {
  VeranlagungAbweichungArt,
  VeranlagungGruppe,
  VeranlagungMobiliar,
  VeranlagungSchrittArt,
  VeranlagungZeile,
} from '../api/veranlagung.ts'
import { formatCount, formatDate, formatEuro } from '../ui/format.ts'

// Words of the Arbeitnehmerveranlagung: who paid, what the Kennzahlen of the Lohnzettel (L 16) are
// called, and how the days at home are named in a year.

/** Who paid, as the choice in the form and the list say it. */
export const artTexte: Record<LohnzettelArt, string> = {
  Arbeitgeber: 'Arbeitgeber',
  Krankenkasse: 'Krankenkasse (Krankengeld)',
  Arbeitsmarktservice: 'Arbeitsmarktservice oder BUAK',
  Pension: 'Pension',
  Sonstige: 'Andere auszahlende Stelle',
}

/** The amounts of the L 16 with their Kennzahl, in the order they are entered. */
export const kennzahlen = {
  bruttobezuege: { kennzahl: 210, name: 'Bruttobezüge' },
  steuerpflichtigeBezuege: { kennzahl: 245, name: 'Steuerpflichtige Bezüge' },
  anrechenbareLohnsteuer: { kennzahl: 260, name: 'Anrechenbare Lohnsteuer' },
  steuerfreieBezuege: { kennzahl: 215, name: 'Steuerfreie Bezüge' },
  sonstigeBezuege: { kennzahl: 220, name: 'Sonstige Bezüge' },
  svBeitraegeSonstigeBezuege: { kennzahl: 225, name: 'SV-Beiträge für sonstige Bezüge' },
  svBeitraegeLaufendeBezuege: { kennzahl: 230, name: 'SV-Beiträge für laufende Bezüge' },
  uebrigeAbzuege: { kennzahl: 243, name: 'Übrige Abzüge' },
} as const

export type KennzahlFeld = keyof typeof kennzahlen

/** „Bruttobezüge (Kennzahl 210)“: the label of a field. */
export const kennzahlLabel = (feld: KennzahlFeld) => `${kennzahlen[feld].name} (Kennzahl ${kennzahlen[feld].kennzahl})`

/** „KZ 245“: short, for the heading of a column. */
export const kennzahlKurz = (feld: KennzahlFeld) => `KZ ${kennzahlen[feld].kennzahl}`

/** The words for working at home in one year, as its law and forms say them. */
export interface TelearbeitBegriffe {
  /** „Telearbeit“ or „Homeoffice“. */
  name: string
  /** „Telearbeitstage“ or „Homeoffice-Tage“. */
  tage: string
  /** „Telearbeitstag“ or „Homeoffice-Tag“. */
  tag: string
  /** The field of the Lohnzettel: „Telearbeitspauschale vom Arbeitgeber“. */
  pauschale: string
  /** „die Telearbeitspauschale“ or „das Homeoffice-Pauschale“. */
  diePauschale: string
  /** „zur Telearbeitspauschale“ or „zum Homeoffice-Pauschale“. */
  zurPauschale: string
  /** „Telearbeitspauschale, die zusteht“ or „Homeoffice-Pauschale, das zusteht“. */
  zustehend: string
  /** „Telearbeit und Pendeln“. */
  abschnitt: string
}

/**
 * Until 2024 the law, the L 1 and the Lohnzettel say „Homeoffice“, from 2025 „Telearbeit“; the rule is the same, and it is
 * one field for both. The server words its sentences for the year the same way (`TelearbeitBegriffe` in the rule set).
 */
export function telearbeit(jahr: number): TelearbeitBegriffe {
  return jahr <= 2024
    ? {
        name: 'Homeoffice',
        tage: 'Homeoffice-Tage',
        tag: 'Homeoffice-Tag',
        pauschale: 'Homeoffice-Pauschale vom Arbeitgeber',
        diePauschale: 'das Homeoffice-Pauschale',
        zurPauschale: 'zum Homeoffice-Pauschale',
        zustehend: 'Homeoffice-Pauschale, das zusteht',
        abschnitt: 'Homeoffice und Pendeln',
      }
    : {
        name: 'Telearbeit',
        tage: 'Telearbeitstage',
        tag: 'Telearbeitstag',
        pauschale: 'Telearbeitspauschale vom Arbeitgeber',
        diePauschale: 'die Telearbeitspauschale',
        zurPauschale: 'zur Telearbeitspauschale',
        zustehend: 'Telearbeitspauschale, die zusteht',
        abschnitt: 'Telearbeit und Pendeln',
      }
}

/** „1 Tag“, „120 Tage“. */
export const tageText = (tage: number) => formatCount(tage, 'Tag', 'Tage')

/** „1 Lohnzettel“, „2 Lohnzettel“. */
export const lohnzettelAnzahl = (anzahl: number) => `${anzahl} Lohnzettel`

/** „ganzes Jahr“ or „01.03.2025 bis 31.03.2025“. */
export function zeitraum(lohnzettel: Pick<LohnzettelView, 'jahr' | 'von' | 'bis'>): string {
  if (lohnzettel.von === `${lohnzettel.jahr}-01-01` && lohnzettel.bis === `${lohnzettel.jahr}-12-31`) return 'ganzes Jahr'
  return `${formatDate(lohnzettel.von)} bis ${formatDate(lohnzettel.bis)}`
}

/** How many days lie from `von` to `bis`, both included; 0 when either is missing or `bis` lies before `von`. */
export function tageImZeitraum(von: string, bis: string): number {
  const tag = (iso: string) => (/^\d{4}-\d{2}-\d{2}$/.test(iso) ? Date.UTC(Number(iso.slice(0, 4)), Number(iso.slice(5, 7)) - 1, Number(iso.slice(8, 10))) : Number.NaN)
  const tage = Math.round((tag(bis) - tag(von)) / 86_400_000) + 1
  return Number.isFinite(tage) && tage > 0 ? tage : 0
}

/**
 * Adds amounts as they were entered, in whole cents, so that the sum of the list reads as the
 * figures on the paper add up. Nothing is calculated beyond that; the Veranlagung itself is the
 * server's.
 */
export function summe(werte: readonly number[]): number {
  return werte.reduce((cent, wert) => cent + Math.round(wert * 100), 0) / 100
}

/**
 * The lines of the L 1 by their stable code, grouped as on the form, for choosing one at a Kategorie or a Wirtschaftsgut.
 * The page of the Veranlagung shows the name and Kennzahl the server sends for the year instead; the Kennzahlen may
 * change from one form to the next, so they are not named here.
 */
export const zeilenNachGruppe: readonly { gruppe: VeranlagungGruppe; zeilen: readonly { code: VeranlagungZeile; name: string }[] }[] = [
  {
    gruppe: 'Werbungskosten',
    zeilen: [
      { code: 'DigitaleArbeitsmittel', name: 'Digitale Arbeitsmittel' },
      { code: 'ErgonomischesMobiliar', name: 'Ergonomisch geeignetes Mobiliar für Telearbeit' },
      { code: 'Arbeitsmittel', name: 'Arbeitsmittel' },
      { code: 'Fachliteratur', name: 'Fachliteratur' },
      { code: 'Reisekosten', name: 'Beruflich veranlasste Reisekosten' },
      { code: 'Fortbildung', name: 'Fortbildungs-, Ausbildungs- und Umschulungskosten' },
      { code: 'Familienheimfahrten', name: 'Kosten für Familienheimfahrten' },
      { code: 'DoppelteHaushaltsfuehrung', name: 'Kosten für doppelte Haushaltsführung' },
      { code: 'Arbeitszimmer', name: 'Arbeitszimmer' },
      { code: 'SonstigeWerbungskosten', name: 'Sonstige Werbungskosten' },
      { code: 'Berufsverbaende', name: 'Gewerkschaftsbeiträge, sonstige Beiträge zu Berufsverbänden und Interessenvertretungen' },
      { code: 'Pflichtbeitraege', name: 'Pflichtbeiträge auf Grund einer geringfügigen Beschäftigung' },
    ],
  },
  {
    gruppe: 'Sonderausgaben',
    zeilen: [
      { code: 'Kirchenbeitrag', name: 'Kirchenbeitrag' },
      { code: 'Spenden', name: 'Spenden an begünstigte Spendenempfänger im Inland' },
      { code: 'FreiwilligeWeiterversicherung', name: 'Freiwillige Weiterversicherung und Nachkauf von Versicherungszeiten' },
      { code: 'Steuerberatungskosten', name: 'Steuerberatungskosten' },
      { code: 'RentenDauerndeLasten', name: 'Renten oder dauernde Lasten' },
    ],
  },
  {
    gruppe: 'AussergewoehnlicheBelastungen',
    zeilen: [
      { code: 'Krankheitskosten', name: 'Krankheitskosten (inklusive Zahnersatz)' },
      { code: 'Begraebniskosten', name: 'Begräbniskosten' },
      { code: 'Kurkosten', name: 'Kurkosten' },
      { code: 'SonstigeAussergewoehnlicheBelastungen', name: 'Sonstige außergewöhnliche Belastungen' },
      { code: 'Katastrophenschaeden', name: 'Katastrophenschäden' },
    ],
  },
  { gruppe: 'Einkuenfte', zeilen: [{ code: 'Nebeneinkuenfte', name: 'Nebeneinkünfte ohne Lohnsteuerabzug' }] },
]

/** The lines an Arbeitsmittel of the asset register can have; the server refuses any other. */
export const arbeitsmittelZeilen: readonly VeranlagungZeile[] = ['DigitaleArbeitsmittel', 'Arbeitsmittel', 'ErgonomischesMobiliar']

const zeilenNamen = new Map<string, string>(zeilenNachGruppe.flatMap((eintrag) => eintrag.zeilen.map((zeile) => [zeile.code, zeile.name] as const)))

/** The German name of a line by its code; the code itself for one this version does not know. */
export const zeileName = (code: string) => zeilenNamen.get(code) ?? code

export const gruppenNamen: Record<VeranlagungGruppe, string> = {
  Werbungskosten: 'Werbungskosten',
  Sonderausgaben: 'Sonderausgaben',
  AussergewoehnlicheBelastungen: 'Außergewöhnliche Belastungen',
  Einkuenfte: 'Einkünfte',
}

/** „KZ 169“, or nothing for a line without Kennzahl (Spenden, Nebeneinkünfte). */
export const kzText = (kennzahl: string | null) => (kennzahl ? `KZ ${kennzahl}` : '')

/** What a step of the Herleitung is called. A Position or a Wirtschaftsgut is named by what it refers to; these are the others. */
export const schrittNamen: Record<VeranlagungSchrittArt, string> = {
  Position: 'Buchung',
  Abschreibung: 'Abschreibung',
  Sofortabzug: 'Sofort abgesetzt',
  Mobiliar: 'Mobiliar',
  Summe: 'Summe',
  KuerzungTelearbeit: 'Gekürzt um die Telearbeitspauschale',
  Hoechstbetrag: 'Gekürzt auf den Höchstbetrag',
  MobiliarVortrag: 'Vortrag aus Vorjahren',
  MobiliarOhneVoraussetzung: 'Voraussetzung für Mobiliar nicht erfüllt',
  NichtUnterNull: 'Nicht unter 0 €',
  Anzusetzen: 'Anzusetzen',
}

/** Where the carry-forward of the Mobiliar comes from, in words. */
export function vortragHerkunft(mobiliar: Pick<VeranlagungMobiliar, 'vortragQuelle' | 'vortragAusJahr' | 'vortragAusEinreichung'>): string {
  switch (mobiliar.vortragQuelle) {
    case 'Eingegeben':
      return 'eingegeben in den Einstellungen dieses Jahres'
    case 'AusVorjahr':
      if (mobiliar.vortragAusJahr === null) return 'aus dem Vorjahr'
      return mobiliar.vortragAusEinreichung ? `aus der Einreichung ${mobiliar.vortragAusJahr}` : `aus der Veranlagung ${mobiliar.vortragAusJahr}, wie sie jetzt gerechnet ist`
    case 'Keiner':
      return 'kein Vortrag aus Vorjahren'
  }
}

/** What a difference since the Einreichung is about, when it is not a line. */
export const abweichungNamen: Record<Exclude<VeranlagungAbweichungArt, 'Zeile'>, string> = {
  LohnzettelAnzahl: 'Anzahl der Lohnzettel',
  SteuerpflichtigeBezuege: 'Steuerpflichtige Bezüge (KZ 245)',
  AnrechenbareLohnsteuer: 'Anrechenbare Lohnsteuer (KZ 260)',
  MobiliarVortrag: 'Mobiliar-Vortrag ins Folgejahr',
}

/** A difference is a count only for the number of Lohnzettel; everything else is an amount. */
export const abweichungWert = (art: VeranlagungAbweichungArt, wert: number) => (art === 'LohnzettelAnzahl' ? String(wert) : formatEuro(wert))
