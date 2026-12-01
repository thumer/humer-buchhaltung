import { useNavigate } from '@tanstack/react-router'
import type { ReactNode } from 'react'
import { rechnungPfad } from './texte.ts'

/**
 * A link to an invoice or a draft. The invoice page belongs to the invoices; until its route is known to this part of
 * the application the link goes by its address, which is the same.
 */
export function RechnungLink({ mandantId, rechnungId, children }: { mandantId: string; rechnungId: string; children: ReactNode }) {
  const zur = useZurRechnung()
  return (
    <a
      href={rechnungPfad(mandantId, rechnungId)}
      onClick={(event) => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0) return
        event.preventDefault()
        zur(mandantId, rechnungId)
      }}
    >
      {children}
    </a>
  )
}

/** Opens an invoice or a draft within the application. */
export function useZurRechnung(): (mandantId: string, rechnungId: string) => void {
  const navigate = useNavigate()
  return (mandantId, rechnungId) => void navigate({ to: rechnungPfad(mandantId, rechnungId) } as never)
}
