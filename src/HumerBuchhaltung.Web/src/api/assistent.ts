import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { buchungenKeys, type BuchungArt, type Zahlungsweg } from './buchungen.ts'
import { api } from './client.ts'
import { vorschlaegeKeys } from './vorschlaege.ts'

// The Assistent of a Mandant as the server sends it: shared threads, messages with the Vorgänge they cite, and the
// cards of the answers. The page calculates nothing; every amount on a card comes from the Fachkern.

export interface AssistentVerbrauch {
  /** „2026-12“ */
  monat: string
  tokens: number
  limit: number
  limitErreicht: boolean
  /** Rough estimate from the configured prices; null when none are set. */
  euro: number | null
  /** Date and source of the prices. */
  preisStand: string | null
  /** The Steuerwissen (vectors of the Unterlagen and of the questions searched) apart, against a limit of its own; `euro` covers both. */
  steuerwissenTokens: number
  steuerwissenLimit: number
  steuerwissenLimitErreicht: boolean
  /** Pages of scanned Unterlagen read this month, against a limit of their own; `euro` covers them too. */
  texterkennungSeiten: number
  texterkennungLimit: number
  texterkennungLimitErreicht: boolean
  /** Tokens of the cheap tier of the model (pre-check of mailbox attachments), against a limit of their own; `euro` covers them too. */
  guenstigTokens: number
  guenstigLimit: number
  guenstigLimitErreicht: boolean
}

export interface AssistentStatus {
  verfuegbar: boolean
  quelle: string | null
  verbrauch: AssistentVerbrauch
}

export interface AssistentThreadKopf {
  id: string
  titel: string
  angelegtAm: string
  angelegtVon: string
  zuletztAktivAm: string
  archiviert: boolean
  nachrichten: number
  laeuft: boolean
  version: number
  /** The Prüfhinweis the thread was opened for („Im Assistenten klären“); the way back to it. */
  pruefhinweis: AssistentPruefhinweisBezug | null
}

/** A Prüfhinweis by the year and period of its Prüfung (`zeitraum` null: the year) and its key. */
export interface AssistentPruefhinweisBezug {
  jahr: number
  zeitraum: string | null
  schluessel: string
}

/** A new thread: its title, and the Prüfhinweis it is opened for, if any. */
export interface NeuerThread {
  titel: string | null
  pruefhinweis?: AssistentPruefhinweisBezug
}

export type VerweisArt =
  | 'Buchung'
  | 'Vorschlag'
  | 'Beleg'
  | 'Uva'
  | 'Wirtschaftsgut'
  | 'Rechnung'
  | 'Vermittlungsfall'
  | 'EinnahmenAusgaben'
  | 'Fahrten'
  | 'Eigenverbrauch'
  | 'Geschaeftspartner'
  | 'Kategorie'
  /** A section of a general Unterlage; `kennung` is "<Unterlage>:<Abschnitt>". */
  | 'Unterlage'
  /** A section of a Unterlage or note of the Mandant; `kennung` as above. */
  | 'EigeneUnterlage'
  | 'Veranlagung'
  | 'Pruefung'

/** A Vorgang an answer cites: its mark in the text („V3“), where it leads, and what it is called. */
export interface AssistentVerweis {
  ref: string
  art: VerweisArt
  kennung: string
  bezeichnung: string
  jahr: number | null
  /** Set when the cited Unterlage was deleted for good since: the label stays, the way to it is gone. */
  nichtMehrHinterlegt?: boolean
}

export interface KartenPosition {
  nr: number | null
  bezeichnung: string | null
  kategorieId: string
  kategorieName: string
  alteKategorieId: string | null
  alteKategorieName: string | null
  steuerschluessel: string | null
  netto: number | null
  umsatzsteuer: number | null
  brutto: number | null
}

export interface KartenInhalt {
  art: BuchungArt
  geschaeftspartnerId: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  begruendung: string | null
  positionen: KartenPosition[]
  belegId: string | null
  /** The file name of the Beleg that goes along into the Eingang. */
  belegName: string | null
}

export type KartenArt = 'BuchungAnlegen' | 'KategorieAendern'
export type KartenStand = 'Offen' | 'Uebernommen' | 'Verworfen' | 'NichtMehrMoeglich'

export interface AssistentKarte {
  id: string
  art: KartenArt
  stand: KartenStand
  inhalt: KartenInhalt
  /** The Buchung a change of the Kategorie is about. */
  buchungId: string | null
  /** What taking it over produced: the Vorschlag in the Eingang, or the changed Buchung. */
  ergebnisId: string | null
  erledigtVon: string | null
  erledigtAm: string | null
  grund: string | null
  version: number
}

