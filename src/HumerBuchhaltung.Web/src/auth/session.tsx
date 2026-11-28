import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { getCurrentUser, logout as logoutRequest, type CurrentUser } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'

export type Session =
  | { status: 'loading' }
  | { status: 'signedOut' }
  | { status: 'signedIn'; user: CurrentUser }
  | { status: 'unavailable'; message: string }

interface SessionContextValue {
  session: Session
  /** Call after a successful sign-in. */
  signedIn: (user: CurrentUser) => void
  signOut: () => Promise<void>
  retry: () => void
}

const SessionContext = createContext<SessionContextValue | null>(null)

export function SessionProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    getCurrentUser(abort.signal)
      .then((user) => setSession({ status: 'signedIn', user }))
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

  const signedIn = useCallback((user: CurrentUser) => setSession({ status: 'signedIn', user }), [])

  const signOut = useCallback(async () => {
    try {
      await logoutRequest()
    } finally {
      // Whatever the server answered, this browser no longer shows any data.
      setSession({ status: 'signedOut' })
    }
  }, [])

  const retry = useCallback(() => {
    setSession({ status: 'loading' })
    setAttempt((value) => value + 1)
  }, [])

  const value = useMemo(() => ({ session, signedIn, signOut, retry }), [session, signedIn, signOut, retry])
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>
}

export function useSession(): SessionContextValue {
  const value = useContext(SessionContext)
  if (!value) {
    throw new Error('useSession must be used inside <SessionProvider>.')
  }
  return value
}
