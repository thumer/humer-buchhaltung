import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useLinkBeleg, type Beleg } from '../../../api/belege.ts'
import { buchungenJahrQuery, buchungenKeys, type BuchungView } from '../../../api/buchungen.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { SelectField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Segmented } from '../../../ui/Segmented.tsx'
import { zuBuchung } from '../../buchung/echteDaten.ts'
import { summeBuchung } from '../../calc.ts'

/**
 * For a document that belongs to a Buchung booked without one (say, the invoice that followed by
 * post): lays the Beleg to that Buchung instead of booking it a second time. Offers the stored
 * Buchungen without a Beleg of the year chosen above and of the year before, the newest first.
 */
export function ZuordnenDialog({
  beleg,
  jahr,
  onClose,
  onZugeordnet,
}: {
  beleg: Beleg
  jahr: number
  onClose: () => void
  onZugeordnet: (buchung: BuchungView) => void
}) {
  const mandantId = useMandantId()
  const queryClient = useQueryClient()
  const [imJahr, setImJahr] = useState(jahr)
  const buchungen = useQuery(buchungenJahrQuery(mandantId, imJahr))
  const link = useLinkBeleg(mandantId)

  const kandidaten = (buchungen.data?.buchungen ?? [])
    .filter((buchung) => buchung.belegIds.length === 0 && !buchung.stornoVonId && !buchung.storniertDurch)
    .sort((a, b) => b.belegdatum.localeCompare(a.belegdatum))

  const [gewaehlt, setGewaehlt] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)

  async function zuordnen() {
    const buchung = kandidaten.find((entry) => entry.id === gewaehlt)
    if (!buchung) {
      setFehler('Bitte die Buchung wählen, zu der dieser Beleg gehört.')
      return
    }
    setFehler(null)
    try {
      await link.mutateAsync({ belegId: beleg.id, buchungId: buchung.id })
      void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
      onZugeordnet(buchung)
    } catch (error) {
      setFehler(errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.'))
    }
  }

  return (
    <Dialog
      title="Zu einer Buchung legen"
      description="Für einen Beleg, dessen Buchung schon ohne ihn erfasst ist. Er wird dann nicht noch einmal gebucht; die Beträge der Buchung bleiben, wie sie sind."
      onClose={onClose}
    >
      <form
        noValidate
        className="grid gap-5"
        onSubmit={(event) => {
          event.preventDefault()
          void zuordnen()
        }}
      >
        <Segmented<string>
          label="Jahr"
          value={String(imJahr)}
          onValueChange={(neu) => {
            setImJahr(Number(neu))
            setGewaehlt('')
            setFehler(null)
          }}
          options={[jahr - 1, jahr].map((option) => ({ value: String(option), label: String(option) }))}
        />
        {buchungen.isPending ? (
          <Loading />
        ) : buchungen.isError ? (
          <Notice kind="error">Die Buchungen lassen sich gerade nicht laden. Bitte den Dialog schließen und noch einmal öffnen.</Notice>
        ) : kandidaten.length === 0 ? (
          <p className="text-ink-muted">Im Jahr {imJahr} gibt es keine Buchung ohne Beleg. Dieser Beleg lässt sich nur buchen oder vorerst überspringen.</p>
        ) : (
          <SelectField
            label={`Buchung ohne Beleg aus ${imJahr}`}
            hint="Die neuesten stehen oben."
            value={gewaehlt}
            error={fehler ?? undefined}
            onChange={(event) => {
              setGewaehlt(event.target.value)
              setFehler(null)
            }}
          >
            <option value="">Bitte wählen</option>
            {kandidaten.map((buchung) => (
              <option key={buchung.id} value={buchung.id}>
                {buchung.partnerName} · {buchung.belegnummer} · {formatDate(buchung.belegdatum)} · {formatEuro(summeBuchung(zuBuchung(buchung)).brutto)}
              </option>
            ))}
          </SelectField>
        )}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          {kandidaten.length > 0 ? (
            <Button type="submit" variant="primary" disabled={link.isPending}>
              {link.isPending ? 'Wird zugeordnet …' : 'Zuordnen'}
            </Button>
          ) : null}
        </DialogActions>
      </form>
    </Dialog>
  )
}
