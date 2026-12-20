import type { BuchungArt, BuchungStatus, IsoDate } from './model.ts'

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

/** The states of a Buchung in the order of its life. */
export const buchungStatus: readonly BuchungStatus[] = ['Vorschlag', 'Geprueft', 'Gemeldet', 'Festgeschrieben']

function isoDate(value: unknown): IsoDate | undefined {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : undefined
}

/** Columns the Buchungsliste sorts by, with the direction: "brutto-ab" is the largest first. */
export const sortierungen = ['datum-auf', 'datum-ab', 'netto-auf', 'netto-ab', 'ust-auf', 'ust-ab', 'brutto-auf', 'brutto-ab'] as const
export type Sortierung = (typeof sortierungen)[number]

function flag(value: unknown): true | undefined {
  return value === true || value === 'true' ? true : undefined
}

/**
 * Filters and order of the Buchungsliste. `zeitraum` is a Meldezeitraum ID ("2026-Q3");
 * `markiert` is the Buchung just saved, marked in the list until the filters change.
 * `unbezahlt`: only Buchungen without payment; `ohneBankzeile`: paid by bank, but no bank line
 * proves it; `doppelt`: a Buchung ID, shown together with the rows that may be the same case.
 */
export interface BuchungenSuche {
  zeitraum?: string
  art?: BuchungArt
  status?: BuchungStatus
  partner?: string
  kategorie?: string
  suche?: string
  ohneBeleg?: boolean
  unbezahlt?: boolean
  ohneBankzeile?: boolean
  doppelt?: string
  /** Left out for the usual order by date, oldest first. */
  sortierung?: Sortierung
  markiert?: string
}

export function validateBuchungenSuche(search: Search): BuchungenSuche {
  return defined({
    zeitraum: text(search['zeitraum']),
    art: oneOf(search['art'], arten),
    status: oneOf(search['status'], buchungStatus),
    partner: text(search['partner']),
    kategorie: text(search['kategorie']),
    suche: text(search['suche']),
    ohneBeleg: flag(search['ohneBeleg']),
    unbezahlt: flag(search['unbezahlt']),
    ohneBankzeile: flag(search['ohneBankzeile']),
    doppelt: text(search['doppelt']),
    sortierung: oneOf(search['sortierung'], sortierungen),
    markiert: text(search['markiert']),
  })
}

/**
 * A new Buchung can start from a Vorlage (for a missing period with its `leistungsdatum`), from
 * a Beleg, from a Vorgang of the Eingang, or just as income or expense.
 */
export interface BuchungNeuSuche {
  vorlage?: string
  leistungsdatum?: IsoDate
  beleg?: string
  vorgang?: string
  art?: BuchungArt
}

export function validateBuchungNeuSuche(search: Search): BuchungNeuSuche {
  return defined({
    vorlage: text(search['vorlage']),
    leistungsdatum: isoDate(search['leistungsdatum']),
    beleg: text(search['beleg']),
    vorgang: text(search['vorgang']),
    art: oneOf(search['art'], arten),
  })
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
