import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useId, useState } from 'react'
import { errorText } from '../api/queries.ts'
import { gutschriftenQuery, useGutschriftZuordnen, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { Button } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { faelleAnzahl, summeProvision } from './texte.ts'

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
  const name = useId()
  const auswahl = kandidaten.data?.find((kandidat) => kandidat.buchungId === gewaehlt)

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
        <Amount value={summeProvision(faelle)} />.
      </p>

      <div className="mt-5">
        {kandidaten.isPending ? (
          <Loading>Die Gutschriften des Auftraggebers werden gesucht …</Loading>
        ) : kandidaten.isError ? (
          <Notice kind="error">{errorText(kandidaten.error)}</Notice>
        ) : kandidaten.data.length === 0 ? (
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
          <fieldset className="grid gap-2">
            <legend className="mb-2 text-[0.9375rem] font-semibold">Gutschrift</legend>
            {kandidaten.data.map((kandidat) => (
              <label
                key={kandidat.buchungId}
                className={cx(
                  'grid cursor-pointer grid-cols-[auto_minmax(0,1fr)_auto] items-start gap-3 rounded-control border px-3.5 py-3',
                  gewaehlt === kandidat.buchungId ? 'border-accent bg-accent-soft' : 'border-line hover:bg-sunken',
                )}
              >
                <input
                  type="radio"
                  name={name}
                  value={kandidat.buchungId}
                  checked={gewaehlt === kandidat.buchungId}
                  onChange={() => setGewaehlt(kandidat.buchungId)}
                  className="mt-1 size-4 accent-accent"
                />
                <span className="grid min-w-0 gap-0.5">
                  <span className="font-semibold [overflow-wrap:anywhere]">
                    {kandidat.belegnummer} vom {formatDate(kandidat.belegdatum)}
                  </span>
                  <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
                    {kandidat.text ?? 'Einnahme'} · {kandidat.zahlungsdatum ? `bezahlt am ${formatDate(kandidat.zahlungsdatum)}` : 'noch nicht bezahlt'}
                    {kandidat.faelle > 0 ? ` · rechnet schon ${faelleAnzahl(kandidat.faelle)} ab` : ''}
                  </span>
                </span>
                <Amount value={kandidat.brutto} />
              </label>
            ))}
          </fieldset>
        )}
      </div>

      {auswahl ? (
        <p className="mt-4 text-sm text-ink-muted">
          Die Fälle gelten dann als abgerechnet
          {auswahl.zahlungsdatum ? ' und bezahlt' : ', bezahlt, sobald die Gutschrift als bezahlt gebucht ist'}. Gutschrift {formatEuro(auswahl.brutto)},
          Provision laut Fällen {formatEuro(summeProvision(faelle))}. Lösen geht jederzeit am Fall.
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
        <Button variant="primary" onClick={bestaetigen} disabled={zuordnen.isPending || (kandidaten.data?.length ?? 0) === 0}>
          {zuordnen.isPending ? 'Wird zugeordnet …' : 'Gutschrift zuordnen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
