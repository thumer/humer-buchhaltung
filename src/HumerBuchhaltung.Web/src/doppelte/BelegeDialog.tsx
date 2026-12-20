import { useQuery } from '@tanstack/react-query'
import { belegeDerBuchungQuery } from '../api/belege.ts'
import { errorText } from '../api/queries.ts'
import { BelegAnzeige } from '../belege/BelegAnzeige.tsx'
import { Dialog } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'

/** The Belege of one Buchung as the documents they are, to compare without leaving the page. */
export function BelegeDialog({ mandantId, buchungId, titel, onClose }: { mandantId: string; buchungId: string; titel: string; onClose: () => void }) {
  const belege = useQuery(belegeDerBuchungQuery(mandantId, buchungId))
  return (
    <Dialog title={titel} onClose={onClose} size="xl">
      {belege.isPending ? (
        <Loading>Der Beleg wird geladen …</Loading>
      ) : belege.error ? (
        <Notice kind="error">{errorText(belege.error)}</Notice>
      ) : belege.data.length === 0 ? (
        <Notice>An dieser Buchung hängt kein Beleg.</Notice>
      ) : (
        <div className="grid gap-8">
          {belege.data.map((beleg) => (
            <BelegAnzeige key={beleg.id} mandantId={mandantId} beleg={beleg} hoehe="h-[min(70dvh,50rem)]" bildHoehe="max-h-[70dvh]" />
          ))}
        </div>
      )}
    </Dialog>
  )
}
