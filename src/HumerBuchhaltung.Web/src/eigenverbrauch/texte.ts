import type { Befund, Bereich, Bewertungsmethode, Menge, Preisbestandteil, QuellenArt } from '../api/eigenverbrauch.ts'

// Words and number formats of the Eigenverbrauch screen. Amounts and dates go through ui/format.ts;
// kWh have up to three decimals and prices are read in cent, so they have their own formats here.

const kwh = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 3 })
const cent = new Intl.NumberFormat('de-DE', { minimumFractionDigits: 1, maximumFractionDigits: 4 })
const prozent = new Intl.NumberFormat('de-DE', { minimumFractionDigits: 1, maximumFractionDigits: 2 })

/** 8945 → "8.945 kWh", 2801.4 → "2.801,4 kWh". */
export const formatKwh = (value: number) => `${kwh.format(value).replace('-', '−')} kWh`

/** A price per kWh in cent: 0.059 → "5,9 Cent". */
export const formatCent = (preis: number) => `${cent.format(preis * 100)} Cent`

/** A difference with its sign: "+13,6 kWh", "−0,48 %". */
export function mitVorzeichen(value: number, einheit: 'kWh' | '%'): string {
  const text = (einheit === 'kWh' ? kwh : prozent).format(Math.abs(value))
  return `${value > 0 ? '+' : value < 0 ? '−' : ''}${text} ${einheit}`
}

/** Reads kWh as people here type them: "2.801,4", "2801,4", also "2801.4". Null for anything else. */
export function parseKwh(input: string): number | null {
  const text = input.replace(/\s|kWh/gi, '')
  if (text === '') return null
  const normalised = /^\d{1,3}(\.\d{3})+(,\d+)?$/.test(text) ? text.replace(/\./g, '').replace(',', '.') : /^\d+\.\d{1,3}$/.test(text) ? text : text.replace(',', '.')
  if (!/^\d+(\.\d+)?$/.test(normalised)) return null
  const value = Number(normalised)
  return Number.isFinite(value) ? value : null
}

/** Reads a value in Cent as typed: "2,9", "2.857", "3". Up to three decimals, more than 0 and below 100; null for anything else. */
export function parseCent(input: string): number | null {
  const text = input.replace(/\s|cent/gi, '').replace(',', '.')
  if (!/^\d{1,2}(\.\d{1,3})?$/.test(text)) return null
  const value = Number(text)
  return value > 0 && value < 100 ? value : null
}

/** How the two valuations are called. */
export const bewertungText: Record<Bewertungsmethode, string> = {
  EigenerWert: 'Eigener Wert je kWh',
  Durchschnittspreis: 'Zukaufspreis aus den Lieferantenrechnungen',
}

export const mengen: readonly Menge[] = ['Zukauf', 'Erzeugung', 'Verkauf']

/** How each quantity is called and, in one sentence, what it is. */
export const mengeText: Record<Menge, { titel: string; erklaerung: string }> = {
  Zukauf: {
    titel: 'Zukauf',
    erklaerung: 'Strom, der beim Lieferanten gekauft und über den Hauszähler bezogen wurde (Netzbezug).',
  },
  Erzeugung: {
    titel: 'Erzeugung',
    erklaerung: 'Strom, den die Photovoltaikanlagen am Standort erzeugt haben, ohne Anlagen mit Volleinspeisung.',
  },
  Verkauf: {
    titel: 'Verkauf (Einspeisung)',
    erklaerung: 'Strom, der ins Netz eingespeist und verkauft wurde, ohne Anlagen mit Volleinspeisung.',
  },
}

export const artText: Record<QuellenArt, string> = {
  Zaehlerstand: 'Zählerstand',
  Lieferantenrechnungen: 'Lieferantenrechnungen',
  Netzbetreiber: 'Netzbetreiber',
  Wechselrichterportal: 'Wechselrichterportal',
  Sonstige: 'Sonstige',
}

export const preisbestandteilText: Record<Preisbestandteil, string> = {
  Energiepreis: 'Energiepreis',
  Grundpreis: 'Grundpreis',
  Netzentgelte: 'Netzentgelte',
  AbgabenUndSteuern: 'Abgaben und Steuern',
}

/** "Energiepreis, Grundpreis" (as the server writes the flags) → the parts. */
export function bestandteile(text: string): Preisbestandteil[] {
  return text
    .split(',')
    .map((teil) => teil.trim())
    .filter((teil): teil is Preisbestandteil => teil in preisbestandteilText)
}

/** The findings that concern one place of the page, the most pressing first. */
export function befundeFuer(befunde: readonly Befund[], bereich: Bereich): Befund[] {
  const rang = { Fehlt: 0, Pruefen: 1, Information: 2 } as const
  return befunde.filter((befund) => befund.bereich === bereich).sort((a, b) => rang[a.stufe] - rang[b.stufe])
}

/** Day after an ISO day, for the next invoice: it usually starts where the last one ended. */
export function naechsterTag(iso: string): string {
  const [jahr = 2000, monat = 1, tag = 1] = iso.split('-').map(Number)
  const datum = new Date(Date.UTC(jahr, monat - 1, tag + 1))
  return datum.toISOString().slice(0, 10)
}
