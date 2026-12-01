import { Link, useNavigate } from '@tanstack/react-router'
import type { ReactNode } from 'react'

/** A link to an invoice or a draft, on the page of the invoices. */
export function RechnungLink({ mandantId, rechnungId, children }: { mandantId: string; rechnungId: string; children: ReactNode }) {
  return (
    <Link to="/m/$mandantId/rechnungen/$rechnungId" params={{ mandantId, rechnungId }}>
      {children}
    </Link>
  )
}

/** Opens an invoice or a draft, for example the draft „Abrechnen“ has just created. */
export function useZurRechnung(): (mandantId: string, rechnungId: string) => void {
  const navigate = useNavigate()
  return (mandantId, rechnungId) => void navigate({ to: '/m/$mandantId/rechnungen/$rechnungId', params: { mandantId, rechnungId } })
}
