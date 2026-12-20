import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from './client.ts'
import type { UvaVergleich } from './uva.ts'

// Closing a year as the server sends it. The checklist, what hinders and what closing would festschreiben are
// calculated by the server; the page only shows them and sends the state it showed back with the closing.

/** What a point of the checklist is about; the page leads from each to the place where it is done. */
export type PruefpunktArt =
  | 'JahrVorbei'
  | 'Eingang'
  | 'Uva'
  | 'Belege'
  | 'OhneBeleg'
  | 'Unbezahlt'
  | 'Anlagen'
  | 'Eigenverbrauch'
  | 'Fahrten'
  | 'Vorjahr'
  | 'Jahresmappe'
  | 'Pruefung'
  | 'Bank'

/** Erledigt: nothing to do. Hinweis: worth a look, closing is possible. Hindert: closing is refused until it is done. */
export type PruefpunktStand = 'Erledigt' | 'Hinweis' | 'Hindert'

export interface Pruefpunkt {
  art: PruefpunktArt
  stand: PruefpunktStand
  titel: string
  text: string
  anzahl: number | null
  betrag: number | null
  /** The first UVA period concerned ("2026-Q4"). */
  zeitraum: string | null
}

export interface JahresabschlussView {
  abgeschlossenAm: string
  abgeschlossenVon: string | null
  notiz: string | null
  festgeschrieben: number
}

export interface JahresabschlussStand {
  jahr: number
  heute: string
  /** The Mandant determines a profit in the year: only then there is anything to close. */
  gewinnermittlung: boolean
  fruehestensAm: string
  /** 31 December, seven years later (§ 132 BAO). */
  aufbewahrenBis: string
  /** Set once the year is closed; the checklist is empty then. */
  abschluss: JahresabschlussView | null
  abschliessbar: boolean
  festzuschreiben: number
  bleibenOffen: number
  punkte: Pruefpunkt[]
  /** Identifies exactly this state; the closing sends it back and is refused when anything changed since. */
  stand: string
  /** While open: each reported period of the year whose books differ from its report – a note, never a hindrance. */
  uvaDifferenzen?: JahresabschlussUvaDifferenz[]
  /** The reported periods of the year added up, as reported against the books; null while none is reported. */
  uvaVergleich?: UvaVergleich | null
}

/** Kennzahl 095 of a reported period as reported and by the books, signed (positive Zahllast), and the difference. */
export interface JahresabschlussUvaDifferenz {
  kennung: string
  bezeichnung: string
  gemeldet: number
  lautBuechern: number
  differenz: number
}

export const jahresabschlussKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'jahresabschluss'] as const,
  jahr: (mandantId: string, jahr: number) => [...jahresabschlussKeys.all(mandantId), jahr] as const,
}

const base = (mandantId: string) => `/mandanten/${mandantId}/jahresabschluss`

export const jahresabschlussQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: jahresabschlussKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<JahresabschlussStand>(`${base(mandantId)}/${jahr}`, { signal }),
  })

/**
 * Closes the year for good. Refused (409) when something hinders, the state changed since it was read, or the year is
 * closed already. Everything of the Mandant reloads afterwards: Buchungen are festgeschrieben, pages show the year as closed.
 */
export function useJahrAbschliessen(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ jahr, stand, notiz }: { jahr: number; stand: string; notiz: string }) =>
      api<JahresabschlussStand>(`${base(mandantId)}/${jahr}`, { body: { bestaetigt: true, stand, notiz: notiz.trim() === '' ? null : notiz.trim() } }),
    onSuccess: async (stand) => {
      queryClient.setQueryData(jahresabschlussKeys.jahr(mandantId, stand.jahr), stand)
      await queryClient.invalidateQueries({ queryKey: ['mandanten', mandantId] })
    },
  })
}
