import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import type { BuchungJahresuebernahme, DoppeltGrund, GeschaeftsfallStaerke, GeschaeftsfallTreffer } from './buchungen.ts'
import { api, ApiError, sessionEndedEvent } from './client.ts'

/** Where a Beleg stands: waits for the Belegprüfung, proves a Buchung, or was discarded (kept, not booked). */
export type BelegZustand = 'Offen' | 'Zugeordnet' | 'Verworfen'

/** Which Belege a list shows. `Offen` is the queue of the Belegprüfung, oldest first; the others newest first. */
export type BelegFilter = 'Offen' | 'Zugeordnet' | 'Verworfen' | 'Alle'

/** Where a Beleg came from. An upload is `Upload` (file chosen) or `Foto` (taken with the camera). */
/** Erzeugt: made by the application itself, such as the annex of the Eigenverbrauch or the PDF of the Fahrtenliste. */
export type BelegHerkunft = 'Manuell' | 'Email' | 'Bank' | 'Upload' | 'Foto' | 'Erzeugt'

/** A stored Beleg as the server describes it. The file itself comes from {@link belegDateiUrl}. */
export interface Beleg {
  id: string
  /** As chosen when uploading; only shown. */
  fileName: string | null
  /** From the content as checked by the server: application/pdf, image/jpeg, image/png or image/webp. */
  mediaType: string
  size: number
  sha256: string
  herkunft: BelegHerkunft
  eingegangenAm: string
  zustand: BelegZustand
  buchungId: string | null
  verworfenAm: string | null
  version: number
  /**
   * Set when the Beleg goes only with what wrote it, as on its Buchung: the annex of a yearly transfer, or the PDF of an
   * issued invoice. Such a Beleg is neither laid off nor discarded. Filled by lists and single reads, not by the answers
   * of a change.
   */
  jahresuebernahme?: BuchungJahresuebernahme | null
  rechnung?: { id: string; nummer: string | null; stornorechnung: boolean } | null
  /** Set for the Beleg of a festgeschriebene Buchung (closed year): it stays with it and is kept at least until that day. */
  aufbewahrenBis?: string | null
  /**
   * Set when the Beleg is the PDF of a Lohnzettel: it is `Zugeordnet` without a Buchung and stays with the Lohnzettel; it is
   * neither laid to a Buchung, discarded nor deleted until it is taken out there. Filled like `rechnung`.
   */
  lohnzettel?: BelegLohnzettel | null
  /**
   * What the last stored recognition read, so that lists can tell scans apart; null when the Beleg was never read (reading
   * a Beleg never starts a recognition). Filled like `rechnung`.
   */
  erkannt?: BelegErkannt | null
  /** The mail a Beleg with the Herkunft `Email` was fetched with from the mailbox; never its text. Filled like `rechnung`. */
  postfach?: BelegPostfach | null
}

/** From whom the mail came, its subject and when the mailbox received it (ISO date-time); sender and subject may be missing. */
export interface BelegPostfach {
  absender: string | null
  betreff: string | null
  empfangenAm: string
  /**
   * How it came to this Mandant: from the folder of the Mandant, from a shared folder by the language model, or by a person
   * who chose the Mandant in the list „Zuordnen“.
   */
  zuordnung?: BelegPostfachZuordnung
  /** The server's sentence when the Beleg may belong elsewhere (the model named another Mandant); null when none. */
  hinweis?: string | null
  /** The Mandant the hint names, if any. */
  hinweisMandantId?: string | null
}

export type BelegPostfachZuordnung = 'Ordner' | 'Modell' | 'Person'

/**
 * The gist of the last recognition of a Beleg, each part null when not read. `partnerName`: the Geschäftspartner found (as in
 * the master data), else what was read of it („Muster GmbH, UID ATU12345678“) – the Aussteller of a bill, the Empfänger of an
 * own invoice. `brutto`: the total
 * as prepared (negative for a credit of a supplier). `art` as prepared.
 */
export interface BelegErkannt {
  partnerName: string | null
  belegnummer: string | null
  /** ISO date, "2026-08-14". */
  belegdatum: string | null
  brutto: number | null
  art: BuchungArt | null
  /** The Geschäftspartner found, null when none was. */
  geschaeftspartnerId?: string | null
}

