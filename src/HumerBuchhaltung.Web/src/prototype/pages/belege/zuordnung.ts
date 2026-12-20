import type { BelegErkannt } from '../../../api/belege.ts'
import { formatAmount } from '../../../ui/format.ts'

// Which existing Buchung a Beleg may belong to: only an order of values the server sent – the same
// amount or the same Belegnummer as the Belegerkennung read – said in words at the row. Nothing is
// calculated here; a better proposal is the server's to make.

/** What a Buchung in the list to choose from needs. `brutto`: the sum of its Positionen, as the server sent them. */
export interface Kandidat {
  id: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  brutto: number
  mitBeleg: boolean
}

export type Grund = 'gleicher Betrag' | 'gleiche Nummer'

/** A Belegnummer to compare: without blanks and leading zeros, in capitals; „ RE-0042“ and „re-0042“ are the same, „0042“ and „42“ too. */
export function nummerZumVergleich(nummer: string | null | undefined): string {
  return (nummer ?? '').replace(/\s+/g, '').replace(/^0+/, '').toUpperCase()
}

const cent = (betrag: number) => Math.round(Math.abs(betrag) * 100)

/** Why a Buchung may be the one: the same amount (either sign) or the same Belegnummer as recognised. */
export function gruende(kandidat: Kandidat, erkannt: BelegErkannt | null | undefined): Grund[] {
  if (!erkannt) return []
  const result: Grund[] = []
  if (erkannt.brutto != null && erkannt.brutto !== 0 && cent(erkannt.brutto) === cent(kandidat.brutto)) result.push('gleicher Betrag')
  const nummer = nummerZumVergleich(erkannt.belegnummer)
  if (nummer !== '' && nummer === nummerZumVergleich(kandidat.belegnummer)) result.push('gleiche Nummer')
  return result
}

/** Fitting ones first (both reasons before one), then those still without a Beleg, then the newest. */
export function ordnen<T extends Kandidat>(kandidaten: readonly T[], erkannt: BelegErkannt | null | undefined): (T & { gruende: Grund[] })[] {
  return kandidaten
    .map((kandidat) => ({ ...kandidat, gruende: gruende(kandidat, erkannt) }))
    .sort((a, b) => b.gruende.length - a.gruende.length || Number(a.mitBeleg) - Number(b.mitBeleg) || b.belegdatum.localeCompare(a.belegdatum))
}

/** Whether a Buchung fits what was typed into the search: part of the partner, of the Belegnummer, or of the amount („53,5“, „1234“). */
export function passtZurSuche(kandidat: Kandidat, suche: string): boolean {
  const text = suche.trim().toLowerCase()
  if (text === '') return true
  if (kandidat.partnerName.toLowerCase().includes(text)) return true
  const nummer = nummerZumVergleich(text)
  if (kandidat.belegnummer.toLowerCase().includes(text) || (nummer !== '' && nummerZumVergleich(kandidat.belegnummer).includes(nummer))) return true
  const betrag = formatAmount(Math.abs(kandidat.brutto))
  const ohneEuro = text.replace(/€/g, '').trim().replace(/^-/, '')
  return ohneEuro !== '' && (betrag.includes(ohneEuro) || betrag.replace(/\./g, '').includes(ohneEuro.replace(/\./g, '')))
}