export type NachrichtArt = 'Frage' | 'Antwort' | 'Fehler' | 'Limit'

export interface AssistentNachricht {
  id: string
  rolle: 'Person' | 'Assistent'
  art: NachrichtArt
  verfasser: string | null
  erstelltAm: string
  /** Marks like „[V1]“ stand for the Vorgänge in `verweise`. */
  text: string
  verweise: AssistentVerweis[]
  schritte: string[]
  karten: AssistentKarte[]
  tokens: number
}

/** An answer that is being written: since when, for whom, and what the Assistent does right now. */
export interface AssistentLauf {
  seit: string
  fuer: string | null
  schritt: string | null
}

export interface AssistentThread {
  kopf: AssistentThreadKopf
  nachrichten: AssistentNachricht[]
  lauf: AssistentLauf | null
}

const base = (mandantId: string) => `/mandanten/${mandantId}/assistent`

export const assistentKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'assistent'] as const,
  status: (mandantId: string) => [...assistentKeys.all(mandantId), 'status'] as const,
  threads: (mandantId: string, archiviert: boolean) => [...assistentKeys.all(mandantId), 'threads', archiviert] as const,
  thread: (mandantId: string, id: string) => [...assistentKeys.all(mandantId), 'thread', id] as const,
}

export const assistentStatusQuery = (mandantId: string) =>
  queryOptions({
    queryKey: assistentKeys.status(mandantId),
    queryFn: ({ signal }) => api<AssistentStatus>(base(mandantId), { signal }),
  })

export const assistentThreadsQuery = (mandantId: string, archiviert: boolean) =>
  queryOptions({
    queryKey: assistentKeys.threads(mandantId, archiviert),
    queryFn: ({ signal }) => api<AssistentThreadKopf[]>(`${base(mandantId)}/threads${archiviert ? '?archiviert=true' : ''}`, { signal }),
  })

export const assistentThreadQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: assistentKeys.thread(mandantId, id),
    queryFn: ({ signal }) => api<AssistentThread>(`${base(mandantId)}/threads/${id}`, { signal }),
  })

export function useCreateThread(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (eingabe: string | null | NeuerThread) =>
      api<AssistentThread>(`${base(mandantId)}/threads`, { body: eingabe !== null && typeof eingabe === 'object' ? eingabe : { titel: eingabe } }),
    onSuccess: async (thread) => {
      queryClient.setQueryData(assistentKeys.thread(mandantId, thread.kopf.id), thread)
      await queryClient.invalidateQueries({ queryKey: assistentKeys.threads(mandantId, false) })
    },
  })
}

/** Renames or archives (or takes back) a thread; refused (409) when it changed since `version`. */
export function useUpdateThread(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, ...aenderung }: { id: string; titel?: string; archiviert?: boolean; version: number }) =>
      api<AssistentThreadKopf>(`${base(mandantId)}/threads/${id}`, { method: 'PUT', body: aenderung }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: assistentKeys.all(mandantId) }),
  })
}

/**
 * Asks a question; the answer comes with the request, which takes as long as the Assistent needs. Refused (409) while it
 * answers another question in the thread – the text stays in the field then.
 */
export function useSendNachricht(mandantId: string, threadId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (text: string) => api<AssistentThread>(`${base(mandantId)}/threads/${threadId}/nachrichten`, { body: { text } }),
    onSuccess: async (thread) => {
      queryClient.setQueryData(assistentKeys.thread(mandantId, threadId), thread)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: assistentKeys.threads(mandantId, false) }),
        queryClient.invalidateQueries({ queryKey: assistentKeys.status(mandantId) }),
      ])
    },
  })
}

/**
 * Takes a card over or discards it. Taken over, a new Buchung goes into the Eingang and a change of a Kategorie changes the
 * Buchung, so the books reload too.
 */
export function useKarte(mandantId: string, threadId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ karte, schritt }: { karte: AssistentKarte; schritt: 'uebernahme' | 'verwerfen' }) =>
      api<AssistentKarte>(`${base(mandantId)}/karten/${karte.id}/${schritt}`, { body: { version: karte.version } }),
    onSettled: async () => {
      await Promise.all(
        [assistentKeys.thread(mandantId, threadId), buchungenKeys.all(mandantId), vorschlaegeKeys.all(mandantId)].map((queryKey) =>
          queryClient.invalidateQueries({ queryKey }),
        ),
      )
    },
  })
}
