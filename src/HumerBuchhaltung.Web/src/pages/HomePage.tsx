import { useEffect, useState } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { listOwnMandanten, type Mandant } from '../api/mandanten.ts'
import { AppLink } from '../components/AuthCard.tsx'
import { Shell } from '../components/Shell.tsx'
import { mandantAuditPath, paths } from '../routing.ts'

/** Start page: the Mandanten the signed-in person may work in. What is to do in each follows with stage 1. */
export function HomePage({ user }: { user: CurrentUser }) {
  const [mandanten, setMandanten] = useState<Mandant[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    listOwnMandanten(abort.signal)
      .then((list) => {
        setMandanten(list)
        setError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setError(failure instanceof Error ? failure.message : 'Die Mandanten konnten nicht geladen werden.')
      })
    return () => abort.abort()
  }, [])

  return (
    <Shell user={user}>
      <h1>Guten Tag{user.displayName ? `, ${user.displayName}` : ''}</h1>

      <section className="panel" aria-labelledby="own-mandanten">
        <h2 id="own-mandanten">Meine Mandanten</h2>
        {error ? (
          <p className="notice notice-error page-notice" role="alert">
            {error}
          </p>
        ) : mandanten === null ? (
          <p className="status page-notice" role="status">
            Mandanten werden geladen …
          </p>
        ) : mandanten.length === 0 ? (
          <p className="status page-notice">
            Diesem Zugang ist noch kein Mandant zugeordnet.{' '}
            {user.isAdmin ? (
              <>
                Zuordnen lässt sich das unter <AppLink to={paths.mandantenAdmin}>Mandanten</AppLink>.
              </>
            ) : (
              'Das erledigt ein Administrator.'
            )}
          </p>
        ) : (
          <ul className="user-list">
            {mandanten.map((mandant) => (
              <li key={mandant.id} className="passkey-row">
                <span className="user-main">
                  <span className="user-name">{mandant.name}</span>
                  <span className="user-email">{mandant.type}</span>
                </span>
                <AppLink to={mandantAuditPath(mandant.id)}>Änderungsprotokoll</AppLink>
              </li>
            ))}
          </ul>
        )}
      </section>
    </Shell>
  )
}
