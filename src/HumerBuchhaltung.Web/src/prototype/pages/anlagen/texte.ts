import { formatDate } from '../../../ui/format.ts'

// The few sentences about the end of a plan that the register, the sums and the plan share.
// Only words: every year and amount in them comes from the server.

/** What a register line and a plan say about the end. */
export interface Ende {
  letztesJahr: number
  endetDurchAbgang: boolean
  abgangDatum: string | null
}

/** "Abgeschrieben mit Ende 2032", "Abgeschrieben seit Ende 2022" or "Ausgeschieden am 20.09.2026". */
export function endeInWorten(ende: Ende, jahr: number): string {
  if (ende.endetDurchAbgang && ende.abgangDatum) return `Ausgeschieden am ${formatDate(ende.abgangDatum)}`
  return ende.letztesJahr < jahr ? `Abgeschrieben seit Ende ${ende.letztesJahr}` : `Abgeschrieben mit Ende ${ende.letztesJahr}`
}
