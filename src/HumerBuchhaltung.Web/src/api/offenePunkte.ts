import { queryOptions, useQuery } from '@tanstack/react-query'
import { api } from './client.ts'
import type { UvaZeitraum } from './uva.ts'
import type { FehlendeBuchung } from './vorlagen.ts'

// „Was ist zu tun?“ for a Mandant and a year, as the server composes it from the services that own
// each figure. Every count is the length of the list it leads to; the page only shows and links.
// Amounts are euros with two decimals, dates ISO days ("2026-11-30") in Austria.

/** Things that wait for a person: how many, and the day the oldest one came in. */
export interface Wartend {
  anzahl: number
  aeltester: string | null
}

/** Buchungen of the year without Beleg (a Storno needs none), as the Buchungsliste shows them with „ohne Beleg“. */
export interface OhneBeleg {
  anzahl: number
  /** Gross amounts of their positions, added up. */
  summe: number
}

export type FristArt = 'Uva'

/** Something due. `tageBis` counts from today and is negative once passed; a UVA leads to its period. */
export interface Frist {
  art: FristArt
  titel: string
  faelligAm: string
  tageBis: number
  ueberfaellig: boolean
  /** The year of the period, for the address of the UVA page. */
  jahr: number
  /** The UVA period, "2026-Q4". */
  zeitraum: string | null
}

/** How many of the Buchungen the Vorlagen expect in the running period are there. */
export interface VorlagenStand {
  erwartet: number
  da: number
}

/**
 * The period today falls into: the UVA period, or the calendar quarter without UVA. `uva` is null
 * without UVA; its `ergebnis` is null for a year without rule set.
 */
export interface LaufenderZeitraum {
  bezeichnung: string
  von: string
  bis: string
  uva: UvaZeitraum | null
  vorlagen: VorlagenStand
}

/** What the start page puts first; the server decides by the accepted order. */
export type NaechsterSchritt = 'Eingang' | 'Belege' | 'Frist' | 'Fehlend' | 'OhneBeleg' | 'Erledigt'

export interface OffenePunkte {
  jahr: number
  /** Today in Austria. */
  heute: string
  /** Vorschläge waiting for a confirmation, whatever their year. */
  eingang: Wartend
  /** Belege waiting for the Belegprüfung, whatever their year. */
  belege: Wartend
  ohneBeleg: OhneBeleg
  /** Expected Buchungen of the year that are missing, after the grace period. */
  fehlend: FehlendeBuchung[]
  /** What is due, earliest first, whatever year is chosen. */
  fristen: Frist[]
  /** Only when today lies in the chosen year. */
  laufend: LaufenderZeitraum | null
  naechsterSchritt: NaechsterSchritt
}

export const offenePunkteKeys = {
  jahr: (mandantId: string, jahr: number) => ['mandanten', mandantId, 'offene-punkte', jahr] as const,
}

/**
 * Asked anew on every visit of the start page: what it shows changes with every Buchung, Beleg,
 * Vorlage and report elsewhere, and the answer is cheap.
 */
export const offenePunkteQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: offenePunkteKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<OffenePunkte>(`/mandanten/${mandantId}/offene-punkte?jahr=${jahr}`, { signal }),
    staleTime: 0,
  })

export function useOffenePunkte(mandantId: string, jahr: number) {
  return useQuery(offenePunkteQuery(mandantId, jahr))
}
