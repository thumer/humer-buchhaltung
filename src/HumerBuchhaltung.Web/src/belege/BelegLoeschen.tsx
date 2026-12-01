import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useDeleteBeleg, type Beleg } from '../api/belege.ts'
import { belegErkennungQuery } from '../api/belegerkennung.ts'
import { errorText } from '../api/queries.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'
import { belegArt, belegName } from './belegTexte.ts'

/**
 * Whether the page offers „Endgültig löschen“ for a Beleg: one that waits, one that is discarded, or
 * one that goes only with the Vorschlag of its recognition. The server decides anyway and says why
 * it refuses; this only keeps the action away where it can never work (a booked or a generated Beleg).
 */
export function loeschbar(beleg: Pick<Beleg, 'zustand' | 'herkunft'>, vorschlagDerErkennung: boolean): boolean {
  if (beleg.herkunft === 'Erzeugt') return false
  return beleg.zustand !== 'Zugeordnet' || vorschlagDerErkennung
}

/**
 * The quiet way to „Endgültig löschen“ and its confirmation. Discarding stays the gentle default
 * (kept, restorable); deleting removes the Beleg and its file for good, so the confirmation names
 * the Beleg and says that it cannot be undone – there is no „Rückgängig“ afterwards. When the
 * recognition made a Vorschlag of this Beleg, the confirmation says that it is rejected along.
 */
export function BelegLoeschen({
  mandantId,
  beleg,
  disabled,
  onGeloescht,
  className,
}: {
  mandantId: string
  beleg: Beleg
  disabled?: boolean
  onGeloescht: (beleg: Beleg) => void
  className?: string
}) {
  const [fragen, setFragen] = useState(false)
  const erkennung = useQuery(belegErkennungQuery(mandantId, beleg.id))
  const mitVorschlag = beleg.zustand === 'Zugeordnet' && erkennung.data?.vorschlagOffen === true
  if (!loeschbar(beleg, mitVorschlag)) return null

  return (
    <>
      <TextButton className={className} disabled={disabled} onClick={() => setFragen(true)}>
        Endgültig löschen …
      </TextButton>
      {fragen ? (
        <LoeschenDialog
          mandantId={mandantId}
          beleg={beleg}
          mitVorschlag={mitVorschlag}
          onClose={() => setFragen(false)}
          onGeloescht={() => {
            setFragen(false)
            onGeloescht(beleg)
          }}
        />
      ) : null}
    </>
  )
}

function LoeschenDialog({
  mandantId,
  beleg,
  mitVorschlag,
  onClose,
  onGeloescht,
}: {
  mandantId: string
  beleg: Beleg
  mitVorschlag: boolean
  onClose: () => void
  onGeloescht: () => void
}) {
  const loeschen = useDeleteBeleg(mandantId)

  async function bestaetigen() {
    try {
      await loeschen.mutateAsync({ belegId: beleg.id, mitVorschlag })
    } catch {
      // Shown in the dialog, in words.
      return
    }
    onGeloescht()
  }

  return (
    <Dialog title="Beleg endgültig löschen?" onClose={onClose}>
      <div className="grid gap-3">
        <p>
          „{belegName(beleg)}“ ({belegArt(beleg)} vom {formatDate(beleg.eingegangenAm)}) wird mit seiner Datei gelöscht.{' '}
          <strong>Das lässt sich nicht rückgängig machen.</strong>
        </p>
        {mitVorschlag ? <p>Der Vorschlag im Eingang, den die Belegerkennung aus diesem Beleg gemacht hat, wird dabei abgelehnt.</p> : null}
        <p className="text-ink-muted">Soll er nur aus dem Weg, reicht „verwerfen“: Dann bleibt er aufbewahrt und lässt sich wiederherstellen.</p>
        {loeschen.error ? <Notice kind="error">{errorText(loeschen.error)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={loeschen.isPending} aria-busy={loeschen.isPending} onClick={() => void bestaetigen()}>
          <Trash2 aria-hidden="true" className="size-4" />
          {loeschen.isPending ? 'Wird gelöscht …' : 'Endgültig löschen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
