import { useState, type ReactNode } from 'react'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { TextAreaField } from '../../ui/Field.tsx'
import { formatDate } from '../../ui/format.ts'
import { heuteEcht } from './echteDaten.ts'

/**
 * Asks before cancelling: a Storno changes the figures of the running period, so here a question
 * comes first; right afterwards „Rückgängig“ removes it again. The reason is optional and stays with the Storno.
 */
export function StornoDialog({
  titel,
  zusatz,
  onClose,
  onStorno,
}: {
  titel: string
  /** A sentence before the reason, such as when a Storno is the right step rather than deleting. */
  zusatz?: ReactNode
  onClose: () => void
  onStorno: (begruendung?: string) => Promise<void>
}) {
  const [begruendung, setBegruendung] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  return (
    <Dialog
      title={`${titel} stornieren?`}
      description={`Es entsteht eine Gegenbuchung mit umgekehrten Beträgen, datiert mit heute (${formatDate(heuteEcht())}), im laufenden Quartal. Die Buchung selbst bleibt unverändert stehen. Gleich danach lässt sich das Storno mit „Rückgängig“ wieder zurücknehmen.`}
      onClose={onClose}
    >
      <form
        noValidate
        onSubmit={(event) => {
          event.preventDefault()
          setLaeuft(true)
          setFehler(null)
          onStorno(begruendung.trim() || undefined).catch((error: unknown) => {
            setFehler(error instanceof Error ? error.message : 'Das hat nicht geklappt. Bitte noch einmal versuchen.')
            setLaeuft(false)
          })
        }}
      >
        {zusatz ? <p className="mb-4">{zusatz}</p> : null}
        <TextAreaField
          label="Grund (optional)"
          autoFocus
          hint="Zum Beispiel „Falscher Betrag, neu erfasst als …“. Steht beim Storno."
          value={begruendung}
          onChange={(event) => setBegruendung(event.target.value)}
        />
        {fehler ? (
          <Notice kind="error" className="mt-4">
            {fehler}
          </Notice>
        ) : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="danger" disabled={laeuft}>
            {laeuft ? 'Wird storniert …' : 'Stornieren'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
