import { useState, type Ref } from 'react'
import { ApiError } from '../../../api/client.ts'
import { useMeldeUva, type UvaErgebnis, type UvaZeitraum } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { DateField } from '../../../ui/Field.tsx'
import { formatCount, formatDate } from '../../../ui/format.ts'
import { Section } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import { ergebnisText, zeitraumWort } from './uva.ts'

/**
 * The last step: once the figures are sent in FinanzOnline, the period is marked as reported,
 * with the day it was sent. The figures reported are stored for good and cannot be taken back, so
 * here a question with the consequences comes first instead of an undo. Its Buchungen stay
 * changeable until the year is closed; the page then shows the difference to the report. A period
 * can be marked from the day after it ended (the server says from when).
 */
export function Melden({
  zeitraum,
  heute,
  ergebnis,
  wartend,
  buttonRef,
  onGemeldet,
}: {
  zeitraum: UvaZeitraum
  /** Today in Austria, as the server says: the default for the day it was sent. */
  heute: string
  /** Today's result, which is what gets reported. */
  ergebnis: UvaErgebnis
  /** Vorschläge and Belege dated in the period, missing from what gets reported. */
  wartend: { vorschlaege: number; belege: number }
  buttonRef: Ref<HTMLButtonElement>
  onGemeldet: () => void
}) {
  const mandantId = useMandantId()
  const melden = useMeldeUva(mandantId)
  const toast = useToast()
  const [fragen, setFragen] = useState(false)
  const [gemeldetAm, setGemeldetAm] = useState(heute)
  // The server refuses while Vorschläge of the period wait. The dialog names them, so confirming it confirms them too;
  // when the server knows of more than the page (an earlier Vorschlag caught up into this period), it asks once more.
  const [vorschlaegeNachgefragt, setVorschlaegeNachgefragt] = useState(false)
  const wort = zeitraumWort(zeitraum)
  const laufend = zeitraum.lage === 'Laufend' || heute < zeitraum.meldbarAb

  function oeffnen() {
    melden.reset()
    setGemeldetAm(heute)
    setVorschlaegeNachgefragt(false)
    setFragen(true)
  }

  function abbrechen() {
    if (melden.isPending) return
    setFragen(false)
  }

  function bestaetigen() {
    melden.mutate(
      { kennung: zeitraum.kennung, gemeldetAm, trotzOffenerVorschlaege: wartend.vorschlaege > 0 || vorschlaegeNachgefragt },
      {
        onSuccess: () => {
          setFragen(false)
          toast({ text: `${zeitraum.bezeichnung} ist als gemeldet markiert.` })
          onGemeldet()
        },
        onError: (error) => {
          if (error instanceof ApiError && error.status === 409 && typeof error.extensions['offeneVorschlaege'] === 'number') setVorschlaegeNachgefragt(true)
        },
      },
    )
  }

  const fehler = melden.error
  const feldFehler = fehler instanceof ApiError ? fehler.fieldErrors['gemeldetAm']?.[0] : undefined

  // The dialog stays mounted while the period turns to Gemeldet behind it, until the change is done.
  const dialog = fragen ? (
    <Dialog title={`${zeitraum.bezeichnung} als gemeldet markieren?`} onClose={abbrechen}>
      <form
        className="grid gap-4"
        onSubmit={(event) => {
          event.preventDefault()
          bestaetigen()
        }}
      >
        <p>Bitte erst markieren, wenn die UVA in FinanzOnline abgeschickt ist. Danach gilt:</p>
        <ul className="grid list-disc gap-2 pl-5">
          <li>Die gemeldeten Werte werden gespeichert und bleiben so stehen.</li>
          <li>
            Die Buchungen {wort === 'Quartal' ? 'dieses Quartals' : 'dieses Monats'} lassen sich weiter ändern, bis das Jahr abgeschlossen ist. Ändert sich etwas, zeigt die
            UVA den Unterschied zur Meldung.
          </li>
          {wartend.vorschlaege + wartend.belege > 0 ? (
            <li>
              {[wartend.vorschlaege > 0 && `${formatCount(wartend.vorschlaege, 'Vorschlag', 'Vorschläge')} im Eingang`, wartend.belege > 0 && formatCount(wartend.belege, 'Beleg', 'Belege')]
                .filter(Boolean)
                .join(' und ')}{' '}
              aus diesem {wort} {wartend.vorschlaege + wartend.belege === 1 ? 'fehlt' : 'fehlen'} in den gemeldeten Werten. Später gebucht, {wartend.vorschlaege + wartend.belege === 1 ? 'zeigt er sich' : 'zeigen sie sich'} als Unterschied zur Meldung.
            </li>
          ) : null}
        </ul>
        <DateField
          label="In FinanzOnline abgeschickt am"
          value={gemeldetAm}
          min={zeitraum.meldbarAb}
          max={heute}
          required
          onChange={(event) => setGemeldetAm(event.target.value)}
          error={feldFehler}
        />
        <p>
          Gemeldet wird: <strong className="tabular-nums">{ergebnisText(ergebnis)}</strong>. Das Markieren lässt sich nicht rückgängig machen.
        </p>
        {fehler && !feldFehler ? <Notice kind="error">{fehler.message}</Notice> : null}
        <DialogActions>
          <Button onClick={abbrechen} disabled={melden.isPending}>
            Abbrechen
          </Button>
          <Button type="submit" variant="danger" disabled={melden.isPending || gemeldetAm === ''}>
            {melden.isPending ? 'Wird markiert …' : vorschlaegeNachgefragt ? 'Trotzdem als gemeldet markieren' : 'Ja, als gemeldet markieren'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  ) : null

  const inhalt =
    zeitraum.status !== 'Offen' ? null : zeitraum.lage === 'Kommend' ? (
      <Notice className="mt-10">
        {wort === 'Quartal' ? 'Dieses Quartal' : 'Dieser Monat'} beginnt erst am {formatDate(zeitraum.von)}.
      </Notice>
    ) : (
      <Section
        title="Abgeschickt?"
        lead={
          laufend
            ? `${wort === 'Quartal' ? 'Das Quartal' : 'Der Monat'} läuft noch bis ${formatDate(zeitraum.bis)}. Als gemeldet markieren lässt ${wort === 'Quartal' ? 'es' : 'er'} sich ab ${formatDate(zeitraum.meldbarAb)}, gemeldet und bezahlt wird spätestens am ${formatDate(zeitraum.faelligAm)}.`
            : `Sind die Werte in FinanzOnline abgeschickt, hier als gemeldet markieren. Die Buchungen des ${wort === 'Quartal' ? 'Quartals' : 'Monats'} bleiben danach änderbar; die UVA zeigt dann den Unterschied zur Meldung.`
        }
      >
        {laufend ? null : (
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
