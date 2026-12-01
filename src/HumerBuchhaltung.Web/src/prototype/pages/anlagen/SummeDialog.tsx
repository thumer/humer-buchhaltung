import type { AnlagenverzeichnisEintrag } from '../../../api/anlagenverzeichnis.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { EmptyState } from '../../../ui/Feedback.tsx'
import { Amount, RowTitle } from '../../../ui/Layout.tsx'
import { DataTable } from '../../../ui/Table.tsx'
import { endeInWorten } from './texte.ts'

/** One item behind a sum of the asset register: a Wirtschaftsgut and what it adds. */
export interface SummePosten {
  eintrag: AnlagenverzeichnisEintrag
  betrag: number
}

/**
 * The Wirtschaftsgüter behind a figure above the register, with their sum, which is the figure
 * that was clicked (as the server added it). Choosing one opens its plan.
 */
export function SummeDialog({
  title,
  description,
  posten,
  summe,
  jahr,
  onOpen,
  onClose,
}: {
  title: string
  description: string
  posten: SummePosten[]
  summe: number
  jahr: number
  onOpen: (eintrag: AnlagenverzeichnisEintrag) => void
  onClose: () => void
}) {
  return (
    <Dialog size="lg" title={title} description={description} onClose={onClose}>
      {posten.length === 0 ? (
        <EmptyState title="Keine Posten">In dieser Summe ist nichts enthalten.</EmptyState>
      ) : (
        <DataTable
          caption={title}
          rows={posten}
          rowKey={(entry) => entry.eintrag.id}
          onOpen={(entry) => onOpen(entry.eintrag)}
          columns={[
            {
              key: 'wirtschaftsgut',
              header: 'Wirtschaftsgut',
              cell: (entry) => <RowTitle title={entry.eintrag.bezeichnung} sub={endeInWorten(entry.eintrag, jahr)} />,
              footer: posten.length === 1 ? 'Summe aus 1 Posten' : `Summe aus ${posten.length} Posten`,
            },
            {
              key: 'betrag',
              header: 'Betrag',
              align: 'right',
              cell: (entry) => <Amount value={entry.betrag} />,
              footer: <Amount value={summe} />,
            },
          ]}
        />
      )}
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}
