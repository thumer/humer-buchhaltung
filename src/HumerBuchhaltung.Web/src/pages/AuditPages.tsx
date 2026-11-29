import { useCallback, useEffect, useState } from 'react'
import { listAdministrativeAudit, listMandantAudit } from '../api/audit.ts'
import type { CurrentUser } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { getMandant, type Mandant } from '../api/mandanten.ts'
import { AppLink } from '../components/AuthCard.tsx'
import { AuditList } from '../components/AuditList.tsx'
import { Shell } from '../components/Shell.tsx'
import { paths } from '../routing.ts'

/** Changes to Mandanten, access and user accounts. Only for administrators. */
export function AdminAuditPage({ user }: { user: CurrentUser }) {
  return (
    <Shell user={user}>
      <h1>Protokoll der Verwaltung</h1>
      <p className="lead">
        Wer hat wann Zugänge, Mandanten und Zugriffe geändert. Was innerhalb eines Mandanten erfasst wird, steht im
        Änderungsprotokoll des jeweiligen Mandanten.
      </p>
      <AuditList load={listAdministrativeAudit} />
    </Shell>
  )
}

/** The change log of one Mandant, for everyone who may work in it. */
export function MandantAuditPage({ user, mandantId }: { user: CurrentUser; mandantId: string }) {
  const [mandant, setMandant] = useState<Mandant | null>(null)
  const [error, setError] = useState<string | null>(null)
  const load = useCallback(
    (before?: number, signal?: AbortSignal) => listMandantAudit(mandantId, before, signal),
    [mandantId],
  )

  useEffect(() => {
    const abort = new AbortController()
    getMandant(mandantId, abort.signal)
      .then((found) => {
        setMandant(found)
        setError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setError(
          failure instanceof ApiError && failure.status === 404
            ? 'Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet.'
            : failure instanceof Error
              ? failure.message
              : 'Der Mandant konnte nicht geladen werden.',
        )
      })
    return () => abort.abort()
  }, [mandantId])

  return (
    <Shell user={user}>
      <p className="breadcrumb">
        <AppLink to={paths.home}>Start</AppLink>
      </p>
      <h1>Änderungsprotokoll</h1>
      {error ? (
        <p className="notice notice-error page-notice" role="alert">
          {error}
        </p>
      ) : mandant ? (
        <>
          <p className="lead">{mandant.name} – wer hat wann was erfasst oder geändert.</p>
          <AuditList load={load} />
        </>
      ) : (
        <p className="status page-notice" role="status">
          Einen Moment …
        </p>
      )}
    </Shell>
  )
}
