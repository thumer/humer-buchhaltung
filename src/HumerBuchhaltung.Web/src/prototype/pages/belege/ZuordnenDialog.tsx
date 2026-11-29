import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { SelectField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { jahrVon, summeBuchung } from '../../calc.ts'
import type { Beleg, Buchung, PrototypStammdaten } from '../../model.ts'
import { buchungenQuery, useAttachBeleg } from '../../queries.ts'

/**
 * For a document that belongs to a Buchung booked without one (say, the invoice that followed
 * by post): lays the Beleg to that Buchung instead of booking it a second time.
 */
export function ZuordnenDialog({
  beleg,
  stammdaten,
  onClose,
  onZugeordnet,
}: {
  beleg: Beleg
  stammdaten: PrototypStammdaten
  onClose: () => void
  onZugeordnet: (buchung: Buchung) => void
}) {
  const mandantId = useMandantId()
  const jahr = jahrVon(beleg.vorschlag?.belegdatum ?? beleg.datum)
  const buchungen = useQuery(buchungenQuery(mandantId, jahr))
  const attach = useAttachBeleg(mandantId)
  const partnerId = beleg.vorschlag?.partnerId

  const kandidaten = (buchungen.data ?? [])
    .filter((buchung) => !buchung.belegId && !buchung.stornoVonId)
    // The same partner first, then the newest.
    .sort((a, b) => Number(b.partnerId === partnerId) - Number(a.partnerId === partnerId) || b.belegdatum.localeCompare(a.belegdatum))
  const vorgeschlagen = kandidaten.filter((buchung) => buchung.partnerId === partnerId)

  const [gewaehlt, setGewaehlt] = useState<string | null>(null)
  const auswahl = gewaehlt ?? (vorgeschlagen.length === 1 ? (vorgeschlagen[0]?.id ?? '') : '')
  const [fehler, setFehler] = useState<string | null>(null)

  const name = (buchung: Buchung) => stammdaten.partner.find((entry) => entry.id === buchung.partnerId)?.name ?? 'Unbekannter Partner'

  async function zuordnen() {
    if (!auswahl) {
      setFehler('Bitte die Buchung wählen, zu der dieser Beleg gehört.')
      return
    }
    setFehler(null)
    try {
      onZugeordnet(await attach.mutateAsync({ buchungId: auswahl, belegId: beleg.id }))
    } catch (error) {
      setFehler(error instanceof Error ? error.message : 'Das hat nicht geklappt. Bitte noch einmal versuchen.')
    }
  }

  return (
    <Dialog
      title="Zu einer Buchung legen"
      description="Für einen Beleg, dessen Buchung schon ohne ihn erfasst ist. Er wird dann nicht noch einmal gebucht; die Beträge der Buchung bleiben, wie sie sind."
      onClose={onClose}
    >
      {buchungen.isPending ? (
        <Loading />
      ) : buchungen.isError ? (
        <Notice kind="error">Die Buchungen lassen sich gerade nicht laden. Bitte den Dialog schließen und noch einmal öffnen.</Notice>
      ) : kandidaten.length === 0 ? (
        <>
          <p className="text-ink-muted">Im Jahr {jahr} gibt es keine Buchung ohne Beleg. Dieser Beleg lässt sich nur buchen oder vorerst überspringen.</p>
          <DialogActions>
            <Button variant="primary" onClick={onClose}>
              Schließen
            </Button>
          </DialogActions>
        </>
      ) : (
        <form
          noValidate
          onSubmit={(event) => {
            event.preventDefault()
            void zuordnen()
          }}
        >
          <SelectField
            label={`Buchung ohne Beleg aus ${jahr}`}
            hint={vorgeschlagen.length > 0 ? 'Buchungen desselben Partners stehen oben.' : undefined}
            value={auswahl}
            error={fehler ?? undefined}
            onChange={(event) => {
              setGewaehlt(event.target.value)
              setFehler(null)
            }}
          >
            <option value="">Bitte wählen</option>
            {kandidaten.map((buchung) => (
              <option key={buchung.id} value={buchung.id}>
                {name(buchung)} · {buchung.belegnummer} · {formatDate(buchung.belegdatum)} · {formatEuro(summeBuchung(buchung).brutto)}
              </option>
            ))}
          </SelectField>
          <DialogActions>
            <Button onClick={onClose}>Abbrechen</Button>
            <Button type="submit" variant="primary" disabled={attach.isPending}>
              {attach.isPending ? 'Wird zugeordnet …' : 'Zuordnen'}
            </Button>
          </DialogActions>
        </form>
      )}
    </Dialog>
  )
}
