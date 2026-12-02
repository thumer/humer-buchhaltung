import type { LohnzettelArt, LohnzettelView } from '../api/lohnzettel.ts'
import { formatCount, formatDate } from '../ui/format.ts'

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

/** Until 2024 the Lohnzettel says „Homeoffice“, from 2025 „Telearbeit“; it is one field for both. */
export function telearbeit(jahr: number): { tage: string; pauschale: string; abschnitt: string } {
  return jahr <= 2024
    ? { tage: 'Homeoffice-Tage', pauschale: 'Homeoffice-Pauschale vom Arbeitgeber', abschnitt: 'Homeoffice und Pendeln' }
    : { tage: 'Telearbeitstage', pauschale: 'Telearbeitspauschale vom Arbeitgeber', abschnitt: 'Telearbeit und Pendeln' }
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
