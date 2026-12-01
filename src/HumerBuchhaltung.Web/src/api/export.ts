import { queryOptions } from '@tanstack/react-query'
import { ApiError, api, sessionEndedEvent } from './client.ts'

// The exports of a Mandant: files of a year (Excel, PDF) and the Jahresmappe (ZIP) with every
// Beleg. The server builds every file from its own figures; the page only chooses and saves.

/** What a person can export. */
export type ExportArt = 'jahresmappe' | 'excel' | 'einnahmen-ausgaben' | 'uva' | 'anlagenverzeichnis'

/** What the Jahresmappe of a year would contain, before it is fetched. */
export interface JahresmappeUmfang {
  jahr: number
  buchungen: number
  buchungenOhneBeleg: number
  /** Belege in the Mappe: those of the Buchungen of the year and those waiting without a Buchung. */
  belege: number
  belegeOhneBuchung: number
  /** Discarded Belege stay out of the Mappe; only counted. */
  verworfeneBelege: number
  /** Of `belegeOhneBuchung`, those laid to a Vorschlag that waits in the Eingang; the rest wait in the Belegprüfung. */
  belegeAnVorschlaegen: number
  /** Size of the stored Belege; the evaluations add a few hundred kilobytes. */
  bytes: number
  zuGross: boolean
  maxBelege: number
  maxBytes: number
  /** A Jahresmappe for the signed-in person is being written right now; a second one waits for it. */
  laeuft: boolean
}

export interface ExportAuswahl {
  art: ExportArt
  jahr: number
  begruendungen: boolean
  /** The Kennung of a UVA period ("2026-Q3"), for `uva` only. */
  zeitraum?: string
}

export const exportKeys = {
  umfang: (mandantId: string, jahr: number) => ['mandanten', mandantId, 'export', 'jahresmappe', jahr] as const,
}

/** Fetched anew each time the page is opened: it counts Buchungen and Belege that change elsewhere. */
export const jahresmappeUmfangQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: exportKeys.umfang(mandantId, jahr),
    staleTime: 0,
    queryFn: ({ signal }) => api<JahresmappeUmfang>(`/mandanten/${mandantId}/export/jahresmappe/umfang?jahr=${jahr}`, { signal }),
  })

/** The address of a download below /api. Only the year and the choices go into it, never a name. */
export function exportPfad(mandantId: string, auswahl: ExportAuswahl): string {
  const base = `/mandanten/${mandantId}/export`
  const query = new URLSearchParams({ jahr: String(auswahl.jahr) })
  const mitBegruendungen = auswahl.begruendungen && ['jahresmappe', 'excel', 'einnahmen-ausgaben'].includes(auswahl.art)
  if (mitBegruendungen) query.set('begruendungen', 'true')
  if (auswahl.art === 'uva' && auswahl.zeitraum) query.set('zeitraum', auswahl.zeitraum)
  const route = {
    jahresmappe: 'jahresmappe',
    excel: 'excel',
    'einnahmen-ausgaben': 'pdf/einnahmen-ausgaben',
    uva: 'pdf/uva',
    anlagenverzeichnis: 'pdf/anlagenverzeichnis',
  }[auswahl.art]
  return `${base}/${route}?${query.toString()}`
}

export interface Heruntergeladen {
  fileName: string
  bytes: number
}

/**
 * Fetches a file from the API, reporting the bytes received so far, and hands it to the browser
 * to save under the name the server gave (Content-Disposition). An error answer becomes an
 * ApiError with the server's sentence, as for every other request.
 */
export async function herunterladen(
  path: string,
  { signal, onProgress }: { signal?: AbortSignal; onProgress?: (bytes: number) => void } = {},
): Promise<Heruntergeladen> {
  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      headers: { Accept: '*/*', 'X-HB-Client': 'web' },
      credentials: 'same-origin',
      signal,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, 'Die Anwendung ist nicht erreichbar. Bitte die Verbindung prüfen.')
  }

  if (!response.ok) {
    if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent))
    throw new ApiError(response.status, await problemText(response))
  }

  const chunks: Uint8Array<ArrayBuffer>[] = []
  let received = 0
  const reader = response.body?.getReader()
  if (reader) {
    for (;;) {
      let part: ReadableStreamReadResult<Uint8Array<ArrayBuffer>>
      try {
        part = await reader.read()
      } catch (error) {
        if (error instanceof DOMException && error.name === 'AbortError') throw error
        throw new ApiError(0, 'Die Verbindung ist während des Ladens abgebrochen. Bitte noch einmal versuchen.')
      }

      if (part.done) break
      chunks.push(part.value)
      received += part.value.byteLength
      onProgress?.(received)
    }
  }

  const fileName = dateiname(response.headers.get('Content-Disposition')) ?? 'Export'
  const blob = new Blob(chunks, { type: response.headers.get('Content-Type') ?? 'application/octet-stream' })
  speichern(blob, fileName)
  return { fileName, bytes: blob.size }
}

/** Offers the file for saving, from the page's own address, so that the security headers allow it. */
function speichern(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  klicken(url, fileName)
  // The browser has taken the file once the click is handled; the address is freed a little later.
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000)
}

/**
 * Lets the browser itself fetch the Jahresmappe and write it to disk as it arrives: it can be up to
 * 2 GB, far too much to collect in the page first. A plain GET of the same origin carries the session
 * cookie and needs no client header. The `download` attribute keeps the page where it is even when the
 * answer is an error – the browser then reports a failed download instead of navigating – so the page
 * checks everything it can beforehand (`jahresmappeUmfangQuery`), and says where to look afterwards.
 */
export function jahresmappeHerunterladen(path: string) {
  klicken(`/api${path}`, '')
}

function klicken(href: string, fileName: string) {
  const link = document.createElement('a')
  link.href = href
  link.download = fileName
  link.rel = 'noopener'
  document.body.append(link)
  link.click()
  link.remove()
}

/** The name from `filename*` (UTF-8, with umlauts), else from `filename`. */
export function dateiname(header: string | null): string | null {
  if (!header) return null
  const star = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(header)
  if (star?.[1]) {
    try {
      return decodeURIComponent(star[1].trim())
    } catch {
      // Fall through to the plain name.
    }
  }

  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(header)
  return plain?.[1]?.trim() ?? null
}

async function problemText(response: Response): Promise<string> {
  if ((response.headers.get('Content-Type') ?? '').includes('json')) {
    try {
      const problem = (await response.json()) as { title?: string; detail?: string }
      if (problem.detail ?? problem.title) return (problem.detail ?? problem.title)!
    } catch {
      // No readable answer; the sentence below says what to do.
    }
  }

  return {
    401: 'Bitte neu anmelden.',
    403: 'Dafür fehlt die Berechtigung.',
    404: 'Das wurde nicht gefunden.',
  }[response.status] ?? `Der Export ist nicht gelungen (Status ${response.status}). Bitte später noch einmal versuchen.`
}
