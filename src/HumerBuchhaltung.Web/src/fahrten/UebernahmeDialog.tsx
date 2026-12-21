import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { useUebernehmen, type FahrtenJahr } from '../api/fahrten.ts'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { DateField, SelectField } from '../ui/Field.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { fahrtenAnzahl, formatKm, heute } from './texte.ts'

const schema = (jahr: number) =>
  z.object({
    kategorieId: z.string().min(1, 'Bitte die Kategorie wählen, in die das Kilometergeld gebucht wird.'),
    geschaeftspartnerId: z.string().min(1, 'Bitte wählen, auf wen die Buchung lautet.'),
    datum: z.string().refine((value) => value.startsWith(`${jahr}-`), `Bitte einen Tag im Jahr ${jahr} angeben.`),
  })

type Werte = z.infer<ReturnType<typeof schema>>

/**
 * The one deliberate step at the end of the year: the Kilometergeld of the year goes into the books
 * as one expense. The dialog says what will be booked and what follows from it before anything happens.
 */
export function UebernahmeDialog({
  mandantId,
  jahr,
  onDone,
  onClose,
}: {
  mandantId: string
  jahr: FahrtenJahr
  onDone: (result: FahrtenJahr) => void
  onClose: () => void
}) {
  const uebernehmen = useUebernehmen(mandantId)
  const partner = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const [fehler, setFehler] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema(jahr.jahr)),
    defaultValues: {
      kategorieId: jahr.reisekategorien.length === 1 ? jahr.reisekategorien[0]!.id : '',
      geschaeftspartnerId: jahr.vorgeschlagenerPartnerId ?? '',
      datum: `${jahr.jahr}-12-31`,
    },
  })

  const summen = jahr.summen
  const jahrLaeuftNoch = heute() < `${jahr.jahr}-12-31`

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      onDone(await uebernehmen.mutateAsync({ jahr: jahr.jahr, eingabe: werte }))
    } catch (error) {
      const felder = Object.entries(error instanceof ApiError ? error.fieldErrors : {}).filter(([name]) => name in werte)
      felder.forEach(([name, messages]) => setError(name as keyof Werte, { message: messages.join(' ') }))
      if (felder.length === 0) setFehler(errorText(error, 'Das hat nicht geklappt.'))
    }
  })

  if (jahr.reisekategorien.length === 0) {
    return (
      <Dialog title={`Kilometergeld ${jahr.jahr} übernehmen`} onClose={onClose}>
        <Notice kind="warning">
          Es gibt noch keine Kategorie, die {jahr.jahr} in die Zeile „Reise- und Fahrtspesen“ der Einnahmen-Ausgaben-Rechnung führt. Bitte unter Stammdaten → Kategorien eine
          Ausgaben-Kategorie wie „Fahrtkosten“ anlegen oder einer bestehenden diese Zeile für {jahr.jahr} zuordnen; danach geht die Übernahme.
        </Notice>
        <DialogActions>
          <Button onClick={onClose}>Schließen</Button>
          <Link
            to="/m/$mandantId/stammdaten/$section"
            params={{ mandantId, section: 'kategorien' }}
            className="inline-flex min-h-11 items-center justify-center rounded-control border border-line-strong bg-surface px-4 font-medium text-ink no-underline hover:bg-sunken"
          >
            Zu den Kategorien
          </Link>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Dialog title={`Kilometergeld ${jahr.jahr} übernehmen`} size="lg" onClose={onClose}>
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <div className="grid gap-2">
          <p>
            Gebucht wird eine Ausgabe über <strong className="tabular-nums">{formatEuro(summen.betrag)}</strong>: das Kilometergeld aus {fahrtenAnzahl(summen.anzahl)} mit{' '}
            {formatKm(summen.kmGefahren)}, ohne Vorsteuer, als „privat ausgelegt“, mit der Belegnummer „Fahrtenliste {jahr.jahr}“.
          </p>
          <ul className="list-disc pl-5 text-ink-muted">
            <li>Danach lassen sich die Fahrten {jahr.jahr} nicht mehr ändern, ergänzen oder löschen.</li>
            <li>
              Solange das Jahr nicht abgeschlossen ist, lässt sich die Übernahme zurücknehmen – auch wenn der Zeitraum schon gemeldet ist; die Buchung verschwindet dann
              wieder.
            </li>
          </ul>
        </div>

        {jahrLaeuftNoch ? (
          <Notice kind="warning">
            Das Jahr {jahr.jahr} ist noch nicht vorbei. Fahrten bis Jahresende kommen nur dazu, wenn die Übernahme zurückgenommen und wiederholt wird.
          </Notice>
        ) : null}

        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField
            label="Kategorie"
            error={errors.kategorieId?.message}
            hint={jahr.reisekategorien.length === 1 ? 'Die Kategorie für Reise- und Fahrtspesen.' : undefined}
            {...register('kategorieId')}
          >
            {jahr.reisekategorien.length > 1 ? <option value="">Bitte wählen</option> : null}
            {jahr.reisekategorien.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </SelectField>
          <SelectField
            key={partner.data ? 'partner' : 'laden'}
            label="Geschäftspartner der Buchung"
            error={errors.geschaeftspartnerId?.message}
            hint="Auf wen die Buchung lautet, etwa die Beteiligten, die die Fahrten bezahlt haben."
            {...register('geschaeftspartnerId')}
          >
            <option value="">Bitte wählen</option>
            {(partner.data ?? []).map((entry) => (
              <option key={entry.id} value={entry.id}>
                {String(entry.data['name'] ?? '')}
              </option>
            ))}
          </SelectField>
          <DateField
            label="Datum der Buchung"
            error={errors.datum?.message}
            hint={`Üblich ist der ${formatDate(`${jahr.jahr}-12-31`)}.`}
            {...register('datum')}
          />
        </div>

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-0">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? 'Wird übernommen …' : `${formatEuro(summen.betrag)} übernehmen`}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
