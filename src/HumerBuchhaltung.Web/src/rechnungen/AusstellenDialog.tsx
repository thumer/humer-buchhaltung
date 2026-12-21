import { useQuery } from '@tanstack/react-query'
import { ExternalLink } from 'lucide-react'
import { useState } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungQuery, rechnungVorschauPdfUrl, useAusstellen, type Pflichtangabe, type RechnungView } from '../api/rechnungen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, FieldGroup } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { betragText } from './Pruefung.tsx'

/**
 * The one confirmation before an invoice is final. It says in plain words what happens: the number,
 * no change afterwards, the Einnahme in the books, the PDF as its Beleg – and that nothing is sent.
 *
 * It reads the draft afresh and shows nothing to confirm until the answer is for exactly the version
 * that was saved: a cached answer of an earlier amount is never shown beside an enabled button. A
 * Kleinunternehmer limit that is exceeded is confirmed here once, with the server's sentence; the
 * correction of a paid invoice asks whether its payment carries over.
 */
export function AusstellenDialog({
  mandantId,
  id,
  version,
  onClose,
  onAusgestellt,
}: {
  mandantId: string
  id: string
  /** The version just saved; only an answer for it may be confirmed. */
  version: number
  onClose: () => void
  onAusgestellt: (rechnung: RechnungView) => void
}) {
  const entwurf = useQuery({ ...rechnungQuery(mandantId, id), staleTime: 0, gcTime: 0 })
  const ausstellen = useAusstellen(mandantId)
  const [grenzeGelesen, setGrenzeGelesen] = useState(false)
  const [uebertragen, setUebertragen] = useState<boolean | null>(null)
  const [fehler, setFehler] = useState<{ saetze: string[]; befunde: Pflichtangabe[] } | null>(null)

  // Fresh, finished and for the version saved – otherwise it is still loading.
  const daten = entwurf.data && !entwurf.isFetching && entwurf.data.version === version ? entwurf.data : undefined
  const veraltet = entwurf.data !== undefined && !entwurf.isFetching && entwurf.data.version !== version
  const befunde = daten?.pflichtangaben ?? []
  const grenze = befunde.filter((befund) => befund.blockiert && befund.field === 'grenzeBestaetigt')
  const blockiert = befunde.filter((befund) => befund.blockiert && befund.field !== 'grenzeBestaetigt')
  const faelle = (daten?.positionen ?? []).filter((position) => position.vermittlungsfallId).length
  const bereit = daten !== undefined && blockiert.length === 0 && (grenze.length === 0 || grenzeGelesen) && (!daten.zahlungUebertragbar || uebertragen !== null)

  async function bestaetigen() {
    if (!daten || !bereit) return
    setFehler(null)
    try {
      // Awaited rather than a callback: once issued, the page shows the invoice and this dialog is gone before a callback would run.
      const rechnung = await ausstellen.mutateAsync({
        id,
        // Invoice date and due date are those stored with the draft.
        eingabe: {
          rechnungsdatum: null,
          faelligAm: null,
          version,
          grenzeBestaetigt: grenze.length > 0 ? true : undefined,
          zahlungUebertragen: daten.zahlungUebertragbar ? uebertragen === true : undefined,
        },
      })
      onAusgestellt(rechnung)
    } catch (error) {
      // The server's sentences: per field, the whole list of what is missing, or why it refused.
      const gemeldet =
        error instanceof ApiError && Array.isArray(error.extensions['pflichtangaben']) ? (error.extensions['pflichtangaben'] as Pflichtangabe[]) : []
      const saetze =
        error instanceof ApiError && Object.keys(error.fieldErrors).length > 0 && gemeldet.length === 0
          ? Object.values(error.fieldErrors).flat()
          : [errorText(error, 'Die Rechnung konnte nicht ausgestellt werden.')]
      setFehler({ saetze, befunde: gemeldet })
      // A new finding (the limit, a case settled elsewhere) shows at once.
      void entwurf.refetch()
    }
  }

  const datum = daten?.rechnungsdatum ?? null

  return (
    <Dialog title="Rechnung ausstellen?" description="Bitte einmal durchlesen; danach ist die Rechnung fertig." onClose={onClose}>
      {entwurf.isError ? (
        <Notice kind="error">{errorText(entwurf.error)}</Notice>
      ) : veraltet ? (
        <Notice kind="warning">Der Entwurf wurde inzwischen an anderer Stelle geändert. Bitte schließen und die Seite neu laden.</Notice>
      ) : !daten ? (
        <Loading>Der gespeicherte Entwurf wird geprüft …</Loading>
      ) : (
        <div className="grid gap-4">
          <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1.5">
            <dt className="text-ink-muted">Nummer</dt>
            <dd className="font-semibold tabular-nums">{daten.naechsteNummer ?? '–'}</dd>
            <dt className="text-ink-muted">Rechnungsdatum</dt>
            <dd className="tabular-nums">{datum ? formatDate(datum) : 'heute'}</dd>
            <dt className="text-ink-muted">Zahlbar bis</dt>
            <dd className="tabular-nums">{daten.faelligAmVorschlag ? formatDate(daten.faelligAmVorschlag) : 'nach dem Zahlungsziel der Einstellungen'}</dd>
            <dt className="text-ink-muted">An</dt>
            <dd>{daten.empfaenger.name ?? '–'}</dd>
            <dt className="text-ink-muted">Betrag</dt>
            <dd className="font-semibold tabular-nums">{betragText(daten)}</dd>
          </dl>

          {blockiert.length === 0 ? (
            <a
              href={rechnungVorschauPdfUrl(mandantId, id, { version })}
              target="_blank"
              rel="noopener"
              className="inline-flex items-center gap-1.5 justify-self-start text-sm"
            >
              <ExternalLink aria-hidden="true" className="size-4" />
              Vorschau ansehen
              <span className="sr-only"> (öffnet in neuem Tab)</span>
            </a>
          ) : null}

          {blockiert.length > 0 ? (
            <Notice kind="warning">
              {datum ? `Zum Rechnungsdatum ${formatDate(datum)}` : 'Heute'} fehlt noch: {blockiert.map((befund) => befund.text).join(' ')}
            </Notice>
          ) : (
            <ul className="grid list-disc gap-1.5 pl-5">
              <li>
                Die Rechnung bekommt die Nummer {daten.naechsteNummer}. Danach lässt sie sich weder ändern noch löschen; korrigiert wird nur mit einer
                Stornorechnung.
              </li>
              <li>
                Die Einnahme über {betragText(daten)} wird gebucht
                {daten.zahlungUebertragbar && uebertragen === true ? ', bezahlt mit dem Geld der stornierten Rechnung.' : ', noch als unbezahlt.'}
              </li>
              <li>Das PDF wird erstellt und als Beleg zur Buchung abgelegt.</li>
              {faelle > 0 ? <li>{faelle === 1 ? 'Der Vermittlungsfall gilt' : `Die ${faelle} Vermittlungsfälle gelten`} dann als abgerechnet.</li> : null}
              <li>Verschickt wird nichts: Das PDF danach herunterladen und selbst an den Kunden schicken.</li>
            </ul>
          )}

          {grenze.length > 0 && blockiert.length === 0 ? (
            <div className="grid gap-3 rounded-control bg-warning-soft px-3.5 py-3">
              <p>{grenze.map((befund) => befund.text).join(' ')}</p>
              <p>
                Wer die Kleinunternehmergrenze überschreitet, muss Umsatzsteuer verrechnen; diese Rechnung würde trotzdem ohne Umsatzsteuer ausgestellt. Im
                Zweifel vorher mit der Steuerberatung sprechen und das Steuerprofil ändern.
              </p>
              <CheckField
                label="Verstanden: trotzdem ohne Umsatzsteuer ausstellen"
                checked={grenzeGelesen}
                onChange={(event) => setGrenzeGelesen(event.target.checked)}
              />
            </div>
          ) : null}

          {daten.zahlungUebertragbar && blockiert.length === 0 ? (
            <FieldGroup
              legend="Die stornierte Rechnung war schon bezahlt. Gilt dieses Geld für die neue Rechnung?"
              hint="Übertragen geht nur bei gleichem Bruttobetrag. Geht das Geld zurück, bei der Stornorechnung „bezahlt am“ mit dem Tag der Rückzahlung bestätigen."
            >
              <label className="grid grid-cols-[auto_1fr] items-start gap-2.5">
                <input
                  type="radio"
                  name="zahlung-uebertragen"
                  className="mt-0.5 size-5 accent-accent"
                  checked={uebertragen === true}
                  onChange={() => setUebertragen(true)}
                />
                <span>Ja, die Zahlung auf diese Rechnung übertragen; sie gilt dann gleich als bezahlt.</span>
              </label>
              <label className="grid grid-cols-[auto_1fr] items-start gap-2.5">
                <input
                  type="radio"
                  name="zahlung-uebertragen"
                  className="mt-0.5 size-5 accent-accent"
                  checked={uebertragen === false}
                  onChange={() => setUebertragen(false)}
                />
                <span>Nein, das Geld geht an den Kunden zurück; diese Rechnung bleibt offen.</span>
              </label>
            </FieldGroup>
          ) : null}

          {fehler ? (
            <Notice kind="error">
              {fehler.saetze.join(' ')}
              {fehler.befunde.filter((befund) => befund.blockiert && befund.field !== 'grenzeBestaetigt').length > 0
                ? ` ${fehler.befunde
                    .filter((befund) => befund.blockiert && befund.field !== 'grenzeBestaetigt')
                    .map((befund) => befund.text)
                    .join(' ')}`
                : ''}
            </Notice>
          ) : null}
        </div>
      )}
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" onClick={() => void bestaetigen()} disabled={ausstellen.isPending || !bereit}>
          {ausstellen.isPending ? 'Wird ausgestellt …' : 'Ausstellen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