/** The Lohnzettel whose PDF a Beleg is. */
export interface BelegLohnzettel {
  id: string
  jahr: number
  bezugsauszahlendeStelle: string
}

/** The answer to an upload. `duplicate`: the same file was there already in this Mandant; `beleg` is that one, in whatever state. */
export interface BelegUploadResult {
  beleg: Beleg
  duplicate: boolean
}

export type BuchungArt = 'Einnahme' | 'Ausgabe'

/**
 * What is known of a Buchung about to be entered; every field is optional. Without a total there is no hint but the same
 * Belegnummer of the same partner (the rule of docs/DOPPELTE.md needs the same amount).
 */
export interface DuplicateHintQuery {
  geschaeftspartnerId?: string | null
  belegnummer?: string | null
  /** ISO date, "2026-08-14". */
  belegdatum?: string | null
  /** Total of all Positionen, as on the Beleg. */
  brutto?: number | null
  /** When given, the amount matches only a Buchung of the same kind. */
  art?: BuchungArt | null
  /** The Buchung being edited, which is no duplicate of itself. */
  exceptBuchungId?: string | null
  /** The day of payment when it is paid. */
  zahlungsdatum?: string | null
  /** It is entered with its Beleg (the Belegprüfung). */
  hatBeleg?: boolean
  /** It is entered for a bank line. */
  hatBankzeile?: boolean
}

/** SamePartnerAndBelegnummer: the same Belegnummer of the same partner; SameAmountAndDate: the same amount, and dates, partner or payment that fit. */
export type DuplicateHintReason = 'SamePartnerAndBelegnummer' | 'SameAmountAndDate'

/**
 * An existing Buchung that may stand for the same business case, by the rule of docs/DOPPELTE.md (possible at least), best
 * first. A hint; saving refuses only what is `Wahrscheinlich` or `Sicher`. `gruende` are the reasons of the rule in words.
 */
export interface DuplicateHint {
  buchungId: string
  reasons: DuplicateHintReason[]
  art: BuchungArt
  status: 'Vorschlag' | 'Geprueft' | 'Gemeldet' | 'Festgeschrieben'
  geschaeftspartnerId: string
  belegnummer: string
  belegdatum: string
  brutto: number
  staerke?: GeschaeftsfallStaerke
  gruende?: DoppeltGrund[] | null
  partnerName?: string | null
  zahlungsdatum?: string | null
  hatBeleg?: boolean
  hatBankzeile?: boolean
}

/** The largest file the server keeps as a Beleg; checked here too, so that nobody waits for a refusal. */
export const maxBelegBytes = 25 * 1024 * 1024

/** What `accept` of a file input offers: the kinds the server keeps. An iPhone then sends a JPEG instead of HEIC. */
export const belegAccept = 'application/pdf,image/jpeg,image/png,image/webp'

const base = (mandantId: string) => `/mandanten/${mandantId}/belege`

export const belegeKeys = {
  /** Everything about Belege of a Mandant; invalidated after every change. */
  all: (mandantId: string) => ['mandanten', mandantId, 'belege'] as const,
  list: (mandantId: string, filter: BelegFilter, take?: number) => ['mandanten', mandantId, 'belege', 'list', filter, take ?? null] as const,
  ofBuchung: (mandantId: string, buchungId: string) => ['mandanten', mandantId, 'belege', 'buchung', buchungId] as const,
  detail: (mandantId: string, id: string) => ['mandanten', mandantId, 'belege', 'detail', id] as const,
  hints: (mandantId: string, query: DuplicateHintQuery) => ['mandanten', mandantId, 'belege', 'hints', query] as const,
}

/** Belege by state; without a filter the queue of the Belegprüfung. `take` limits the list (newest first except for `Offen`). */
export const belegeQuery = (mandantId: string, filter: BelegFilter = 'Offen', take?: number) =>
  queryOptions({
    queryKey: belegeKeys.list(mandantId, filter, take),
    queryFn: ({ signal }) => api<Beleg[]>(`${base(mandantId)}?filter=${filter}${take ? `&take=${take}` : ''}`, { signal }),
  })

