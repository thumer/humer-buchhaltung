import { formatAmount } from '../../../ui/format.ts'

// The list of Buchungen a Beleg can be laid to. Which of them fit, the server says (`passendeBuchungenQuery`, the rule of
// docs/DOPPELTE.md); here only the search field narrows the list and the rest is put in a calm order.

/** What a Buchung in the list to choose from needs. `brutto`: the sum of its Positionen, as the server sent them. */
export interface Kandidat {
  id: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  brutto: number
  mitBeleg: boolean
}

/** A Belegnummer to search with: without blanks and leading zeros, in capitals; „ RE-0042“ and „re-0042“ are the same, „0042“ and „42“ too. */
export function nummerZumVergleich(nummer: string | null | undefined): string {
  return (nummer ?? '').replace(/\s+/g, '').replace(/^0+/, '').toUpperCase()
}

/** The Buchungen the server did not name: those still without a Beleg first, then the newest. */
export function restOrdnen<T extends Kandidat>(kandidaten: readonly T[]): T[] {
  return [...kandidaten].sort((a, b) => Number(a.mitBeleg) - Number(b.mitBeleg) || b.belegdatum.localeCompare(a.belegdatum))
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
