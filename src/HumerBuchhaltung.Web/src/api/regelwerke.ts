import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

// The rule sets per year, as the server knows them. Pickers take their choices from here, so that
// the web app never keeps a copy of Steuerschlüssel or lines of its own.

export type Seite = 'Einnahme' | 'Ausgabe'

export interface SteuerschluesselOption {
  /** Stable code stored with a Buchung or Vorlage: "USt20", "RC", "VSt0". */
  code: string
  kind: Seite
  ratePercent: number
  label: string
  explanation: string
}

export interface AuswertungszeileOption {
  /** Stable code stored with a Kategorie: "Erloese", "Instandhaltung". */
  code: string
  kind: Seite
  label: string
  explanation: string
}

export interface KostenartOption {
  code: string
  label: string
  hint: string
}

export interface Regelwerk {
  jahr: number
  steuerschluessel: SteuerschluesselOption[]
  auswertungszeilen: AuswertungszeileOption[]
  nichtAnsetzbareKostenarten: KostenartOption[]
}

/** All rule sets, oldest first. They change only with a new release, so they are fetched once. */
export const regelwerkeQuery = queryOptions({
  queryKey: ['regelwerke'] as const,
  queryFn: ({ signal }) => api<Regelwerk[]>('/regelwerke', { signal }),
  staleTime: Infinity,
})

/** The rule set of `jahr`, or the newest one before it; the newest when `jahr` lies before all of them. */
export function regelwerkFor(regelwerke: readonly Regelwerk[], jahr: number): Regelwerk | undefined {
  const known = [...regelwerke].sort((a, b) => a.jahr - b.jahr)
  return known.filter((regelwerk) => regelwerk.jahr <= jahr).at(-1) ?? known.at(-1)
}

/** A kind of cost by its code, from the newest rule set that has it. */
export function kostenartFor(regelwerke: readonly Regelwerk[], code: string): KostenartOption | undefined {
  return [...regelwerke]
    .sort((a, b) => b.jahr - a.jahr)
    .flatMap((regelwerk) => regelwerk.nichtAnsetzbareKostenarten)
    .find((kostenart) => kostenart.code === code)
}
