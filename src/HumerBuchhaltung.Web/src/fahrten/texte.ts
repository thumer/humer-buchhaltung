import type { FahrtView, KilometergeldSaetze, StreckeData } from '../api/fahrten.ts'
import { formatEuro, formatNumber } from '../ui/format.ts'

/** 16.8 → "16,8 km". */
export const formatKm = (km: number) => `${formatNumber(km)} km`

/** 8.4 → "8,4", as typed into a field. */
export const kmEingabe = (km: number | null | undefined) => (km === null || km === undefined ? '' : formatNumber(km).replace(/\./g, ''))

/**
 * Reads kilometres as people type them: "8,4", "8.4" or "16". At most one decimal and below
 * 10.000 km; anything else is null, so that the form can say what is expected.
 */
export function parseKm(text: string): number | null {
  const match = /^(\d{1,4})(?:[.,](\d))?$/.exec(text.trim())
  if (!match) return null
  return Number(`${match[1]}.${match[2] ?? '0'}`)
}

/** "Musterweg 1 → Feldweg": where a trip went, from its own from and to. */
export function wohin(fahrt: Pick<FahrtView, 'von' | 'nach'>): string {
  return [fahrt.von, fahrt.nach].filter(Boolean).join(' → ')
}

/** "8,4 km einfach, hin und zurück": what a route stands for. */
export function streckeKurz(strecke: StreckeData): string {
  const km = strecke.kmEinfach === null ? '' : formatKm(strecke.kmEinfach)
  return strecke.hinUndZurueck ? `${km} einfach, hin und zurück` : `${km} einfach`
}

/** The rates in one sentence: "0,50 € je km, dazu 0,15 € je Mitfahrer und km, für höchstens 30.000 km im Jahr". */
export function saetzeInWorten(saetze: KilometergeldSaetze): string {
  return `${formatEuro(saetze.ratePerKm)} je km, dazu ${formatEuro(saetze.mitfahrerSurchargePerKm)} je Mitfahrer und km, für höchstens ${formatNumber(saetze.maxKmPerJahr)} km im Jahr`
}

/** "1 Fahrt", "21 Fahrten". */
export const fahrtenAnzahl = (anzahl: number) => (anzahl === 1 ? '1 Fahrt' : `${anzahl} Fahrten`)

/** Today in the browser's time zone, as an ISO day. */
export function heute(): string {
  const now = new Date()
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`
}
