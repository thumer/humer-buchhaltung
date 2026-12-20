import type { BuchungKurzform, BuchungView, GeschaeftsfallStaerke, Herkunft, ZusammenfuehrungFolgen } from '../api/buchungen.ts'
import { buchungHerkunft } from '../prototype/buchung/herkunftTexte.ts'
import { zahlungswege } from '../prototype/buchung/werte.ts'
import { formatDate } from '../ui/format.ts'

// The words of the page „Mögliche Doppelte“ (docs/DOPPELTE.md). Everything decided – which pair, which one stays, what
// merging does – comes from the server; here it is only named.

/** The address of the page: `paar` is the Buchung that stays in the pair to scroll to and focus. */
export interface DoppelteSuche {
  paar?: string
}

export function validateDoppelteSuche(search: Record<string, unknown>): DoppelteSuche {
  const paar = search['paar']
  return typeof paar === 'string' && paar.trim() !== '' ? { paar } : {}
}

/** How sure the server is, as a person says it. */
export const staerkeText: Record<GeschaeftsfallStaerke, string> = {
  Sicher: 'sicher',
  Wahrscheinlich: 'wahrscheinlich',
  Moeglich: 'möglicherweise',
}

export function grossGeschrieben(text: string): string {
  return text.charAt(0).toLocaleUpperCase('de-AT') + text.slice(1)
}

/** „Sie bekommt von der anderen den Beleg, die Bankzeile und die Zahlung.“: what the server's `folgen` move, in words. */
export function dazuSatz(folgen: ZusammenfuehrungFolgen): string {
  const teile = [
    folgen.belegeDazu.length === 1 ? 'den Beleg' : folgen.belegeDazu.length > 1 ? `${folgen.belegeDazu.length} Belege` : undefined,
    folgen.bankzeilenDazu.length === 1 ? 'die Bankzeile' : folgen.bankzeilenDazu.length > 1 ? `${folgen.bankzeilenDazu.length} Bankzeilen` : undefined,
    folgen.zahlung === 'Uebernommen' ? 'die Zahlung' : undefined,
  ].filter((teil) => teil !== undefined)
  if (teile.length === 0) return 'Von der anderen kommt nichts dazu.'
  const liste = teile.length === 1 ? teile[0] : `${teile.slice(0, -1).join(', ')} und ${teile.at(-1)}`
  return `Sie bekommt von der anderen ${liste}.`
}

/** „aus Bankzeile“, or nothing for an origin without words. */
export function herkunftKurz(herkunft: Herkunft): string | undefined {
  return Object.hasOwn(buchungHerkunft, herkunft) ? buchungHerkunft[herkunft].kurz : undefined
}

/** „Bank“, „Bar“, „Privat ausgelegt“. */
export function zahlungswegText(buchung: Pick<BuchungKurzform, 'zahlungsweg'>): string {
  return zahlungswege[buchung.zahlungsweg].label
}

/** „4. Quartal 2026“ for the period „2026-Q4“ the server sends; anything else as it came. */
export function zeitraumText(zeitraum: string): string {
  const match = /^(\d{4})-Q([1-4])$/.exec(zeitraum)
  return match ? `${match[2]}. Quartal ${match[1]}` : zeitraum
}

/** „0000482915 vom 17.11.2026“: a Buchung named in a sentence. */
export function buchungName(buchung: Pick<BuchungKurzform | BuchungView, 'belegnummer' | 'belegdatum'>): string {
  return `${buchung.belegnummer ? `${buchung.belegnummer} ` : 'ohne Beleg-Nr. '}vom ${formatDate(buchung.belegdatum)}`
}
