import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { getSession, logout as logoutRequest, type CurrentUser, type SessionInfo } from '../api/auth.ts'
import { ApiError, sessionEndedEvent } from '../api/client.ts'
import { queryClient } from '../api/queries.ts'

export type Session =
  | { status: 'loading' }
  | { status: 'signedOut' }
  /** Password accepted, but the second factor still has to be set up. No data is available yet. */
  | { status: 'setupRequired'; user: CurrentUser }
  | { status: 'signedIn'; user: CurrentUser; demoMode: boolean }
  | { status: 'unavailable'; message: string }

interface SessionContextValue {
  session: Session
  /** Call with what the server returned after a sign-in step or after setting up the second factor. */
  established: (info: SessionInfo) => void
  signOut: () => Promise<void>
  retry: () => void
}

const SessionContext = createContext<SessionContextValue | null>(null)

function toSession(info: SessionInfo): Session {
  return info.secondFactorVerified
    ? { status: 'signedIn', user: info.user, demoMode: info.demoMode }
    : { status: 'setupRequired', user: info.user }
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    getSession(abort.signal)
      .then((info) => setSession(toSession(info)))
      .catch((error: unknown) => {
        if (abort.signal.aborted) return
        if (error instanceof ApiError && error.status === 401) {
          setSession({ status: 'signedOut' })
        } else {
          setSession({
            status: 'unavailable',
            message: error instanceof Error ? error.message : 'Unbekannter Fehler.',
          })
        }
      })
    return () => abort.abort()
  }, [attempt])

  // A request found the session gone: forget everything that was loaded and show the sign-in page.
  useEffect(() => {
    const ended = () => {
      queryClient.clear()
      setSession((current) => (current.status === 'signedIn' || current.status === 'setupRequired' ? { status: 'signedOut' } : current))
    }
    window.addEventListener(sessionEndedEvent, ended)
    return () => window.removeEventListener(sessionEndedEvent, ended)
  }, [])

  const established = useCallback((info: SessionInfo) => setSession(toSession(info)), [])

  const signOut = useCallback(async () => {
    try {
      await logoutRequest()
    } finally {
      // Whatever the server answered, this browser no longer shows any data.
      queryClient.clear()
      setSession({ status: 'signedOut' })
    }
  }, [])

  const retry = useCallback(() => {
    setSession({ status: 'loading' })
    setAttempt((value) => value + 1)
  }, [])

  const value = useMemo(() => ({ session, established, signOut, retry }), [session, established, signOut, retry])
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>
}

export function useSession(): SessionContextValue {
  const value = useContext(SessionContext)
  if (!value) {
    throw new Error('useSession must be used inside <SessionProvider>.')
  }
  return value
}
