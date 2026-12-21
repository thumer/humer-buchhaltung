import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { useJahrAbschliessen, type JahresabschlussStand } from '../api/jahresabschluss.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, TextAreaField } from '../ui/Field.tsx'
import { formatCount, formatDate } from '../ui/format.ts'

const schema = z.object({
  notiz: z.string().max(2000, 'Bitte höchstens 2000 Zeichen.'),
  verstanden: z.boolean().refine((wert) => wert, 'Bitte bestätigen, dass sich der Abschluss nicht zurücknehmen lässt.'),
})

type Werte = z.infer<typeof schema>

/**
 * The one step that cannot be taken back. Before anything happens the dialog says exactly what closing does – which
 * Buchungen are festgeschrieben, what stays open, what no longer changes – and asks for an explicit confirmation.
 * There is no undo afterwards, so there is no undo toast either.
 */
export function AbschliessenDialog({ mandantId, stand, onDone, onClose }: { mandantId: string; stand: JahresabschlussStand; onDone: () => void; onClose: () => void }) {
  const abschliessen = useJahrAbschliessen(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({ resolver: zodResolver(schema), defaultValues: { notiz: '', verstanden: false } })
  const jahr = stand.jahr

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      await abschliessen.mutateAsync({ jahr, stand: stand.stand, notiz: werte.notiz })
      onDone()
    } catch (error) {
      setFehler(errorText(error, 'Das Jahr ließ sich nicht abschließen. Bitte noch einmal versuchen.'))
    }
  })

  return (
    <Dialog title={`Jahr ${jahr} abschließen`} size="lg" onClose={onClose}>
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <div className="grid gap-2">
          <p>
            {stand.festzuschreiben === 0 ? (
              <>Es gibt keine Buchung, die mit {jahr} festgeschrieben würde.</>
            ) : (
              <>
                <strong>{formatCount(stand.festzuschreiben, 'Buchung wird', 'Buchungen werden')}</strong> festgeschrieben: alles, was in der Einnahmen-Ausgaben-Rechnung
                oder der UVA {jahr} zuletzt zählt.
              </>
            )}
            {stand.bleibenOffen > 0 ? ` ${formatCount(stand.bleibenOffen, 'unbezahlte Buchung bleibt', 'unbezahlte Buchungen bleiben')} offen und zählt im Jahr der Zahlung.` : null}
          </p>
          <ul className="list-disc pl-5 text-ink-muted">
            <li>Danach wird in {jahr} nichts mehr gebucht, geändert oder gelöscht – auch keine Zuordnung zu {jahr} in der Einnahmen-Ausgaben-Rechnung.</li>
            <li>Anlagen und Abschreibung, Eigenverbrauch und Fahrten von {jahr} bleiben, wie sie sind; Belege der festgeschriebenen Buchungen bleiben bei ihnen.</li>
            <li>Eine Korrektur ist dann ein Storno im offenen Jahr.</li>
            {(stand.uvaDifferenzen ?? []).length > 0 ? <li>Die Unterschiede zwischen UVA-Meldung und Büchern bleiben, wie sie sind.</li> : null}
            <li>Bücher und Belege sind mindestens bis {formatDate(stand.aufbewahrenBis)} aufzubewahren.</li>
          </ul>
        </div>

        <Notice kind="warning">Der Abschluss lässt sich nicht zurücknehmen. Am besten vorher die Jahresmappe {jahr} herunterladen.</Notice>

        <TextAreaField label="Notiz (freiwillig)" hint="Zum Beispiel, wann die Erklärungen abgegeben wurden." error={errors.notiz?.message} rows={2} {...register('notiz')} />
        <div>
          <CheckField label={`Ja, das Jahr ${jahr} abschließen. Das lässt sich nicht zurücknehmen.`} {...register('verstanden')} />
          {errors.verstanden?.message ? (
            <p role="alert" className="mt-1 text-sm text-danger">
              {errors.verstanden.message}
            </p>
          ) : null}
        </div>

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-0">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? 'Wird abgeschlossen …' : `Jahr ${jahr} abschließen`}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
