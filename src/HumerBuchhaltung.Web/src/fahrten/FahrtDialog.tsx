import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { ApiError } from '../api/client.ts'
import { useUpdateFahrt, type FahrtView, type Strecke } from '../api/fahrten.ts'
import { errorText } from '../api/queries.ts'
import type { StoredRecord } from '../api/stammdaten.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { eingabeAusWerten, FahrtFelder, fahrtSchema, feldVomServer, werteAus, type FahrtWerte } from './FahrtFelder.tsx'
import { formatKm } from './texte.ts'

/**
 * Correcting a trip, or deleting it. The Kilometergeld below the title is what the server calculated
 * for it; after saving, the list shows the new figure. Deleting is undone from the message that follows.
 */
export function FahrtDialog({
  mandantId,
  fahrt,
  strecken,
  personen,
  zwecke,
  onSaved,
  onDelete,
  onClose,
}: {
  mandantId: string
  fahrt: FahrtView
  strecken: readonly Strecke[]
  personen: readonly StoredRecord[]
  zwecke: readonly string[]
  onSaved: (saved: FahrtView, before: FahrtView) => void
  onDelete: () => void
  onClose: () => void
}) {
  const update = useUpdateFahrt(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const form = useForm<FahrtWerte>({ defaultValues: werteAus(fahrt, strecken), resolver: zodResolver(fahrtSchema) })
  const {
    handleSubmit,
    setError,
    formState: { isSubmitting, isDirty },
  } = form

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      onSaved(await update.mutateAsync({ id: fahrt.id, eingabe: eingabeAusWerten(werte, fahrt.version) }), fahrt)
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      const zugeordnet = Object.entries(felder).filter(([name]) => feldVomServer[name])
      zugeordnet.forEach(([name, messages]) => setError(feldVomServer[name]!, { message: messages.join(' ') }))
      if (zugeordnet.length === 0) setFehler(errorText(error, 'Die Fahrt konnte nicht gespeichert werden.'))
    }
  })

  return (
    <Dialog
      title={`Fahrt am ${formatDate(fahrt.datum)}`}
      description={`${formatKm(fahrt.kmGefahren)} gefahren, Kilometergeld ${formatEuro(fahrt.betrag)}${fahrt.mitfahrerZuschlag > 0 ? `, davon ${formatEuro(fahrt.mitfahrerZuschlag)} für Mitfahrer` : ''}.`}
      size="lg"
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-4">
        <FahrtFelder form={form} strecken={strecken} personen={personen} zwecke={zwecke} autoFocus />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions className="mt-1 items-center sm:justify-between">
          <TextButton className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center" onClick={onDelete} disabled={isSubmitting}>
            Fahrt löschen
          </TextButton>
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            <Button onClick={onClose} disabled={isSubmitting}>
              Abbrechen
            </Button>
            <Button type="submit" variant="primary" disabled={isSubmitting || !isDirty}>
              {isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
            </Button>
          </div>
        </DialogActions>
      </form>
    </Dialog>
  )
}
