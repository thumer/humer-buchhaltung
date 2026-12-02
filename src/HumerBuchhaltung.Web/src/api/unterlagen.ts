import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { api, ApiError, sessionEndedEvent } from './client.ts'

// The Unterlagen the Assistent answers general tax questions from (docs/ASSISTENT.md, „Steuerwissen“): general ones of the
// application, kept by administrators and read by everyone, and those of a Mandant (Bescheide, own notes), seen by its
// people only. A version is never changed in its text; replacing makes a new version, the old one stays readable. How far a
// version is prepared for the search comes from the server; nothing is searched or calculated here.

export type UnterlagenBereich = 'Allgemein' | 'Mandant'
export type UnterlageArt = 'Anleitung' | 'Steuerbuch' | 'Richtlinie' | 'Bescheid' | 'Notiz' | 'Sonstiges'
export type UnterlageVorbereitung = 'Wartet' | 'Bereit' | 'Fehlgeschlagen'
/** For a scanned PDF: where the reading of its text stands; null for a PDF with text layer or a typed text. */
export type UnterlageTexterkennung = 'Wartet' | 'Erkannt' | 'Fehlgeschlagen'
export type TexterkennungProblem =
  | 'NichtEingerichtet'
  | 'Abgelehnt'
  | 'ZuGross'
  | 'NichtErreichbar'
  | 'ZeitUeberschritten'
  | 'ZuVieleSeiten'
  | 'LimitErreicht'
  | 'KeinText'
  | 'ZuUmfangreich'

/** A version as lists show it. `durchsuchbar`: active and not replaced – only such versions are searched. */
export interface UnterlageView {
  id: string
  bereich: UnterlagenBereich
  titel: string
  art: UnterlageArt
  jahrVon: number
  jahrBis: number
  herausgeber: string
  quelleAdresse: string | null
  /** ISO day the Unterlage stands on. */
  stand: string
  aktiv: boolean
  ersetztDurchId: string | null
  durchsuchbar: boolean
  dateiname: string | null
  mediaType: string
  vorbereitung: UnterlageVorbereitung
  /** Prepared by meaning (vectors); without, it is searched by words. */
  eingebettet: boolean
  angelegtAm: string
  abschnitte: number
  version: number
  texterkennung: UnterlageTexterkennung | null
  /** Why the recognition gave no text; only with `texterkennung` 'Fehlgeschlagen'. */
  texterkennungProblem: TexterkennungProblem | null
}

/** A section word for word, as a citation opens it. */
export interface UnterlageAbschnitt {
  nr: number
  seite: number | null
  ueberschrift: string | null
  text: string
}

export interface UnterlageDetail {
  unterlage: UnterlageView
  abschnitte: UnterlageAbschnitt[]
  ersetztDurch: UnterlageView | null
}

/** The data of a version; `jahrBis` left out means the one year `jahrVon`. `stand` is an ISO day. */
export interface UnterlageDaten {
  titel: string
  art: UnterlageArt
  jahrVon: number
  jahrBis: number | null
  herausgeber: string
  quelleAdresse: string | null
  stand: string
}

export interface AllgemeinerVerbrauch {
  /** "2026-12" */
  monat: string
  tokens: number
  limit: number
  limitErreicht: boolean
  /** Pages of scanned general Unterlagen read this month, and their limit. */
  seiten: number
  seitenLimit: number
  seitenLimitErreicht: boolean
}

/** A PDF has at most 25 MB, as every upload; checked here too, so that nobody waits for a refusal. */
export const maxUnterlageBytes = 25 * 1024 * 1024

/** Where a Unterlage lives: the general ones for everyone, or those of one Mandant. */
export type UnterlagenOrt = { bereich: 'Allgemein' } | { bereich: 'Mandant'; mandantId: string }

const lesePfad = (ort: UnterlagenOrt) => (ort.bereich === 'Allgemein' ? '/unterlagen' : `/mandanten/${ort.mandantId}/unterlagen`)
const schreibPfad = (ort: UnterlagenOrt) => (ort.bereich === 'Allgemein' ? '/admin/unterlagen' : `/mandanten/${ort.mandantId}/unterlagen`)

export const unterlagenKeys = {
  /** Everything about the Unterlagen of a place; invalidated after every change there. */
  all: (ort: UnterlagenOrt) => (ort.bereich === 'Allgemein' ? (['unterlagen'] as const) : (['mandanten', ort.mandantId, 'unterlagen'] as const)),
  liste: (ort: UnterlagenOrt, jahr: number | null) => [...unterlagenKeys.all(ort), 'liste', jahr ?? 'alle'] as const,
  detail: (ort: UnterlagenOrt, id: string) => [...unterlagenKeys.all(ort), 'detail', id] as const,
  verbrauch: () => ['unterlagen', 'verbrauch'] as const,
}

