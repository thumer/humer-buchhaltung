import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

/** Content of a record as the server sends and expects it. Which fields exist depends on the kind of record. */
export type RecordData = Record<string, unknown>

/**
 * The content of a Kategorie (`kategorien`), as the server sends and expects it in `data`. Fields after `note` are optional
 * on the way in. `ueblicherPrivatanteilProzent`: the private share in percent a position of an Ausgabe with this Kategorie
 * usually has (0 to 100, at most two decimals; only for kind `Ausgabe`, otherwise refused at that field); null when none.
 * Only a proposal the Buchung form fills in – it changes no calculation and no stored Buchung.
 */
export interface KategorieData {
  name: string
  kind: 'Einnahme' | 'Ausgabe'
  isActive: boolean
  sortOrder: number
  kennzahlen: { jahr: number; formular: string; kennzahl: string }[] | null
  note: string | null
  nichtAnsetzbar?: boolean
  hinweis?: string | null
  auswertungszeilen?: { jahr: number; zeile: string }[] | null
  regelmaessigWiederkehrend?: boolean
  nichtAnsetzbareKostenart?: string | null
  veranlagungZeile?: string | null
  ueblicherPrivatanteilProzent?: number | null
}

/** A stored record of the master data: its ID and its content. */
export interface StoredRecord {
  id: string
  data: RecordData
}

/** The kinds of master data that are listed, created, changed and deleted the same way. */
export type StammdatenPath =
  | 'personen'
  | 'steuerprofile'
  | 'gsvg-ausnahmen'
  | 'bankkonten'
  | 'kategorien'
  | 'geschaeftspartner'
  | 'standorte'
  | 'anlagen'
  | 'zaehlpunkte'
  | 'vorlagen'

const base = (mandantId: string, path: string) => `/mandanten/${mandantId}/${path}`

export const stammdatenKey = (mandantId: string, path: string) => ['mandanten', mandantId, path] as const

export const stammdatenQuery = (mandantId: string, path: StammdatenPath) =>
  queryOptions({
    queryKey: stammdatenKey(mandantId, path),
    queryFn: ({ signal }) => api<StoredRecord[]>(base(mandantId, path), { signal }),
  })

export const createRecord = (mandantId: string, path: StammdatenPath, data: RecordData) =>
  api<StoredRecord>(base(mandantId, path), { body: data })

export const updateRecord = (mandantId: string, path: StammdatenPath, id: string, data: RecordData) =>
  api<StoredRecord>(`${base(mandantId, path)}/${id}`, { method: 'PUT', body: data })

export const deleteRecord = (mandantId: string, path: StammdatenPath, id: string) =>
  api<StoredRecord>(`${base(mandantId, path)}/${id}`, { method: 'DELETE' })

/** Name, address and tax numbers of the Mandant; all fields empty until first saved. */
export const mandantStammdatenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: stammdatenKey(mandantId, 'stammdaten'),
    queryFn: ({ signal }) => api<RecordData>(base(mandantId, 'stammdaten'), { signal }),
  })

export const saveMandantStammdaten = (mandantId: string, data: RecordData) =>
  api<StoredRecord>(base(mandantId, 'stammdaten'), { method: 'PUT', body: data })

export interface Anteil {
  personId: string
  sharePercent: number
}

/** How the result is divided among the Beteiligte from a given day on. */
export interface Verteilung {
  validFrom: string
  anteile: Anteil[]
}

export const verteilungenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: stammdatenKey(mandantId, 'beteiligungen'),
    queryFn: ({ signal }) => api<Verteilung[]>(base(mandantId, 'beteiligungen'), { signal }),
  })

export const saveVerteilung = (mandantId: string, verteilung: Verteilung) =>
  api(base(mandantId, 'beteiligungen'), { method: 'PUT', body: verteilung })

export const deleteVerteilung = (mandantId: string, validFrom: string) =>
  api(`${base(mandantId, 'beteiligungen')}/${validFrom}`, { method: 'DELETE' })

export interface ImportedMandant {
  name: string
  outcome: 'Created' | 'Skipped' | 'Invalid'
  records: number
  assignedUsers: string[]
  unknownUsers: string[]
  errors: { path: string; message: string }[]
}

export interface ImportReport {
  trialRun: boolean
  stored: boolean
  mandanten: ImportedMandant[]
}

/** Creates whole Mandanten from the content of a seed file. With `trialRun` it only checks. */
export const importStammdaten = (file: unknown, trialRun: boolean) =>
  api<ImportReport>(`/admin/stammdaten-import?trialRun=${trialRun ? 'true' : 'false'}`, { body: file })
