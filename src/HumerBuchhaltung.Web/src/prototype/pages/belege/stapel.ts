import type { Beleg } from '../../../api/belege.ts'
import type { BuchungEingabe } from '../../model.ts'

// The pile of the Belegprüfung: which Beleg comes next, and what the form starts with.

/** Keys to the next and the previous Beleg; the plain letter outside fields, with Alt also inside. */
export const tastenWeiter = ['j', 'Alt+j'] as const
export const tastenZurueck = ['k', 'Alt+k'] as const

/** What was just done, with the way to the Buchung or the Vorschlag in the Eingang it became, or to the Beleg in the Mandant it was moved to. */
export interface Zuletzt {
  text: string
  buchungId?: string
  vorschlagId?: string
  verschoben?: { mandantId: string; belegId: string }
}

/**
 * The Beleg after `aktuellId` in the pile, wrapping round to the first, so that skipped ones
 * come back. Undefined when no other one waits.
 */
export function naechster<T extends { id: string }>(order: readonly T[], aktuellId: string | undefined, schritt: 1 | -1 = 1): T | undefined {
  const andere = order.filter((beleg) => beleg.id !== aktuellId)
  if (andere.length === 0) return undefined
  const index = order.findIndex((beleg) => beleg.id === aktuellId)
  if (index < 0) return schritt === 1 ? andere[0] : andere[andere.length - 1]
  return order[(index + schritt + order.length) % order.length]
}

/** The ISO day of a moment in this browser's time zone. */
function tagVon(zeitpunkt: string): string {
  const datum = new Date(zeitpunkt)
  return `${datum.getFullYear()}-${String(datum.getMonth() + 1).padStart(2, '0')}-${String(datum.getDate()).padStart(2, '0')}`
}

/**
 * What the form starts with. Nothing is recognised on a Beleg yet (that comes with a later stage),
 * so only sensible defaults: an Ausgabe dated the day the Beleg arrived, paid in cash when it was
 * photographed on the phone, from the bank otherwise.
 */
export function startVon(beleg: Pick<Beleg, 'herkunft' | 'eingegangenAm'>): BuchungEingabe {
  return {
    art: 'Ausgabe',
    partnerId: '',
    belegnummer: '',
    belegdatum: tagVon(beleg.eingegangenAm),
    zahlungsweg: beleg.herkunft === 'Foto' ? 'Bar' : 'Bank',
    // A file the application made is booked by hand like any other Beleg.
    herkunft: beleg.herkunft === 'Erzeugt' ? 'Manuell' : beleg.herkunft,
    positionen: [],
  }
}
