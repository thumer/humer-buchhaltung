/** An error answer from the API, or a failed connection. `message` is German and shown to the user. */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>
  /** The short title of the server's answer, where a page has to tell refusals with the same status apart. */
  readonly title: string | undefined
  /** Further members of the server's answer (Problem Details extensions), for a page that acts on them. */
  readonly extensions: Readonly<Record<string, unknown>>

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}, title?: string, extensions: Record<string, unknown> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.fieldErrors = fieldErrors
    this.title = title
    this.extensions = extensions
  }
}

/** Fired on `window` when the server no longer accepts the session. */
export const sessionEndedEvent = 'hb:session-ended'

interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
  [extension: string]: unknown
}

const fallbackMessages: Record<number, string> = {
  401: 'Bitte neu anmelden.',
  403: 'Dafür fehlt die Berechtigung.',
  404: 'Das wurde nicht gefunden.',
  429: 'Zu viele Versuche in kurzer Zeit. Bitte eine Minute warten.',
}

/**
 * Calls the API on the same origin. Every request carries the client header the server
 * requires for changing requests, and the session cookie travels automatically.
 */
export async function api<T = void>(
  path: string,
  options: { method?: string; body?: unknown; signal?: AbortSignal } = {},
): Promise<T> {
  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      method: options.method ?? (options.body === undefined ? 'GET' : 'POST'),
      headers: {
        Accept: 'application/json',
        'X-HB-Client': 'web',
        ...(options.body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
      credentials: 'same-origin',
      signal: options.signal,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, 'Die Anwendung ist nicht erreichbar. Bitte die Verbindung prüfen.')
  }

  if (response.ok) {
    return (response.status === 204 ? undefined : await response.json()) as T
  }

  throw await apiErrorFrom(response, path)
}

/**
 * The ApiError for an answer that is not ok, as `api` throws it; for callers that fetch something other than JSON
 * (a PDF) themselves. `path` is the address below `/api`.
 */
export async function apiErrorFrom(response: Response, path: string): Promise<ApiError> {
  // The session ended (expired, deactivated, signed out elsewhere): tell the application,
  // which then shows the sign-in page instead of error messages on every list.
  if (response.status === 401 && !path.startsWith('/auth/')) {
    window.dispatchEvent(new Event(sessionEndedEvent))
  }

  const problem = await readProblem(response)
  const message =
    problem?.detail ??
    problem?.title ??
    fallbackMessages[response.status] ??
    `Unerwarteter Fehler (Status ${response.status}).`
  return new ApiError(response.status, message, problem?.errors, problem?.title, problem ?? {})
}

async function readProblem(response: Response): Promise<ProblemDetails | undefined> {
  const type = response.headers.get('Content-Type') ?? ''
  if (!type.includes('json')) return undefined
  try {
    return (await response.json()) as ProblemDetails
  } catch {
    return undefined
  }
}
