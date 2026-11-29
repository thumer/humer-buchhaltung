import { useState, type Ref } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Section } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import type { Meldezeitraum, UvaErgebnis } from '../../model.ts'
import { useMarkGemeldet } from '../../queries.ts'
import { useRueckfokus } from './useRueckfokus.ts'
import { anzahl, type Lage } from './uva.ts'

/**
 * The last step: once the figures are sent in FinanzOnline, the period is marked as reported.
 * That locks its Buchungen for good, so here, and only here, a question with the consequences
 * comes first instead of an undo. A period that has not begun cannot be marked; a running one
 * only deliberately, since what still happens in it could no longer be booked there.
 */
export function Melden({
  zeitraum,
  lage,
  ergebnis,
  wartend,
  buttonRef,
  onGemeldet,
}: {
  zeitraum: Meldezeitraum
  lage: Lage
  ergebnis: UvaErgebnis
  /** Open Vorgänge and Belege dated in the period, which could not be booked there afterwards. */
  wartend: { vorgaenge: number; belege: number }
  buttonRef: Ref<HTMLButtonElement>
  onGemeldet: () => void
}) {
  const mandantId = useMandantId()
  const markieren = useMarkGemeldet(mandantId)
  const toast = useToast()
  const [fragen, setFragen] = useState(false)
  const rueckfokus = useRueckfokus()

  function oeffnen() {
    rueckfokus.merken()
    markieren.reset()
    setFragen(true)
  }

  function abbrechen() {
    if (markieren.isPending) return
    setFragen(false)
    rueckfokus.zurueck()
  }

  function bestaetigen() {
    markieren.mutate(zeitraum.id, {
      onSuccess: () => {
        setFragen(false)
        toast({ text: `${zeitraum.bezeichnung} ist als gemeldet markiert.` })
        onGemeldet()
      },
    })
  }

  // The dialog stays mounted while the period turns to Gemeldet behind it, until the change is done.
  const dialog = fragen ? (
    <Dialog title={`${zeitraum.bezeichnung} als gemeldet markieren?`} onClose={abbrechen}>
      <div className="grid gap-4">
        <p>Bitte erst markieren, wenn die UVA in FinanzOnline abgeschickt ist. Danach gilt:</p>
        <ul className="grid list-disc gap-2 pl-5">
          <li>Die Buchungen dieses Quartals sind gesperrt und lassen sich nicht mehr ändern.</li>
          <li>In das Quartal lässt sich nichts mehr buchen. Fehler werden als Storno im laufenden Quartal korrigiert.</li>
          {wartend.vorgaenge + wartend.belege > 0 ? (
            <li>
              {[wartend.vorgaenge > 0 && `${anzahl(wartend.vorgaenge, 'Vorgang', 'Vorgänge')} im Eingang`, wartend.belege > 0 && anzahl(wartend.belege, 'Beleg', 'Belege')]
                .filter(Boolean)
                .join(' und ')}{' '}
              mit Datum in diesem Quartal {wartend.vorgaenge + wartend.belege === 1 ? 'kann' : 'können'} dann nicht mehr hierher gebucht werden.
            </li>
          ) : null}
        </ul>
        {lage === 'laufend' ? (
          <Notice kind="warning">
            Das Quartal läuft noch bis {formatDate(zeitraum.bis)}. Was bis dahin noch anfällt, kann nicht mehr in dieses Quartal.
          </Notice>
        ) : null}
        <p>
          Gemeldet wird: <strong className="tabular-nums">{ergebnis.betrag === 0 ? 'nichts zu zahlen' : `${ergebnis.art} ${formatEuro(ergebnis.betrag)}`}</strong>.
          Das Markieren lässt sich nicht rückgängig machen.
        </p>
        {markieren.error ? <Notice kind="error">{markieren.error.message}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={abbrechen} disabled={markieren.isPending}>
          Abbrechen
        </Button>
        <Button variant="danger" onClick={bestaetigen} disabled={markieren.isPending}>
          {markieren.isPending ? 'Wird markiert …' : 'Ja, als gemeldet markieren'}
        </Button>
      </DialogActions>
    </Dialog>
  ) : null

  const inhalt =
    zeitraum.status === 'Gemeldet' ? (
      <Notice className="mt-10">
        Gemeldet am {formatDate(zeitraum.gemeldetAm ?? zeitraum.bis)}. Diese Werte sind gesperrt; eine Korrektur wird als Storno im laufenden Quartal gebucht.
      </Notice>
    ) : lage === 'kommend' ? (
      <Notice className="mt-10">Dieses Quartal beginnt erst am {formatDate(zeitraum.von)}.</Notice>
    ) : (
      <Section
        title="Abgeschickt?"
        lead={
          lage === 'laufend'
            ? `Das Quartal läuft noch bis ${formatDate(zeitraum.bis)}. Gemeldet wird danach, spätestens am ${formatDate(zeitraum.faelligAm)}.`
            : 'Sind die Werte in FinanzOnline abgeschickt, hier als gemeldet markieren. Das sperrt die Buchungen des Quartals.'
        }
      >
        {lage === 'laufend' ? (
          <TextButton ref={buttonRef} onClick={oeffnen}>
            Trotzdem schon als gemeldet markieren …
          </TextButton>
        ) : (
          <Button ref={buttonRef} variant="primary" onClick={oeffnen} className="max-sm:w-full">
            Als gemeldet markieren …
          </Button>
        )}
      </Section>
    )

  // Always in the same place, so that the open dialog is not mounted anew when the content changes behind it.
  return (
    <>
      {inhalt}
      {dialog}
    </>
  )
}
