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
}

/** All rule sets, oldest first. They change only with a new release, so they are fetched once. */
export const regelwerkeQuery = queryOptions({
  queryKey: ['regelwerke'] as const,
  queryFn: ({ signal }) => api<Regelwerk[]>('/regelwerke', { signal }),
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
