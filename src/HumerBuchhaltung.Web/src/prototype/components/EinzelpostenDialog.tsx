import { useNavigate } from '@tanstack/react-router'
import type { ReactNode } from 'react'
import { useMandantId } from '../../app/mandantContext.ts'
import { Dialog } from '../../ui/Dialog.tsx'
import { EmptyState } from '../../ui/Feedback.tsx'
import { formatDate } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { DataTable } from '../../ui/Table.tsx'
import { summeEinzelposten } from '../calc.ts'
import type { Einzelposten } from '../model.ts'

/**
 * The items behind a sum, with their own sum, which equals the sum that was clicked: every sum
 * in the application can be opened this way. Choosing an item opens its Buchung.
 */
export function EinzelpostenDialog({
  title,
  description,
  posten,
  onClose,
}: {
  /** What the sum is: "Kennzahl 060 – Vorsteuer, 4. Quartal 2026". */
  title: string
  description?: ReactNode
  posten: readonly Einzelposten[]
  onClose: () => void
}) {
  const mandantId = useMandantId()
  const navigate = useNavigate()

  return (
    <Dialog title={title} description={description} onClose={onClose} size="xl">
      {posten.length === 0 ? (
        <EmptyState title="Keine Posten">In dieser Summe ist nichts enthalten.</EmptyState>
      ) : (
        <DataTable
          caption={title}
          dense
          rows={[...posten]}
          rowKey={(entry) => `${entry.buchungId}/${entry.positionId}`}
          onOpen={(entry) => void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: entry.buchungId } })}
          columns={[
            { key: 'datum', header: 'Datum', cell: (entry) => formatDate(entry.datum), hideOnPhone: true },
            {
              key: 'partner',
              header: 'Partner und Position',
              cell: (entry) => (
                <span className="grid">
                  <span>{entry.partnerName}</span>
                  <span className="text-sm text-ink-muted">
                    {/* On a phone the date column is left out, so the date goes here. */}
                    <span className="sm:hidden">{formatDate(entry.datum)} · </span>
                    {entry.bezeichnung}
                  </span>
                </span>
              ),
              footer: `Summe aus ${posten.length} Posten`,
            },
            { key: 'beleg', header: 'Beleg-Nr.', cell: (entry) => entry.belegnummer, hideOnPhone: true },
            {
              key: 'betrag',
              header: 'Betrag',
              align: 'right',
              cell: (entry) => <Amount value={entry.betrag} />,
              footer: <Amount value={summeEinzelposten(posten)} />,
            },
          ]}
        />
      )}
    </Dialog>
  )
}
