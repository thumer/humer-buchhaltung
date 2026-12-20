import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { belegeKeys, useDeleteBeleg, type Beleg } from '../api/belege.ts'
import { belegErkennungQuery, belegerkennungKeys } from '../api/belegerkennung.ts'
import { ApiError } from '../api/client.ts'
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
  knopf,
  className,
}: {
  mandantId: string
  beleg: Beleg
  disabled?: boolean
  onGeloescht: (beleg: Beleg) => void
  /** Drawn as a quiet button „Löschen …“ in a row of actions instead of a link in a sentence. */
  knopf?: { size: 'sm' | 'md'; label?: string }
  className?: string
}) {
  const [fragen, setFragen] = useState(false)
  // Only a Beleg laid to a Buchung can go with a Vorschlag; the others need no question (the discarded list holds up to 50).
  const erkennung = useQuery({ ...belegErkennungQuery(mandantId, beleg.id), enabled: beleg.zustand === 'Zugeordnet' })
  const mitVorschlag = beleg.zustand === 'Zugeordnet' && erkennung.data?.vorschlagOffen === true
  // An open confirmation stays while the Beleg is loaded anew (after the server named a Vorschlag, say).
  if (!fragen && !loeschbar(beleg, mitVorschlag)) return null

  return (
    <>
      {knopf ? (
        <Button size={knopf.size} variant="ghost" className={className} disabled={disabled} aria-label={knopf.label} onClick={() => setFragen(true)}>
          <Trash2 aria-hidden="true" className="size-4" />
          Löschen …
        </Button>
      ) : (
        <TextButton className={className} disabled={disabled} onClick={() => setFragen(true)}>
          Endgültig löschen …
        </TextButton>
      )}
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

/** The server's answer that a Vorschlag of the recognition goes with the Beleg and is rejected only on request. */
function istVorschlagAntwort(error: unknown): boolean {
  return error instanceof ApiError && error.status === 409 && error.extensions.vorschlag === true
}

function LoeschenDialog({
  mandantId,
  beleg,
  mitVorschlag: mitVorschlagBekannt,
  onClose,
  onGeloescht,
}: {
  mandantId: string
  beleg: Beleg
  mitVorschlag: boolean
  onClose: () => void
  onGeloescht: () => void
}) {
  const client = useQueryClient()
  const loeschen = useDeleteBeleg(mandantId)
  // The server says when a Vorschlag of the recognition came meanwhile (the page knew an older state): the dialog
  // then says so, and the next confirmation takes the Vorschlag along.
  const [vorschlagGemeldet, setVorschlagGemeldet] = useState(false)
  const mitVorschlag = mitVorschlagBekannt || vorschlagGemeldet
  const fehler = istVorschlagAntwort(loeschen.error) ? null : loeschen.error

  async function bestaetigen() {
    try {
      await loeschen.mutateAsync({ belegId: beleg.id, mitVorschlag })
    } catch (error) {
      if (istVorschlagAntwort(error)) {
        setVorschlagGemeldet(true)
        void client.invalidateQueries({ queryKey: belegerkennungKeys.ergebnis(mandantId, beleg.id) })
      }

      // Anything else is shown in the dialog, in words.
      return
    }
    onGeloescht()
  }

  // The lists learn of the Vorschlag when the dialog closes: loaded at once, a list of waiting or discarded Belege
  // would drop this one and take the open dialog with it. A deletion refreshes them anyway.
  function abbrechen() {
    if (vorschlagGemeldet) void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
    onClose()
  }

  return (
    <Dialog title="Beleg endgültig löschen?" onClose={abbrechen}>
      <div className="grid gap-3">
        <p>
          „{belegName(beleg)}“ ({belegArt(beleg)} vom {formatDate(beleg.eingegangenAm)}) wird mit seiner Datei gelöscht.{' '}
          <strong>Das lässt sich nicht rückgängig machen.</strong>
        </p>
        {vorschlagGemeldet && !mitVorschlagBekannt ? (
          <Notice>Inzwischen liegt aus diesem Beleg ein Vorschlag der Belegerkennung im Eingang. „Endgültig löschen“ lehnt ihn mit ab.</Notice>
        ) : mitVorschlag ? (
          <p>Der Vorschlag im Eingang, den die Belegerkennung aus diesem Beleg gemacht hat, wird dabei abgelehnt.</p>
        ) : null}
        <p className="text-ink-muted">Soll er nur aus dem Weg, reicht „verwerfen“: Dann bleibt er aufbewahrt und lässt sich wiederherstellen.</p>
        {fehler ? <Notice kind="error">{errorText(fehler)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={abbrechen}>Abbrechen</Button>
        <Button variant="danger" disabled={loeschen.isPending} aria-busy={loeschen.isPending} onClick={() => void bestaetigen()}>
          <Trash2 aria-hidden="true" className="size-4" />
          {loeschen.isPending ? 'Wird gelöscht …' : 'Endgültig löschen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
