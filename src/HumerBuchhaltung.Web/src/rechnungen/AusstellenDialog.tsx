import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungQuery, useAusstellen, type Pflichtangabe, type RechnungView } from '../api/rechnungen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'
import { betragText } from './Pruefung.tsx'

/**
 * The one confirmation before an invoice is final. It says in plain words what happens: the number,
 * no change afterwards, the Einnahme in the books, the PDF as its Beleg – and that nothing is sent.
 * The draft is read for the chosen invoice date, so that number and findings are those of that day.
 */
export function AusstellenDialog({
  mandantId,
  id,
  version,
  datum,
  faelligAm,
  onClose,
  onAusgestellt,
}: {
  mandantId: string
  id: string
  version: number
  datum: string
  faelligAm: string | null
  onClose: () => void
  onAusgestellt: (rechnung: RechnungView) => void
}) {
  const entwurf = useQuery({
    ...rechnungQuery(mandantId, id, datum),
    staleTime: 0,
  })
  const ausstellen = useAusstellen(mandantId)
  const [fehler, setFehler] = useState<{
    saetze: string[]
    befunde: Pflichtangabe[]
  } | null>(null)

  function bestaetigen() {
    setFehler(null)
    ausstellen.mutate(
      { id, eingabe: { rechnungsdatum: datum, faelligAm, version } },
      {
        onSuccess: onAusgestellt,
        onError: (error) => {
          // The server's sentences: per field, the whole list of what is missing, or why it refused.
          const befunde =
            error instanceof ApiError && Array.isArray(error.extensions['pflichtangaben']) ? (error.extensions['pflichtangaben'] as Pflichtangabe[]) : []
          const saetze =
            error instanceof ApiError && Object.keys(error.fieldErrors).length > 0 && befunde.length === 0
              ? Object.values(error.fieldErrors).flat()
              : [errorText(error, 'Die Rechnung konnte nicht ausgestellt werden.')]
          setFehler({ saetze, befunde })
        },
      },
    )
  }

  const daten = entwurf.data
  const blockiert = (daten?.pflichtangaben ?? []).filter((befund) => befund.blockiert)
  const faelle = (daten?.positionen ?? []).filter((position) => position.vermittlungsfallId).length

  return (
    <Dialog title="Rechnung ausstellen?" description="Bitte einmal durchlesen; danach ist die Rechnung fertig." onClose={onClose}>
      {entwurf.isPending ? (
        <Loading>Der Entwurf wird geprüft …</Loading>
      ) : entwurf.isError ? (
        <Notice kind="error">{errorText(entwurf.error)}</Notice>
      ) : (
        <div className="grid gap-4">
          <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1.5">
            <dt className="text-ink-muted">Nummer</dt>
            <dd className="font-semibold tabular-nums">{daten?.naechsteNummer ?? '–'}</dd>
            <dt className="text-ink-muted">Rechnungsdatum</dt>
            <dd className="tabular-nums">{formatDate(datum)}</dd>
            <dt className="text-ink-muted">Zahlbar bis</dt>
            <dd className="tabular-nums">{faelligAm ? formatDate(faelligAm) : 'nach dem Zahlungsziel der Einstellungen'}</dd>
            <dt className="text-ink-muted">An</dt>
            <dd>{daten?.empfaenger.name ?? '–'}</dd>
            <dt className="text-ink-muted">Betrag</dt>
            <dd className="font-semibold tabular-nums">{daten ? betragText(daten) : '–'}</dd>
          </dl>

          {blockiert.length > 0 ? (
            <Notice kind="warning">
              Zum Rechnungsdatum {formatDate(datum)} fehlt noch: {blockiert.map((befund) => befund.text).join(' ')}
            </Notice>
          ) : (
            <ul className="grid list-disc gap-1.5 pl-5">
              <li>
                Die Rechnung bekommt die Nummer {daten?.naechsteNummer}. Danach lässt sie sich weder ändern noch löschen; korrigiert wird nur mit einer
                Stornorechnung.
              </li>
              <li>Die Einnahme über {daten ? betragText(daten) : ''} wird gebucht, noch als unbezahlt.</li>
              <li>Das PDF wird erstellt und als Beleg zur Buchung abgelegt.</li>
              {faelle > 0 ? <li>{faelle === 1 ? 'Der Vermittlungsfall gilt' : `Die ${faelle} Vermittlungsfälle gelten`} dann als abgerechnet.</li> : null}
              <li>Verschickt wird nichts: Das PDF danach herunterladen und selbst an den Kunden schicken.</li>
            </ul>
          )}

          {fehler ? (
            <Notice kind="error">
              {fehler.saetze.join(' ')}
              {fehler.befunde.filter((befund) => befund.blockiert).length > 0
                ? ` ${fehler.befunde
                    .filter((befund) => befund.blockiert)
                    .map((befund) => befund.text)
                    .join(' ')}`
                : ''}
            </Notice>
          ) : null}
        </div>
      )}
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" onClick={bestaetigen} disabled={ausstellen.isPending || !daten || blockiert.length > 0}>
          {ausstellen.isPending ? 'Wird ausgestellt …' : 'Ausstellen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
