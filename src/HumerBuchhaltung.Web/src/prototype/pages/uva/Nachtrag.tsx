import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { buchungenKeys, deleteBuchung } from '../../../api/buchungen.ts'
import { errorText } from '../../../api/queries.ts'
import { useUvaNachtrag, uvaKeys, type UvaAuswertung } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog } from '../../../ui/Dialog.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { Section } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import { BuchungForm } from '../../buchung/BuchungForm.tsx'
import { useEchteStammdaten, zuApiEingabe } from '../../buchung/echteDaten.ts'
import type { BuchungEingabe } from '../../model.ts'
import { zeitraumWort } from './uva.ts'

/**
 * A reported period takes nothing the usual way. What to do when something turns up afterwards,
 * and the one way into it: a Nachtrag, which the UVA then shows as a difference until the
 * Berichtigung is reported. A wrong figure in a reported Buchung is a Storno instead.
 */
export function Nachtrag({ auswertung, heute, onGespeichert }: { auswertung: UvaAuswertung; heute: string; onGespeichert: () => void }) {
  const { zeitraum } = auswertung
  const [offen, setOffen] = useState(false)
  const wort = zeitraumWort(zeitraum)
  const diesem = wort === 'Quartal' ? 'diesem Quartal' : 'diesem Monat'

  return (
    <Section title="Nachträglich etwas gefunden?" lead={`${zeitraum.bezeichnung} ist gemeldet; die gemeldeten Werte bleiben. Je nachdem, was fehlt:`}>
      <ul className="grid list-disc gap-2 pl-5">
        <li>
          <strong>Eine Ausgabe aus {diesem} fehlt</strong>: ganz normal buchen. Ihre Vorsteuer zählt dann im nächsten offenen Zeitraum desselben Jahres und ist dort als
          „nachgeholt“ markiert; ist im Jahr keiner mehr offen, kommt auch sie als Nachtrag.
        </li>
        <li>
          <strong>Eine Einnahme aus {diesem} fehlt</strong>, etwa eine Gutschrift, deren Geld in {diesem} eingegangen ist: als Nachtrag erfassen. Danach zeigt diese Seite den
          Unterschied zur Meldung und die Werte für die Berichtigung in FinanzOnline.
        </li>
        <li>
          <strong>Eine gemeldete Buchung ist falsch</strong> (Betrag, Steuersatz): in der Buchung „Stornieren“ wählen und richtig neu buchen. Storno und neue Buchung zählen im
          laufenden Zeitraum.
        </li>
      </ul>
      <div className="mt-4">
        <Button onClick={() => setOffen(true)} className="max-sm:w-full">
          Nachtrag erfassen …
        </Button>
      </div>
      {offen ? (
        <NachtragDialog
          auswertung={auswertung}
          heute={heute}
          onClose={() => setOffen(false)}
          onGespeichert={() => {
            setOffen(false)
            onGespeichert()
          }}
        />
      ) : null}
    </Section>
  )
}

function NachtragDialog({
  auswertung,
  heute,
  onClose,
  onGespeichert,
}: {
  auswertung: UvaAuswertung
  heute: string
  onClose: () => void
  onGespeichert: () => void
}) {
  const mandantId = useMandantId()
  const { zeitraum } = auswertung
  const stammdaten = useEchteStammdaten(mandantId, Number(zeitraum.von.slice(0, 4)))
  const nachtrag = useUvaNachtrag(mandantId)
  const queryClient = useQueryClient()
  const toast = useToast()

  const start: BuchungEingabe = { art: 'Ausgabe', partnerId: '', belegnummer: '', belegdatum: heute < zeitraum.bis ? heute : zeitraum.bis, zahlungsweg: 'Bank', herkunft: 'Manuell', positionen: [] }

  async function speichern(eingabe: BuchungEingabe) {
    const gespeichert = await nachtrag.mutateAsync({ kennung: zeitraum.kennung, eingabe: zuApiEingabe(eingabe) })
    toast({
      text: `Nachtrag „${gespeichert.belegnummer}“ gespeichert. Gemeldet wird er mit der Berichtigung.`,
      undo: () =>
        void deleteBuchung(mandantId, gespeichert.id, gespeichert.version)
          .then(() =>
            Promise.all([
              queryClient.invalidateQueries({ queryKey: uvaKeys.all(mandantId) }),
              queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
            ]),
          )
          .catch((error: unknown) => toast({ text: errorText(error) })),
    })
    onGespeichert()
  }

  return (
    <Dialog
      title={`Nachtrag für ${zeitraum.bezeichnung}`}
      description={`Für einen Beleg, der in die gemeldeten Werte gehört hätte. Bei der Ist-Besteuerung muss er im ${zeitraum.bezeichnung} bezahlt sein; sonst wird er wie gewohnt gebucht.`}
      onClose={onClose}
      size="xl"
    >
      {stammdaten.isPending ? (
        <Loading />
      ) : !stammdaten.data ? (
        <Notice kind="error">{errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}</Notice>
      ) : (
        <BuchungForm
          initial={start}
          stammdaten={stammdaten.data}
          regelwerkJahr={Number(zeitraum.von.slice(0, 4))}
          istbesteuerung={auswertung.versteuerungsart === 'Istbesteuerung'}
          autoFocus
          submitLabel="Nachtrag speichern"
          onSubmit={(eingabe) => speichern(eingabe)}
          onCancel={onClose}
        />
      )}
    </Dialog>
  )
}
