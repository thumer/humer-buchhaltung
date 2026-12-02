/** The scope in the address besides the year: a Voranmeldungszeitraum („2026-Q3“, „2026-07“); without it the whole year. */
export interface PruefungSuche {
  zeitraum?: string
}

export function validatePruefungSuche(search: Record<string, unknown>): PruefungSuche {
  const zeitraum = search['zeitraum']
  return typeof zeitraum === 'string' && /^\d{4}-(Q[1-4]|\d{2})$/.test(zeitraum) ? { zeitraum } : {}
}
