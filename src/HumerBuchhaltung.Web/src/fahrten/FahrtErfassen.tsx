import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { ApiError } from '../api/client.ts'
import { useCreateFahrt, useDeleteFahrt, type FahrtView, type Strecke } from '../api/fahrten.ts'
import { errorText } from '../api/queries.ts'
import type { StoredRecord } from '../api/stammdaten.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Card } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { eingabeAusWerten, FahrtFelder, fahrtSchema, feldVomServer, type FahrtWerte } from './FahrtFelder.tsx'

/**
 * Entering trips one after the other without leaving the keyboard: Enter in any field saves, and the
 * form stays for the next trip with day, route, driver and kilometres as they were – only purpose and
 * passengers start empty, and the focus goes back to the day. On a phone right after driving: the day
 * is today, route and driver are those of the last trip, so the purpose is often all there is to type.
 */
export function FahrtErfassen({
  mandantId,
  vorlage,
  strecken,
  personen,
  zwecke,
  onSaved,
}: {
  mandantId: string
  /** The values the form starts with. */
  vorlage: FahrtWerte
  strecken: readonly Strecke[]
  personen: readonly StoredRecord[]
  zwecke: readonly string[]
  /** The trip just saved, to mark it in the list. */
  onSaved: (fahrt: FahrtView) => void
}) {
  const create = useCreateFahrt(mandantId)
  const remove = useDeleteFahrt(mandantId)
  const toast = useToast()
  const [fehler, setFehler] = useState<string | null>(null)
  const form = useForm<FahrtWerte>({ defaultValues: vorlage, resolver: zodResolver(fahrtSchema) })
  const {
    handleSubmit,
    reset,
    setError,
    setFocus,
    formState: { isSubmitting },
  } = form

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      const fahrt = await create.mutateAsync(eingabeAusWerten(werte))
      onSaved(fahrt)
      toast({
        text: `Fahrt am ${formatDate(fahrt.datum)} eingetragen: ${formatEuro(fahrt.betrag)}.`,
        undo: () => remove.mutate({ id: fahrt.id, version: fahrt.version }, { onError: (error) => toast({ text: errorText(error, 'Das hat nicht geklappt.') }) }),
      })
      // Ready for the next trip: what usually stays the same stays.
      reset({ ...werte, zweck: '', mitfahrer: '0', mitfahrerNamen: '', note: '' })
      // After the reset has rendered: the fields are registered anew by then.
      requestAnimationFrame(() => setFocus('datum'))
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      const zugeordnet = Object.entries(felder).filter(([name]) => feldVomServer[name])
      zugeordnet.forEach(([name, messages]) => setError(feldVomServer[name]!, { message: messages.join(' ') }))
      if (zugeordnet.length === 0) setFehler(errorText(error, 'Die Fahrt konnte nicht gespeichert werden.'))
    }
  })

  return (
    <Card className="p-4 sm:p-5">
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-4" aria-label="Fahrt eintragen">
        <FahrtFelder form={form} strecken={strecken} personen={personen} zwecke={zwecke} kompakt />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-ink-muted max-sm:order-last">Enter speichert; danach geht es mit der nächsten Fahrt weiter.</p>
          <Button type="submit" variant="primary" disabled={isSubmitting} className="max-sm:w-full">
            {isSubmitting ? 'Wird gespeichert …' : 'Fahrt speichern'}
          </Button>
        </div>
      </form>
    </Card>
  )
}
