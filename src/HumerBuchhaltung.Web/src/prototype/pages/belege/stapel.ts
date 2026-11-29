import { sicherheitAusErkannt, type FeldSicherheit } from '../../buchung/werte.ts'
import type { Beleg, BuchungEingabe, PrototypStammdaten } from '../../model.ts'

// The pile of the Belegprüfung: which Beleg comes next, and what the form starts with.

/** Keys to the next and the previous Beleg; the plain letter outside fields, with Alt also inside. */
export const tastenWeiter = ['j', 'Alt+j'] as const
export const tastenZurueck = ['k', 'Alt+k'] as const

/** What was just done, with the way to the Buchung it became, if it became one. */
export interface Zuletzt {
  text: string
  buchungId?: string
}

/**
 * The Beleg after `aktuellId` in the pile, wrapping round to the first, so that skipped ones
 * come back. Undefined when no other one waits.
 */
export function naechster(order: readonly Beleg[], aktuellId: string | undefined, schritt: 1 | -1 = 1): Beleg | undefined {
  const andere = order.filter((beleg) => beleg.id !== aktuellId)
  if (andere.length === 0) return undefined
  const index = order.findIndex((beleg) => beleg.id === aktuellId)
  if (index < 0) return schritt === 1 ? andere[0] : andere[andere.length - 1]
  return order[(index + schritt + order.length) % order.length]
}

/**
 * What the form starts with: the recognised proposal or, for a photo nothing was read from,
 * at least number and dates as printed. Marks only exist for what was recognised.
 */
export function startVon(beleg: Beleg): { eingabe: BuchungEingabe; sicherheit: FeldSicherheit | undefined } {
  if (beleg.vorschlag) {
    return {
      eingabe: { ...beleg.vorschlag, belegId: beleg.id },
      sicherheit: sicherheitAusErkannt(beleg.erkannteFelder, beleg.vorschlag.positionen.length),
    }
  }
  return {
    eingabe: {
      art: 'Ausgabe',
      partnerId: '',
      belegnummer: beleg.nummer,
      belegdatum: beleg.datum,
      leistungsdatum: beleg.leistungsdatum,
      // A receipt photographed on the phone was mostly paid in cash.
      zahlungsweg: beleg.art === 'Foto' ? 'Bar' : 'Bank',
      herkunft: beleg.quelle,
      belegId: beleg.id,
      positionen: [],
    },
    sicherheit: undefined,
  }
}

/** The name the Beleg goes by: the recognised partner, else the issuer as printed. */
export function belegName(beleg: Beleg, stammdaten: PrototypStammdaten): string {
  const partner = stammdaten.partner.find((entry) => entry.id === beleg.vorschlag?.partnerId)
  if (partner) return partner.name
  return beleg.aussteller.name.trim() || 'Unbekannter Aussteller'
}
