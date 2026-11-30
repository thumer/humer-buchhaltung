import { ChevronRight } from 'lucide-react'
import { useState, type Ref } from 'react'
import { ApiError } from '../../../api/client.ts'
import { useBerichtigeUva, type UvaAbweichung, type UvaAuswertung, type UvaMeldung } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { DateField } from '../../../ui/Field.tsx'
import { formatCount, formatDate } from '../../../ui/format.ts'
import { Amount, Section } from '../../../ui/Layout.tsx'
import { DataTable } from '../../../ui/Table.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import { anzahlBuchungen, ergebnisText, zeitraumWort } from './uva.ts'

/** The reports of a period, oldest first: the first one and every Berichtigung, by whom and when. */
export function Verlauf({ meldungen }: { meldungen: readonly UvaMeldung[] }) {
  if (meldungen.length === 0) return null
  return (
    <Section title="Meldungen" lead="Was hier gemeldet ist, bleibt so stehen. Eine Korrektur ist eine Berichtigung, die als eigene Meldung dazukommt.">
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
 * Today's data differ from what was reported: per Kennzahl reported, today and the difference,
 * each with the Buchungen behind it.
 */
export function Abweichung({ auswertung, onOpen }: { auswertung: UvaAuswertung; onOpen: (abweichung: UvaAbweichung) => void }) {
  const { zeitraum, abweichungen, nachtraege, ergebnis } = auswertung
  const wort = zeitraumWort(zeitraum)
  const letzte = zeitraum.gemeldet
  if (!zeitraum.abweichung || !letzte || !ergebnis) return null
  const ursachen = anzahlBuchungen(abweichungen.flatMap((entry) => entry.posten))

  return (
    <Section
      title="Weicht von der Meldung ab"
      lead={
        <>
          Gemeldet ist {ergebnisText(letzte.ergebnis)}; mit den Buchungen von heute ergibt sich {ergebnisText(ergebnis)}.{' '}
          {nachtraege.length > 0
            ? `Der Grund: ${formatCount(anzahlBuchungen(nachtraege), 'Buchung', 'Buchungen')} in diesem ${wort}, die in keiner Meldung enthalten ${anzahlBuchungen(nachtraege) === 1 ? 'ist' : 'sind'}.`
            : 'Die Abweichung kommt nicht von einzelnen Buchungen, etwa nach einer Änderung im Steuerprofil.'}{' '}
          Damit die Meldung stimmt, wird in FinanzOnline eine Berichtigung mit den Werten unten abgegeben und danach hier markiert.
        </>
      }
    >
      <DataTable
        caption={`Abweichungen ${zeitraum.bezeichnung}`}
        dense
        rows={abweichungen}
        rowKey={(entry) => entry.nummer}
        onOpen={onOpen}
        columns={[
          {
            key: 'kennzahl',
            header: 'Kennzahl',
            cell: (entry) => (
              <span className="grid">
                <span className="font-semibold tabular-nums">KZ {entry.nummer}</span>
                <span className="text-sm text-ink-muted">{entry.label}</span>
              </span>
            ),
          },
          { key: 'gemeldet', header: 'Gemeldet', align: 'right', hideOnPhone: true, cell: (entry) => <Amount value={entry.gemeldet} /> },
          { key: 'heute', header: 'Heute', align: 'right', hideOnPhone: true, cell: (entry) => <Amount value={entry.heute} /> },
          {
            key: 'differenz',
            header: 'Unterschied',
            align: 'right',
            cell: (entry) => (
              <span className="inline-flex items-center gap-1">
                <span className="grid justify-items-end">
                  <Amount value={entry.differenz} emphasis />
                  {entry.steuerDifferenz ? (
                    <span className="text-sm text-ink-muted">
                      Steuer <Amount value={entry.steuerDifferenz} />
                    </span>
                  ) : null}
                  <span className="text-sm text-ink-muted sm:hidden">
                    gemeldet <Amount value={entry.gemeldet} />
                  </span>
                </span>
                <ChevronRight aria-hidden="true" className="size-4 text-ink-muted" />
              </span>
            ),
          },
        ]}
      />
      <p className="mt-2 text-sm text-ink-muted">
        {ursachen > 0 ? `Jede Zeile zeigt die ${ursachen === 1 ? 'Buchung, die' : 'Buchungen, die'} den Unterschied ausmach${ursachen === 1 ? 't' : 'en'}.` : null}
      </p>
    </Section>
  )
}

/**
 * Once the Berichtigung is sent in FinanzOnline, it is marked here with the day it was sent;
 * that is a report of its own, and the first one stays as it was.
 */
export function BerichtigungMelden({
  auswertung,
  heute,
  buttonRef,
  onBerichtigt,
}: {
  auswertung: UvaAuswertung
  heute: string
  buttonRef: Ref<HTMLButtonElement>
  onBerichtigt: () => void
}) {
  const [fragen, setFragen] = useState(false)
  const letzte = auswertung.zeitraum.gemeldet
  if (!auswertung.zeitraum.abweichung || !letzte) return null

  return (
    <Section title="Berichtigung abgeschickt?" lead="Ist die berichtigte UVA in FinanzOnline abgeschickt, hier markieren. Das sperrt auch die Buchungen, die dazugekommen sind.">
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
          <li>Die Berichtigung wird als eigene Meldung gespeichert; die Meldung vom {formatDate(letzte.gemeldetAm)} bleibt, wie sie war.</li>
          <li>Die Buchungen, die seit der Meldung dazugekommen sind, sind dann ebenfalls gesperrt.</li>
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
          Berichtigt auf: <strong className="tabular-nums">{ergebnis ? ergebnisText(ergebnis) : '–'}</strong> statt {ergebnisText(letzte.ergebnis)}. Das lässt sich nicht
          rückgängig machen.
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
