import { Trash2 } from 'lucide-react'
import { errorText } from '../api/queries.ts'
import { useUnterlageLoeschen, type UnterlageLoeschung, type UnterlagenOrt, type UnterlageView } from '../api/unterlagen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { jahreText, unterlageArten } from './texte.ts'

/** The toast after deleting: what went, with how many versions. */
export function geloeschtText(loeschung: UnterlageLoeschung): string {
  return loeschung.fassungen > 1
    ? `„${loeschung.titel}“ ist mit ${loeschung.fassungen} Fassungen endgültig gelöscht.`
    : `„${loeschung.titel}“ ist endgültig gelöscht.`
}

/**
 * The confirmation of „Endgültig löschen“ for a Unterlage, from its newest version. Switching off stays the gentle way
 * (kept, readable, can be switched on again); deleting removes every version with its text and file for good, so the
 * confirmation names the Unterlage, says that there is no way back and what becomes of answers that cited it.
 */
export function UnterlageLoeschenDialog({
  ort,
  unterlage,
  onClose,
  onGeloescht,
}: {
  ort: UnterlagenOrt
  unterlage: UnterlageView
  onClose: () => void
  onGeloescht: (loeschung: UnterlageLoeschung) => void
}) {
  const loeschen = useUnterlageLoeschen(ort)

  function bestaetigen() {
    loeschen.mutate(unterlage, { onSuccess: onGeloescht })
  }

  return (
    <Dialog title="Unterlage endgültig löschen?" onClose={onClose}>
      <div className="grid gap-3">
        <p className="[overflow-wrap:anywhere]">
          „{unterlage.titel}“ ({unterlageArten[unterlage.art]}, {jahreText(unterlage)}) wird mit allen früheren Fassungen, ihrem Text und den
          abgelegten Dateien gelöscht{ort.bereich === 'Allgemein' ? ' – für alle Mandanten' : ''}. <strong>Das lässt sich nicht rückgängig machen.</strong>
        </p>
        <p>Frühere Antworten des Assistenten, die sie zitiert haben, bleiben lesbar; die Quelle steht dort dann als „nicht mehr hinterlegt“.</p>
        <p className="text-ink-muted">Soll sie nur nicht mehr durchsucht werden, reicht „Ausschalten“: Dann bleibt sie lesbar und lässt sich wieder einschalten.</p>
        {loeschen.error ? <Notice kind="error">{errorText(loeschen.error, 'Die Unterlage ließ sich nicht löschen.')}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={loeschen.isPending} aria-busy={loeschen.isPending} onClick={bestaetigen}>
          <Trash2 aria-hidden="true" className="size-4" />
          {loeschen.isPending ? 'Wird gelöscht …' : 'Endgültig löschen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
