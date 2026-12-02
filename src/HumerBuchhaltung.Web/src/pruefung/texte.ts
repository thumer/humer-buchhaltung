import type { PruefSchwere, PruefZahlen } from '../api/pruefung.ts'
import { formatCount } from '../ui/format.ts'

/** The order of the screen: errors first. */
export const schwereReihenfolge: readonly PruefSchwere[] = ['Fehler', 'BitteAnsehen', 'Hinweis']

export const schwereTitel: Record<PruefSchwere, string> = {
  Fehler: 'Fehler',
  BitteAnsehen: 'Bitte ansehen',
  Hinweis: 'Hinweise',
}

export const schwereLead: Record<PruefSchwere, string> = {
  Fehler: 'Das stimmt so nicht und verändert eine Zahl. Bitte vor dem Melden berichtigen.',
  BitteAnsehen: 'Wahrscheinlich ein Versehen. Bitte ansehen; stimmt es so, als bewusst so vermerken.',
  Hinweis: 'Gut zu wissen, oft richtig so.',
}

export const schwereTon: Record<PruefSchwere, 'danger' | 'warning' | 'neutral'> = {
  Fehler: 'danger',
  BitteAnsehen: 'warning',
  Hinweis: 'neutral',
}

/** „3 Fehler, 5 bitte ansehen, 2 Hinweise“, or „Nichts Auffälliges“; plain hints only when nothing else is open. */
export function zahlenText(zahlen: PruefZahlen): string {
  const teile = [
    zahlen.fehler > 0 ? formatCount(zahlen.fehler, 'Fehler', 'Fehler') : null,
    zahlen.bitteAnsehen > 0 ? `${zahlen.bitteAnsehen} bitte ansehen` : null,
    zahlen.hinweise > 0 ? formatCount(zahlen.hinweise, 'Hinweis', 'Hinweise') : null,
  ].filter((teil): teil is string => teil !== null)
  return teile.length === 0 ? 'Nichts Auffälliges' : teile.join(', ')
}
