import type { BuchungArt, BuchungStatus } from './model.ts'

// What the prototype pages keep in the address besides the year, so that a link or a reload
// shows the same selection again and every number on the start page can lead to its list.
// Unknown or malformed values are dropped instead of failing the page.

type Search = Record<string, unknown>

function text(value: unknown): string | undefined {
  return typeof value === 'string' && value.trim() !== '' ? value : undefined
}

function oneOf<T extends string>(value: unknown, allowed: readonly T[]): T | undefined {
  return allowed.find((entry) => entry === value)
}

/** Leaves out empty keys, so that the address only shows what was chosen. */
function defined<T extends object>(values: T): T {
  return Object.fromEntries(Object.entries(values).filter(([, value]) => value !== undefined)) as T
}

const arten: readonly BuchungArt[] = ['Einnahme', 'Ausgabe']
const status: readonly BuchungStatus[] = ['Vorschlag', 'Geprueft', 'Gemeldet', 'Festgeschrieben']

/** Filters of the Buchungsliste. `zeitraum` is a Meldezeitraum ID ("2026-Q3"). */
export interface BuchungenSuche {
  zeitraum?: string
  art?: BuchungArt
  status?: BuchungStatus
  partner?: string
  kategorie?: string
  suche?: string
  ohneBeleg?: boolean
}

export function validateBuchungenSuche(search: Search): BuchungenSuche {
  return defined({
    zeitraum: text(search['zeitraum']),
    art: oneOf(search['art'], arten),
    status: oneOf(search['status'], status),
    partner: text(search['partner']),
    kategorie: text(search['kategorie']),
    suche: text(search['suche']),
    ohneBeleg: search['ohneBeleg'] === true || search['ohneBeleg'] === 'true' ? true : undefined,
  })
}

/** A new Buchung can start from a Vorlage or from a Beleg, or just as income or expense. */
export interface BuchungNeuSuche {
  vorlage?: string
  beleg?: string
  art?: BuchungArt
}

export function validateBuchungNeuSuche(search: Search): BuchungNeuSuche {
  return defined({ vorlage: text(search['vorlage']), beleg: text(search['beleg']), art: oneOf(search['art'], arten) })
}

/** The Eingangsvorgang opened in the Eingang. */
export function validateEingangSuche(search: Search): { vorgang?: string } {
  return defined({ vorgang: text(search['vorgang']) })
}

/** The Beleg shown in the Belegprüfung. */
export function validateBelegSuche(search: Search): { beleg?: string } {
  return defined({ beleg: text(search['beleg']) })
}

/** The Wirtschaftsgut whose plan is open in the asset register. */
export function validateAnlagenSuche(search: Search): { wirtschaftsgut?: string } {
  return defined({ wirtschaftsgut: text(search['wirtschaftsgut']) })
}

/** The Meldezeitraum shown in the UVA ("2026-Q4"); without one the page picks the running one. */
export function validateUvaSuche(search: Search): { zeitraum?: string } {
  return defined({ zeitraum: text(search['zeitraum']) })
}