/** The Belege of one Buchung, in the order they arrived. */
export const belegeDerBuchungQuery = (mandantId: string, buchungId: string) =>
  queryOptions({
    queryKey: belegeKeys.ofBuchung(mandantId, buchungId),
    queryFn: ({ signal }) => api<Beleg[]>(`${base(mandantId)}?buchungId=${buchungId}`, { signal }),
  })

export const belegQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: belegeKeys.detail(mandantId, id),
    queryFn: ({ signal }) => api<Beleg>(`${base(mandantId)}/${id}`, { signal }),
  })

/**
 * Existing Buchungen that may stand for the same business case, by the rule of docs/DOPPELTE.md. Asks only once partner and
 * number, or date and amount, are known. A POST, because the question carries contents of a Beleg, which never belong in an
 * address.
 */
export const duplicateHintsQuery = (mandantId: string, query: DuplicateHintQuery) =>
  queryOptions({
    queryKey: belegeKeys.hints(mandantId, query),
    queryFn: ({ signal }) => api<DuplicateHint[]>(`${base(mandantId)}/duplicate-hints`, { body: query, signal }),
    enabled: Boolean((query.geschaeftspartnerId && query.belegnummer?.trim()) || (query.belegdatum && query.brutto != null)),
    staleTime: 10_000,
  })

/**
 * The confirmed Buchungen of any year a Beleg could be the document of, by what its recognition read: those without a
 * Beleg first, then the most certain. Empty for a Beleg never read. Under the key of the Belege, so every change reloads it.
 */
export const passendeBuchungenQuery = (mandantId: string, belegId: string) =>
  queryOptions({
    queryKey: [...belegeKeys.all(mandantId), 'passende-buchungen', belegId] as const,
    queryFn: ({ signal }) => api<GeschaeftsfallTreffer[]>(`${base(mandantId)}/${belegId}/passende-buchungen`, { signal }),
  })

/**
 * Where the browser fetches the file: for an img, an iframe, a link „in neuem Tab öffnen“, or with
 * `download` for saving it under its original name. The session cookie travels along; the address
 * itself carries only identifiers.
 */
export function belegDateiUrl(mandantId: string, id: string, options: { download?: boolean } = {}): string {
  return `/api${base(mandantId)}/${id}/file${options.download ? '?download=true' : ''}`
}

/**
 * Sends one file. Uses XMLHttpRequest, because only that reports how far the upload is
 * (`onProgress` with 0 to 1). The server checks the content; its refusals arrive as an
 * {@link ApiError} with a German sentence that says what to do.
 */
export function uploadBeleg(
  mandantId: string,
  file: File,
  options: { herkunft?: 'Upload' | 'Foto'; buchungId?: string; onProgress?: (share: number) => void; signal?: AbortSignal } = {},
): Promise<BelegUploadResult> {
  if (file.size > maxBelegBytes) {
    return Promise.reject(
      new ApiError(413, 'Die Datei ist größer als 25 MB. Bitte ein Foto mit geringerer Auflösung oder den Scan mit weniger Seiten oder in Graustufen schicken.'),
    )
  }

  const params = new URLSearchParams()
  if (options.herkunft) params.set('herkunft', options.herkunft)
  if (options.buchungId) params.set('buchungId', options.buchungId)
  const query = params.size > 0 ? `?${params.toString()}` : ''

  return new Promise((resolve, reject) => {
    const request = new XMLHttpRequest()
    request.open('POST', `/api${base(mandantId)}${query}`)
    request.setRequestHeader('Accept', 'application/json')
    request.setRequestHeader('X-HB-Client', 'web')
    request.responseType = 'text'
    request.upload.onprogress = (event) => {
      if (event.lengthComputable) options.onProgress?.(event.loaded / event.total)
    }
    request.onload = () => {
      const body = parse(request.responseText)
      if (request.status >= 200 && request.status < 300) {
        options.onProgress?.(1)
        resolve(body as BelegUploadResult)
        return
      }
      if (request.status === 401) window.dispatchEvent(new Event(sessionEndedEvent))
      reject(toApiError(request.status, body))
    }
    request.onerror = () => reject(new ApiError(0, 'Die Verbindung ist abgebrochen. Bitte die Verbindung prüfen und noch einmal schicken.'))
    request.onabort = () => reject(new DOMException('Das Hochladen wurde abgebrochen.', 'AbortError'))
    options.signal?.addEventListener('abort', () => request.abort(), { once: true })

    const form = new FormData()
    form.append('file', file, file.name)
    request.send(form)
  })
}

