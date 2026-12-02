import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { useEntscheiden, type Pruefhinweis } from '../api/pruefung.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { TextAreaField } from '../ui/Field.tsx'
import { formatCount } from '../ui/format.ts'

const maxBegruendung = 1000

const schema = z.object({
  begruendung: z
    .string()
    .trim()
    .min(1, 'Bitte kurz begründen, warum es so stimmt – zum Beispiel „Teilzahlung, Rest folgt im Dezember“.')
    .max(maxBegruendung, `Bitte die Begründung auf höchstens ${maxBegruendung.toLocaleString('de-AT')} Zeichen kürzen.`),
})

type Werte = z.infer<typeof schema>

/**
 * „Bewusst so …“: one hint, or every hint of one rule at once, is kept as it is with a reason. The next run does not report it
 * again until one of its records changes; under „Entschieden“ it can be taken back.
 */
export function EntscheidenDialog({
  mandantId,
  jahr,
  zeitraum,
  hinweise,
  onDone,
  onClose,
}: {
  mandantId: string
  jahr: number
  zeitraum: string | undefined
  hinweise: readonly Pruefhinweis[]
  onDone: (anzahl: number) => void
  onClose: () => void
}) {
  const entscheiden = useEntscheiden(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const einer = hinweise.length === 1 ? hinweise[0] : undefined
  const frueher = einer?.entscheidung?.begruendung ?? ''
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({ resolver: zodResolver(schema), defaultValues: { begruendung: frueher } })

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      const entschieden = await entscheiden.mutateAsync({ jahr, zeitraum: zeitraum ?? null, schluessel: hinweise.map((hinweis) => hinweis.schluessel), begruendung: werte.begruendung })
      onDone(entschieden.length)
    } catch (error) {
      const feld = error instanceof ApiError ? error.fieldErrors['begruendung'] : undefined
      const auswahl = error instanceof ApiError ? error.fieldErrors['schluessel'] : undefined
      if (feld) setError('begruendung', { message: feld.join(' ') })
      else setFehler(auswahl ? auswahl.join(' ') : errorText(error, 'Das hat nicht geklappt.'))
    }
  })

  return (
    <Dialog
      title="Bewusst so lassen"
      description={einer ? einer.text : `${formatCount(hinweise.length, 'Hinweis', 'Hinweise')} „${hinweise[0]?.titel ?? ''}“ werden gemeinsam vermerkt.`}
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <TextAreaField
          label="Begründung"
          hint="Steht beim Hinweis und im Änderungsprotokoll. Ändert sich der Vorgang, kommt der Hinweis wieder."
          error={errors.begruendung?.message}
          rows={3}
          autoFocus
          {...register('begruendung')}
        />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            Vermerken
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