/** The address of the original file, shown by the browser. */
export const unterlageDateiAdresse = (ort: UnterlagenOrt, id: string) => `/api${lesePfad(ort)}/${id}/datei`

/** How long a page asks again while a version is being prepared; then it stops and says to look later. */
export const maxNachfragenMs = 2 * 60 * 1000

/** A scan is read first, which may take minutes (the server gives it up to ten): a page asks on for longer then, less often. */
export const maxNachfragenErkennungMs = 12 * 60 * 1000

/** What a page waits for: nothing, the preparation for the search, or – longer – the text of a scan. */
export type Warten = false | 'vorbereitung' | 'texterkennung'

/** How long a page asks again for what it waits for. */
export const nachfrageFrist = (warten: Warten) => (warten === 'texterkennung' ? maxNachfragenErkennungMs : maxNachfragenMs)

/** What the versions shown wait for; the text of a scan counts first, it takes longest. */
export function wartetAuf(unterlagen: UnterlageView[] | undefined): Warten {
  if (unterlagen?.some((entry) => entry.texterkennung === 'Wartet')) return 'texterkennung'
  return unterlagen?.some((entry) => entry.vorbereitung === 'Wartet') ? 'vorbereitung' : false
}

/** Since when each list or detail (by its query key) has seen a version waiting; reset when nothing waits or the page opens anew. */
const wartetSeit = new Map<string, { seit: number; warten: Warten }>()

/**
 * While a version is being prepared, a page asks again every three seconds (every five while a scan is read), so that its
 * state changes on its own – for a while. A scan that has its text starts the time of its preparation anew.
 */
function nachfragen(queryHash: string, warten: Warten): number | false {
  if (!warten) {
    wartetSeit.delete(queryHash)
    return false
  }
  const bisher = wartetSeit.get(queryHash)
  const seit = bisher?.warten === warten ? bisher.seit : Date.now()
  wartetSeit.set(queryHash, { seit, warten })
  return Date.now() - seit < nachfrageFrist(warten) ? (warten === 'texterkennung' ? 5000 : 3000) : false
}

/** A page opened anew asks again from the start; `schluessel` is its query key as JSON. */
export function nachfragenNeuBeginnen(schluessel: string) {
  wartetSeit.delete(schluessel)
}

export const unterlagenQuery = (ort: UnterlagenOrt, jahr: number | null) =>
  queryOptions({
    queryKey: unterlagenKeys.liste(ort, jahr),
    queryFn: ({ signal }) => api<UnterlageView[]>(`${lesePfad(ort)}${jahr ? `?jahr=${jahr}` : ''}`, { signal }),
    refetchInterval: (query) => nachfragen(JSON.stringify(query.queryKey), wartetAuf(query.state.data)),
  })

export const unterlageQuery = (ort: UnterlagenOrt, id: string) =>
  queryOptions({
    queryKey: unterlagenKeys.detail(ort, id),
    queryFn: ({ signal }) => api<UnterlageDetail>(`${lesePfad(ort)}/${id}`, { signal }),
    refetchInterval: (query) => nachfragen(JSON.stringify(query.queryKey), wartetAuf(query.state.data ? [query.state.data.unterlage] : undefined)),
  })

export const allgemeinerVerbrauchQuery = queryOptions({
  queryKey: unterlagenKeys.verbrauch(),
  queryFn: ({ signal }) => api<AllgemeinerVerbrauch>('/admin/unterlagen/verbrauch', { signal }),
})

// --- Upload ---------------------------------------------------------------------------------------

/**
 * Sends a PDF as multipart/form-data: first the data as small fields, then the file – the server reads them in this
 * order. The client header goes along as with every changing request.
 */
async function sendePdf(path: string, file: File, daten: UnterlageDaten): Promise<UnterlageView> {
  if (file.size > maxUnterlageBytes) {
    throw new ApiError(413, 'Die Datei ist größer als 25 MB. Bitte in Teilen hochladen.')
  }

  const form = new FormData()
  for (const [name, value] of Object.entries(daten)) {
    if (value !== null && value !== '') form.append(name, String(value))
  }
  form.append('file', file, file.name)

  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      method: 'POST',
      headers: { Accept: 'application/json', 'X-HB-Client': 'web' },
      body: form,
      credentials: 'same-origin',
    })
  } catch {
    throw new ApiError(0, 'Die Verbindung ist abgebrochen. Bitte die Verbindung prüfen und noch einmal versuchen.')
  }

  const body = await lesen(response)
  if (response.ok) return body as UnterlageView
  if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent))

  const problem = (body ?? {}) as { title?: string; detail?: string; errors?: Record<string, string[]> }
  const message =
    problem.detail ??
    (problem.errors ? 'Bitte die markierten Angaben prüfen.' : undefined) ??
    problem.title ??
    (response.status === 413 ? 'Die Datei ist zu groß.' : `Unerwarteter Fehler (Status ${response.status}).`)
  throw new ApiError(response.status, message, problem.errors, problem.title)
}

