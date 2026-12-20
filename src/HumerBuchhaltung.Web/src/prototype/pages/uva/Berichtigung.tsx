import { useState, type Ref } from 'react'
import { ApiError } from '../../../api/client.ts'
import { useBerichtigeUva, type UvaAuswertung, type UvaMeldung } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { DateField } from '../../../ui/Field.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Section } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import { ergebnisText } from './uva.ts'

/** The reports of a period, oldest first: the first one and every Berichtigung, by whom and when. */
export function Verlauf({ meldungen }: { meldungen: readonly UvaMeldung[] }) {
  if (meldungen.length === 0) return null
  return (
    <Section
      title="Meldungen"
      lead="Was gemeldet ist, bleibt so stehen. Eine Berichtigung kommt als eigene Meldung dazu; die Meldung davor bleibt, wie sie war. Verglichen wird mit der neuesten."
    >
      <ol className="grid gap-2">
        {meldungen.map((meldung) => (
          <li key={meldung.id} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 rounded-card border border-line bg-surface px-4 py-3">
            <span>
              <span className="font-semibold">{meldung.berichtigung ? 'Berichtigung' : 'Meldung'}</span> am {formatDate(meldung.gemeldetAm)}
              <span className="block text-sm text-ink-muted">
                markiert von {meldung.erfasstVon || 'unbekannt'} am {formatDate(meldung.erfasstAm)}
                {meldung.regelwerk ? `, berechnet mit ${meldung.regelwerk}` : ''}
              </span>
            </span>
            <span className="font-semibold tabular-nums">{ergebnisText(meldung.ergebnis)}</span>
          </li>
        ))}
      </ol>
    </Section>
  )
}

/**
 * Once a Berichtigung with the figures by the books is sent in FinanzOnline, it is marked here with the day it was sent.
 * It is a report of its own; the one before stays as it was, and from then on the books are compared with the Berichtigung.
 * Only while the books differ from the newest report: the server refuses otherwise.
 */
export function BerichtigungMelden({
  auswertung,
  unterschied,
  heute,
  buttonRef,
  onBerichtigt,
}: {
  auswertung: UvaAuswertung
  /** Whether the books differ from the newest report. */
  unterschied: boolean
  heute: string
  buttonRef: Ref<HTMLButtonElement>
  onBerichtigt: () => void
}) {
  const [fragen, setFragen] = useState(false)
  const letzte = auswertung.zeitraum.gemeldet
  if (!unterschied || !letzte) return null

  return (
    <Section
      title="Berichtigung abgeschickt?"
      lead="Wer den Unterschied jetzt melden will, gibt in FinanzOnline eine berichtigte UVA mit den Werten laut Büchern ab. Ist sie abgeschickt, hier markieren."
    >
      <Button ref={buttonRef} variant="primary" onClick={() => setFragen(true)} className="max-sm:w-full">
        Berichtigung als gemeldet markieren …
      </Button>
      {fragen ? (
        <BerichtigungDialog
          auswertung={auswertung}
          heute={heute}
          letzte={letzte}
          onClose={() => setFragen(false)}
          onBerichtigt={() => {
            setFragen(false)
            onBerichtigt()
          }}
        />
      ) : null}
    </Section>
  )
}

function BerichtigungDialog({
  auswertung,
  heute,
  letzte,
  onClose,
  onBerichtigt,
}: {
  auswertung: UvaAuswertung
  heute: string
  letzte: UvaMeldung
  onClose: () => void
  onBerichtigt: () => void
}) {
  const mandantId = useMandantId()
  const berichtigen = useBerichtigeUva(mandantId)
  const toast = useToast()
  const [gemeldetAm, setGemeldetAm] = useState(heute)
  const { zeitraum, ergebnis } = auswertung
  const fehler = berichtigen.error
  const feldFehler = fehler instanceof ApiError ? fehler.fieldErrors['gemeldetAm']?.[0] : undefined

  function bestaetigen() {
    berichtigen.mutate(
      { kennung: zeitraum.kennung, gemeldetAm },
      {
        onSuccess: () => {
          toast({ text: `Die Berichtigung für ${zeitraum.bezeichnung} ist als gemeldet markiert.` })
          onBerichtigt()
        },
      },
    )
  }

  return (
    <Dialog
      title={`Berichtigung ${zeitraum.bezeichnung} als gemeldet markieren?`}
      onClose={() => {
        if (!berichtigen.isPending) onClose()
      }}
    >
      <form
        className="grid gap-4"
        onSubmit={(event) => {
          event.preventDefault()
          bestaetigen()
        }}
      >
        <p>Bitte erst markieren, wenn die berichtigte UVA in FinanzOnline abgeschickt ist. Danach gilt:</p>
        <ul className="grid list-disc gap-2 pl-5">
          <li>Die Berichtigung wird mit den Werten laut Büchern als eigene Meldung gespeichert.</li>
          <li>Die Meldung vom {formatDate(letzte.gemeldetAm)} bleibt, wie sie war, und steht weiter unter „Meldungen“.</li>
          <li>Ab dann vergleicht diese Seite die Bücher mit der Berichtigung. Die Buchungen bleiben änderbar, bis das Jahr abgeschlossen ist.</li>
        </ul>
        <DateField
          label="Berichtigung abgeschickt am"
          value={gemeldetAm}
          min={letzte.gemeldetAm}
          max={heute}
          required
          onChange={(event) => setGemeldetAm(event.target.value)}
          error={feldFehler}
        />
        <p>
          Berichtigt auf: <strong className="tabular-nums">{ergebnis ? ergebnisText(ergebnis) : '–'}</strong> statt {ergebnisText(letzte.ergebnis)}. Das Markieren lässt
          sich nicht rückgängig machen.
        </p>
        {fehler && !feldFehler ? <Notice kind="error">{fehler.message}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose} disabled={berichtigen.isPending}>
            Abbrechen
          </Button>
          <Button type="submit" variant="danger" disabled={berichtigen.isPending || gemeldetAm === ''}>
            {berichtigen.isPending ? 'Wird markiert …' : 'Ja, Berichtigung markieren'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
