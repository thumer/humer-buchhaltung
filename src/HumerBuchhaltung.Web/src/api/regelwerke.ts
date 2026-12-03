import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

// The rule sets per year, as the server knows them (GET /api/regelwerke). Every picker takes its
// choices from here – the Stammdaten forms as well as the Buchung form – so that the web app never
// keeps a copy of Steuerschlüssel, lines or kinds of cost of its own.

/** Whether something is for an Einnahme or an Ausgabe. */
export type Seite = 'Einnahme' | 'Ausgabe'

export interface SteuerschluesselInfo {
  /** Stable code stored with a Buchung or Vorlage: "USt20", "RC", "VSt0". */
  code: string
  art: Seite
  /** The rate printed on the Beleg; 0 when the Beleg shows no Umsatzsteuer. */
  satzProzent: number
  label: string
  erklaerung: string
  /** Whether the Umsatzsteuer of such a position is claimed back as Vorsteuer. */
  vorsteuerabzug: boolean
  /** Set when the key belongs to one line only (the Eigenverbrauch): never offered in the general pickers. */
  nurFuerZeile?: string | null
  /** For an innergemeinschaftlicher Erwerb the rate of the Erwerbsteuer the server calculates; else 0. */
  erwerbsteuerProzent: number
}

export interface AuswertungszeileInfo {
  /** Stable code stored with a Kategorie: "Erloese", "Instandhaltung". */
  code: string
  art: Seite
  label: string
  erklaerung: string
}

export interface KostenartInfo {
  code: string
  label: string
  hinweis: string
}

export interface Regelwerk {
  jahr: number
  steuerschluessel: SteuerschluesselInfo[]
  auswertungszeilen: AuswertungszeileInfo[]
  nichtAnsetzbareKostenarten: KostenartInfo[]
  /** Values carried forward unverified because what applies to the year was not yet published; empty when none. */
  vorlaeufig: { bereich: 'Uva' | 'EinnahmenAusgaben' | 'Fahrten' | 'Anlagen' | 'Sozialversicherung' | 'Veranlagung'; text: string }[]
}

/** All rule sets, oldest first. They change only with a new release, so they are fetched once. */
export const regelwerkeQuery = queryOptions({
  queryKey: ['regelwerke'] as const,
  queryFn: ({ signal }) => api<Regelwerk[]>('/regelwerke', { signal }),
  staleTime: Infinity,
})

/** Which amount of a position was typed from the Beleg. */
export type Betragsart = 'Brutto' | 'Netto'

/** One position as it is being typed. `umsatzsteuer` only once the tax printed on the Beleg was typed. */
export interface BetragsEingabe {
  steuerschluessel?: string
  betragsart?: Betragsart
  betrag?: number
  umsatzsteuer?: number
  privatanteilProzent?: number
}

/**
 * The amounts of one position as they would be saved; `berechneteUmsatzsteuer` is what the rate gives,
 * a proposal and check. With a private share, its business part of the net amount and of the Vorsteuer,
 * and of the gross amount (what counts where no Vorsteuer is deducted at all).
 */
export interface PositionsBetraege {
  netto: number
  umsatzsteuer: number
  brutto: number
  berechneteUmsatzsteuer: number
  betrieblichNetto: number | null
  abziehbareVorsteuer: number | null
  betrieblichBrutto?: number | null
  /** For an innergemeinschaftlicher Erwerb: the Erwerbsteuer the server calculates on the net amount (information). */
  erwerbsteuer?: number | null
}

/** Per position the amounts, null while key or amount are missing; and the total of those known. */
export interface BetragsAntwort {
  positionen: (PositionsBetraege | null)[]
  summe: { netto: number; umsatzsteuer: number; brutto: number }
}

/**
 * Netto, Umsatzsteuer and Brutto of positions being typed, calculated by the server with the rule set
 * of `jahr` – the web app does no tax arithmetic. A POST, because amounts of a Beleg never belong in an
 * address. The same question always gets the same answer, so answers are kept for the session.
 */
export const betraegeQuery = (jahr: number, positionen: readonly BetragsEingabe[]) =>
  queryOptions({
    queryKey: ['regelwerke', jahr, 'betraege', positionen] as const,
    queryFn: ({ signal }) => api<BetragsAntwort>(`/regelwerke/${jahr}/betraege`, { body: { positionen }, signal }),
    staleTime: Infinity,
  })

/** The rule set of exactly `jahr`, or undefined when that year has none (nothing can be booked into it). */
export function regelwerkDesJahres(regelwerke: readonly Regelwerk[], jahr: number): Regelwerk | undefined {
  return regelwerke.find((regelwerk) => regelwerk.jahr === jahr)
}

/** The rule set of `jahr`, or the newest one before it; the newest when `jahr` lies before all of them. */
export function regelwerkFor(regelwerke: readonly Regelwerk[], jahr: number): Regelwerk | undefined {
  const known = [...regelwerke].sort((a, b) => a.jahr - b.jahr)
  return known.filter((regelwerk) => regelwerk.jahr <= jahr).at(-1) ?? known.at(-1)
}

/** A kind of cost by its code, from the newest rule set that has it. */
export function kostenartFor(regelwerke: readonly Regelwerk[], code: string): KostenartInfo | undefined {
  return [...regelwerke]
    .sort((a, b) => b.jahr - a.jahr)
    .flatMap((regelwerk) => regelwerk.nichtAnsetzbareKostenarten)
    .find((kostenart) => kostenart.code === code)
}