async function lesen(response: Response): Promise<unknown> {
  if (!(response.headers.get('Content-Type') ?? '').includes('json')) return undefined
  try {
    return (await response.json()) as unknown
  } catch {
    return undefined
  }
}

// --- Changes --------------------------------------------------------------------------------------

/** What a new version is made of: a PDF (with text layer, or a scan read on the server), or a typed or pasted text (Markdown). */
export type UnterlageInhalt = { datei: File } | { text: string }

function useUnterlagenAenderung<Variables>(ort: UnterlagenOrt, change: (variables: Variables) => Promise<UnterlageView>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: unterlagenKeys.all(ort) }),
        ort.bereich === 'Allgemein' ? queryClient.invalidateQueries({ queryKey: unterlagenKeys.verbrauch() }) : undefined,
      ]),
  })
}

/** A new Unterlage, or – with `ersetzt` – a new version of that one. */
export const useUnterlageSpeichern = (ort: UnterlagenOrt) =>
  useUnterlagenAenderung(ort, ({ daten, inhalt, ersetzt }: { daten: UnterlageDaten; inhalt: UnterlageInhalt; ersetzt?: string }) => {
    const ziel = ersetzt ? `${schreibPfad(ort)}/${ersetzt}/ersetzen` : schreibPfad(ort)
    return 'datei' in inhalt
      ? sendePdf(ziel, inhalt.datei, daten)
      : api<UnterlageView>(`${ziel}/text`, { body: { ...daten, text: inhalt.text } })
  })

/** The data of a version as they stand, to send them back with a change. */
export const datenAus = (unterlage: UnterlageView): UnterlageDaten => ({
  titel: unterlage.titel,
  art: unterlage.art,
  jahrVon: unterlage.jahrVon,
  jahrBis: unterlage.jahrBis,
  herausgeber: unterlage.herausgeber,
  quelleAdresse: unterlage.quelleAdresse,
  stand: unterlage.stand,
})

/** Changes the data (never the text) or switches a version off and on; always with all data and the version read. */
export const useUnterlageAendern = (ort: UnterlagenOrt) =>
  useUnterlagenAenderung(ort, ({ id, aenderung }: { id: string; aenderung: UnterlageDaten & { aktiv?: boolean; version: number } }) =>
    api<UnterlageView>(`${schreibPfad(ort)}/${id}`, { method: 'PUT', body: aenderung }),
  )

/** Makes the vectors anew in the background, after a failure or a wait too long. */
export const useUnterlageVorbereiten = (ort: UnterlagenOrt) =>
  useUnterlagenAenderung(ort, (id: string) => api<UnterlageView>(`${schreibPfad(ort)}/${id}/vorbereitung`, { method: 'POST' }))

// --- Deleting -------------------------------------------------------------------------------------

/** What deleting answered: the newest version it went from, its title, and how many versions went with it. */
export interface UnterlageLoeschung {
  id: string
  titel: string
  fassungen: number
}

/**
 * Deletes a Unterlage for good with all its versions, their sections and files – from its newest version, with the version
 * read, so that nothing added or changed meanwhile goes unseen. Afterwards the lists reload, and so do the threads of the
 * Assistent: an answer that cited it names the source as no longer there.
 */
export function useUnterlageLoeschen(ort: UnterlagenOrt) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (unterlage: Pick<UnterlageView, 'id' | 'version'>) =>
      api<UnterlageLoeschung>(`${schreibPfad(ort)}/${unterlage.id}?version=${unterlage.version}`, { method: 'DELETE' }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: unterlagenKeys.all(ort) }),
        // ['mandanten', <Mandant>, 'assistent', …]: a general Unterlage may be cited at every Mandant.
        queryClient.invalidateQueries({
          predicate: (query) =>
            query.queryKey[0] === 'mandanten' && query.queryKey[2] === 'assistent' && (ort.bereich === 'Allgemein' || query.queryKey[1] === ort.mandantId),
        }),
      ]),
  })
}
