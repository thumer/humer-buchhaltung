import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { errorText } from '../api/queries.ts'
import { gutschriftenQuery, summeDerAuswahl, useGutschriftZuordnen, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { Button } from '../ui/Button.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { faelleAnzahl } from './texte.ts'

/**
 * Settling cases with the installer's own credit note instead of an invoice (H-08): the credit note is booked as an
 * Einnahme first; here it is chosen among those the server finds eligible for this Auftraggeber and assigned. Taking it
 * off again is done on the case.
 */
export function GutschriftDialog({
  mandantId,
  faelle,
  onDone,
  onClose,
}: {
  mandantId: string
  /** Cases of one Auftraggeber, each with an order and a commission. */
  faelle: readonly VermittlungsfallView[]
  onDone: (zugeordnet: VermittlungsfallView[], belegnummer: string) => void
  onClose: () => void
}) {
  const auftraggeberId = faelle[0]?.auftraggeberId ?? ''
  const kandidaten = useQuery({
    ...gutschriftenQuery(mandantId, auftraggeberId),
    enabled: auftraggeberId !== '',
  })
  const zuordnen = useGutschriftZuordnen(mandantId)
  const [gewaehlt, setGewaehlt] = useState<string | null>(null)
  const [fehler, setFehler] = useState<string | null>(null)
  const auswahl = kandidaten.data?.kandidaten.find((kandidat) => kandidat.buchungId === gewaehlt)

  function bestaetigen() {
    if (!auswahl) {
      setFehler('Bitte die Gutschrift wählen, die diese Provision bezahlt.')
      return
    }
    setFehler(null)
    zuordnen.mutate(
      { buchungId: auswahl.buchungId, fallIds: faelle.map((fall) => fall.id) },
      {
        onSuccess: (zugeordnet) => onDone(zugeordnet, auswahl.belegnummer),
        onError: (error) => setFehler(errorText(error, 'Die Gutschrift konnte nicht zugeordnet werden.')),
      },
    )
  }

  return (
    <Dialog
      title="Mit Gutschrift des Auftraggebers abrechnen"
      description="Der richtige Weg, wenn der Anlagenbauer selbst eine Gutschrift über die Provision schickt, statt auf eine Rechnung zu warten. Dann gibt es keine eigene Rechnung."
      size="lg"
      onClose={onClose}
    >
      <p>
        {faelle.length === 1 ? `Für „${faelle[0]?.bezeichnung}“` : `Für ${faelleAnzahl(faelle.length)}`} von{' '}
        {faelle[0]?.auftraggeberName ?? 'diesem Auftraggeber'}, Provision {faelle.length === 1 ? '' : 'zusammen '}
        <Amount value={summeDerAuswahl(faelle)} />.
      </p>

      <div className="mt-5">
        {kandidaten.isPending ? (
          <Loading>Die Gutschriften des Auftraggebers werden gesucht …</Loading>
        ) : kandidaten.isError ? (
          <Notice kind="error">{errorText(kandidaten.error)}</Notice>
        ) : kandidaten.data.kandidaten.length === 0 ? (
          <EmptyState
            title="Keine passende Gutschrift gebucht"
            action={
              <Link to="/m/$mandantId/buchungen/neu" params={{ mandantId }} search={{ art: 'Einnahme' }}>
                Gutschrift als Einnahme buchen
              </Link>
            }
          >
            Die Gutschrift muss zuerst als Einnahme von {faelle[0]?.auftraggeberName ?? 'diesem Auftraggeber'} gebucht und bestätigt sein, am einfachsten über
            den Eingang oder die Buchungen. Danach erscheint sie hier.
          </EmptyState>
        ) : (
          <>
            <ChoiceCards
              legend="Gutschrift"
              value={gewaehlt ?? ''}
              onChange={setGewaehlt}
              options={kandidaten.data.kandidaten.map((kandidat) => ({
                value: kandidat.buchungId,
                title: `${kandidat.belegnummer} vom ${formatDate(kandidat.belegdatum)} · ${formatEuro(kandidat.brutto)}`,
                description: [
                  kandidat.text ?? 'Einnahme',
                  kandidat.zahlungsdatum ? `bezahlt am ${formatDate(kandidat.zahlungsdatum)}` : 'noch nicht bezahlt',
                  kandidat.faelle > 0 ? `rechnet schon ${faelleAnzahl(kandidat.faelle)} ab` : null,
                ]
                  .filter(Boolean)
                  .join(' · '),
              }))}
            />
            {kandidaten.data.weitere ? (
              <p className="mt-2 text-sm text-ink-muted">Es gibt ältere Gutschriften dieses Auftraggebers; gezeigt sind die neuesten.</p>
            ) : null}
          </>
        )}
      </div>

      {auswahl ? (
        <p className="mt-4 text-sm text-ink-muted">
          Die Fälle gelten dann als abgerechnet
          {auswahl.zahlungsdatum ? ' und bezahlt' : ', bezahlt, sobald die Gutschrift als bezahlt gebucht ist'}. Gutschrift {formatEuro(auswahl.brutto)},
          Provision der gewählten Fälle {formatEuro(summeDerAuswahl(faelle))}. Lösen geht jederzeit am Fall.
        </p>
      ) : null}
      {fehler ? (
        <Notice kind="error" className="mt-4">
          {fehler}
        </Notice>
      ) : null}

      <DialogActions>
        <Button onClick={onClose} disabled={zuordnen.isPending}>
          Abbrechen
        </Button>
        <Button variant="primary" onClick={bestaetigen} disabled={zuordnen.isPending || (kandidaten.data?.kandidaten.length ?? 0) === 0}>
          {zuordnen.isPending ? 'Wird zugeordnet …' : 'Gutschrift zuordnen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
