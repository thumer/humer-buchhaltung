import { useQuery } from '@tanstack/react-query'
import { useCallback } from 'react'
import { listAdministrativeAudit, listMandantAudit } from '../api/audit.ts'
import { mandantQuery } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { AuditList } from '../components/AuditList.tsx'
import { PageHeader } from '../ui/Layout.tsx'

/** Changes to Mandanten, access and user accounts. Only for administrators. */
export function AdminAuditPage() {
  return (
    <>
      <PageHeader
        title="Protokoll der Verwaltung"
        lead="Wer hat wann Zugänge, Mandanten und Zugriffe geändert. Was innerhalb eines Mandanten erfasst wird, steht im Änderungsprotokoll des jeweiligen Mandanten."
      />
      <AuditList load={listAdministrativeAudit} />
    </>
  )
}

/** The change log of one Mandant, for everyone who may work in it. */
export function MandantAuditPage() {
  const mandantId = useMandantId()
  const { data: mandant } = useQuery(mandantQuery(mandantId))
  const load = useCallback(
    (before?: number, signal?: AbortSignal) => listMandantAudit(mandantId, before, signal),
    [mandantId],
  )

  return (
    <>
      <PageHeader title="Änderungsprotokoll" lead={`${mandant?.name ?? ''} – wer hat wann was erfasst oder geändert.`} />
      <AuditList load={load} />
    </>
  )
}
