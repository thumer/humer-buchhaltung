import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { rechnungenKeys } from '../api/rechnungen.ts'
import { createRecord, stammdatenKey, updateRecord, type StoredRecord } from '../api/stammdaten.ts'
import { istAbrechenbar, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { RecordForm } from '../stammdaten/RecordForm.tsx'
import { geschaeftspartner } from '../stammdaten/resources.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState } from '../ui/Feedback.tsx'
import { CheckField } from '../ui/Field.tsx'
import { formatDate, formatEuro, formatNumber } from '../ui/format.ts'

/** A new customer starts as a customer. */
const kundenFelder = geschaeftspartner.fields.map((feld) => (feld.name === 'isCustomer' ? { ...feld, initial: true } : feld))

/**
 * The customer of the invoice as a Geschäftspartner: a new one, or the chosen one to complete its
 * address. The same form as in the Stammdaten; the invoice shows the change at once.
 */
export function KundeDialog({
  mandantId,
  partner,
  onClose,
  onGespeichert,
}: {
  mandantId: string
  /** null for a new customer. */
  partner: StoredRecord | null
  onClose: () => void
  onGespeichert: (partner: StoredRecord) => void
}) {
  const queryClient = useQueryClient()
  return (
    <Dialog
      wide
      title={partner ? `${geschaeftspartner.label(partner.data)} ändern` : 'Neuer Kunde'}
      description="Name und Anschrift stehen so auf der Rechnung. Die Angaben gelten für alle Rechnungen und Buchungen dieses Geschäftspartners."
      onClose={onClose}
    >
      <RecordForm
        mandantId={mandantId}
        fields={kundenFelder}
        data={partner?.data ?? null}
        submitLabel={partner ? 'Speichern' : 'Anlegen'}
        onCancel={onClose}
        onSubmit={async (data) => {
          const gespeichert = partner
            ? await updateRecord(mandantId, 'geschaeftspartner', partner.id, data)
            : await createRecord(mandantId, 'geschaeftspartner', data)
          await Promise.all([
            queryClient.invalidateQueries({
              queryKey: stammdatenKey(mandantId, 'geschaeftspartner'),
            }),
            // The address on the drafts and in the preview comes from the partner.
            queryClient.invalidateQueries({
              queryKey: rechnungenKeys.all(mandantId),
            }),
          ])
          onGespeichert(gespeichert)
        }}
      />
    </Dialog>
  )
}

/**
 * Choosing open cases for commission lines: those with an order and a commission that nothing
 * settles yet, of the chosen customer (or all, while none is chosen). Lists show project and order,
 * never the end customer.
 */
export function FallWahlDialog({
  faelle,
  kundeId,
  kundeName,
  schonDa,
  onClose,
  onUebernehmen,
}: {
  faelle: readonly VermittlungsfallView[]
  kundeId: string
  kundeName: string | undefined
  /** Cases already on the invoice. */
  schonDa: ReadonlySet<string>
  onClose: () => void
  onUebernehmen: (faelle: VermittlungsfallView[]) => void
}) {
  const offen = faelle.filter((fall) => istAbrechenbar(fall) && !schonDa.has(fall.id))
  const passend = kundeId ? offen.filter((fall) => fall.auftraggeberId === kundeId) : offen
  const andere = kundeId ? offen.length - passend.length : 0
  const [gewaehlt, setGewaehlt] = useState<ReadonlySet<string>>(new Set())

  function umschalten(id: string) {
    setGewaehlt((vorher) => {
      const neu = new Set(vorher)
      if (neu.has(id)) neu.delete(id)
      else neu.add(id)
      return neu
    })
  }

  return (
    <Dialog
      wide
      title="Position aus Vermittlungsfall"
      description={
        kundeId
          ? `Fälle mit erteiltem Auftrag bei ${kundeName ?? 'diesem Kunden'}, die noch nicht abgerechnet sind. Je Fall eine Position; die Provision kommt aus dem Fall.`
          : 'Fälle mit erteiltem Auftrag, die noch nicht abgerechnet sind. Je Fall eine Position; der Auftraggeber wird Kunde der Rechnung.'
      }
      onClose={onClose}
    >
      {passend.length === 0 ? (
        <EmptyState title="Kein offener Fall">
          {andere > 0
            ? `Für diesen Kunden ist kein Fall offen; ${andere === 1 ? 'ein Fall gehört' : `${andere} Fälle gehören`} zu einem anderen Auftraggeber.`
            : 'Ein Fall kommt hierher, sobald sein Auftrag erteilt und die Provision bekannt ist (Seite „Vermittlungsfälle“).'}
        </EmptyState>
      ) : (
        <fieldset className="grid gap-4">
          <legend className="sr-only">Fälle wählen</legend>
          {passend.map((fall) => (
            <CheckField
              key={fall.id}
              checked={gewaehlt.has(fall.id)}
              onChange={() => umschalten(fall.id)}
              label={
                <span className="font-semibold">
                  {fall.bezeichnung}
                  {fall.auftragsnummer ? `, Auftrag ${fall.auftragsnummer}` : ''}
                </span>
              }
              hint={[
                // The equation only for the calculated commission; one set by hand is not order sum × rate.
                fall.auftragssumme !== null && fall.provisionssatzProzent !== null && !fall.provisionUeberschrieben
                  ? `${formatEuro(fall.auftragssumme)} × ${formatNumber(fall.provisionssatzProzent)} % = ${formatEuro(fall.provision ?? 0)}`
                  : `Provision ${formatEuro(fall.provision ?? 0)}${fall.provisionUeberschrieben ? ' (von Hand festgesetzt)' : ''}`,
                fall.auftragsdatum ? `Auftrag vom ${formatDate(fall.auftragsdatum)}` : null,
                !kundeId && fall.auftraggeberName ? fall.auftraggeberName : null,
                fall.entwuerfe.length > 0 ? 'steht schon in einem anderen Entwurf' : null,
              ]
                .filter(Boolean)
                .join(' · ')}
            />
          ))}
        </fieldset>
      )}
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" disabled={gewaehlt.size === 0} onClick={() => onUebernehmen(passend.filter((fall) => gewaehlt.has(fall.id)))}>
          {gewaehlt.size > 1 ? `${gewaehlt.size} Positionen übernehmen` : 'Position übernehmen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
