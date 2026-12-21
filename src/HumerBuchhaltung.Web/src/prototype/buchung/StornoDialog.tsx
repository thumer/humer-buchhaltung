import { useState } from 'react'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { TextAreaField } from '../../ui/Field.tsx'
import { formatDate } from '../../ui/format.ts'
import { heuteEcht } from './echteDaten.ts'

/**
 * Asks before cancelling a Buchung its closed year keeps – the only Buchung that is still cancelled
 * (docs/AENDERN-STATT-STORNO.md). The Storno is dated today and counts in the open year, so here a question comes first;
 * right afterwards „Rückgängig“ removes it again. The reason is optional and stays with the Storno. A refusal of the
 * server shows with its own sentence.
 */
export function StornoDialog({
  titel,
  abgeschlossenIn,
  onClose,
  onStorno,
}: {
  titel: string
  /** The closed year that keeps the Buchung, when the server names one. */
  abgeschlossenIn?: number
  onClose: () => void
  onStorno: (begruendung?: string) => Promise<void>
}) {
  const [begruendung, setBegruendung] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)
  const heute = heuteEcht()

  return (
    <Dialog
      title={`${titel} stornieren?`}
      description={`Es entsteht eine Gegenbuchung mit umgekehrten Beträgen, datiert mit heute (${formatDate(heute)}). Sie zählt im offenen Jahr ${heute.slice(0, 4)}; die Buchung selbst bleibt ${abgeschlossenIn ? `im abgeschlossenen Jahr ${abgeschlossenIn} ` : ''}unverändert stehen. Gleich danach lässt sich das Storno mit „Rückgängig“ wieder zurücknehmen.`}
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