function parse(text: string): unknown {
  try {
    return text ? (JSON.parse(text) as unknown) : undefined
  } catch {
    return undefined
  }
}

const uploadFallback: Record<number, string> = {
  401: 'Bitte neu anmelden.',
  404: 'Den Mandanten oder die Buchung gibt es nicht mehr.',
  413: 'Die Datei ist zu groß.',
}

function toApiError(status: number, body: unknown): ApiError {
  const problem = (body ?? {}) as { title?: string; detail?: string; errors?: Record<string, string[]> }
  const field = problem.errors ? Object.values(problem.errors)[0]?.[0] : undefined
  const message = problem.detail ?? field ?? problem.title ?? uploadFallback[status] ?? `Unerwarteter Fehler (Status ${status}).`
  return new ApiError(status, message, problem.errors)
}

export const linkBeleg = (mandantId: string, id: string, buchungId: string) =>
  api<Beleg>(`${base(mandantId)}/${id}/buchung`, { method: 'PUT', body: { buchungId } })

export const unlinkBeleg = (mandantId: string, id: string) => api<Beleg>(`${base(mandantId)}/${id}/buchung`, { method: 'DELETE' })

export const discardBeleg = (mandantId: string, id: string) => api<Beleg>(`${base(mandantId)}/${id}/discard`, { method: 'POST' })

export const restoreBeleg = (mandantId: string, id: string) => api<Beleg>(`${base(mandantId)}/${id}/restore`, { method: 'POST' })

/** After a change every list of Belege of the Mandant reloads; the changed Beleg is known at once. */
function useBelegChange<TInput>(mandantId: string, change: (input: TInput) => Promise<Beleg>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: (beleg) => {
      client.setQueryData(belegeKeys.detail(mandantId, beleg.id), beleg)
      void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
    },
  })
}

/** Uploads one file; see {@link uploadBeleg}. */
export function useUploadBeleg(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ file, ...options }: { file: File } & Parameters<typeof uploadBeleg>[2]) => uploadBeleg(mandantId, file, options),
    onSuccess: (result) => {
      client.setQueryData(belegeKeys.detail(mandantId, result.beleg.id), result.beleg)
      void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
    },
  })
}

export const useLinkBeleg = (mandantId: string) =>
  useBelegChange(mandantId, ({ belegId, buchungId }: { belegId: string; buchungId: string }) => linkBeleg(mandantId, belegId, buchungId))

export const useUnlinkBeleg = (mandantId: string) => useBelegChange(mandantId, (belegId: string) => unlinkBeleg(mandantId, belegId))

export const useDiscardBeleg = (mandantId: string) => useBelegChange(mandantId, (belegId: string) => discardBeleg(mandantId, belegId))

export const useRestoreBeleg = (mandantId: string) => useBelegChange(mandantId, (belegId: string) => restoreBeleg(mandantId, belegId))

/**
 * Deletes a Beleg for good, with its file. Only a Beleg that never documented the books; the server
 * refuses everything else with a sentence. `mitVorschlag` rejects the Vorschlag the recognition made
 * of it in the same step – only after the person agreed to that in the confirmation.
 */
export const deleteBeleg = (mandantId: string, id: string, mitVorschlag = false) =>
  api<Beleg>(`${base(mandantId)}/${id}${mitVorschlag ? '?mitVorschlag=true' : ''}`, { method: 'DELETE' })

/** After deleting, every list of Belege and the Eingang reload; the Beleg itself is gone from the cache. */
export function useDeleteBeleg(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ belegId, mitVorschlag }: { belegId: string; mitVorschlag?: boolean }) => deleteBeleg(mandantId, belegId, mitVorschlag),
    onSuccess: (_beleg, { belegId }) => {
      client.removeQueries({ queryKey: belegeKeys.detail(mandantId, belegId) })
      client.removeQueries({ queryKey: ['mandanten', mandantId, 'belegerkennung', 'ergebnis', belegId] })
      void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
      void client.invalidateQueries({ queryKey: ['mandanten', mandantId, 'vorschlaege'] })
    },
  })
}
