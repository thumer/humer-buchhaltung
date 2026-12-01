import { useNavigate } from '@tanstack/react-router'
import type { ReactNode } from 'react'
import type { AnlageBetrag, EaPosten } from '../api/einnahmenAusgaben.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Badge, EmptyState } from '../ui/Feedback.tsx'
import { formatAmount, formatDate, formatPercent } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'
import { hinweisText, postenAnzahl } from './texte.ts'

/**
 * The items behind a sum of the Einnahmen-Ausgaben-Rechnung, with the sum the server calculated,
 * which is the sum that was clicked. Choosing an item opens its Buchung, or for depreciation its
 * Wirtschaftsgut in the asset register. With `vorzeichen` Ausgaben are shown with a minus, for
 * a sum of Einnahmen and Ausgaben together such as the result of one plant.
 */
export function PostenDialog({
  title,
  description,
  posten,
  summe,
  jahr,
  vorzeichen,
  nachAnlage,
  onClose,
}: {
  title: string
  description?: ReactNode
  posten: readonly EaPosten[]
  /** The sum as the server calculated it; left out for a list that is no sum, such as what is not paid yet. */
  summe?: number
  jahr: number
  vorzeichen?: boolean
  /** The sum split by plant, shown above the items when there is more than one part. */
  nachAnlage?: readonly AnlageBetrag[]
  onClose: () => void
}) {
  const mandantId = useMandantId()
  const navigate = useNavigate()

  function oeffnen(entry: EaPosten) {
    if (entry.buchungId) {
      void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: entry.buchungId } })
    } else if (entry.wirtschaftsgutId) {
      void navigate({ to: '/m/$mandantId/anlagen', params: { mandantId }, search: { wirtschaftsgut: entry.wirtschaftsgutId } })
    }
  }

  const betrag = (entry: EaPosten) => (vorzeichen && entry.seite === 'Ausgabe' ? -entry.betrag : entry.betrag)
  // Where all items belong to the same plant, naming it on every line says nothing.
  const mitAnlage = new Set(posten.map((entry) => entry.technischeAnlageId)).size > 1

  return (
    <Dialog title={title} description={description} onClose={onClose} size="xl">
      {nachAnlage && nachAnlage.length > 1 ? (
        <dl className="mb-4 grid gap-x-6 gap-y-1 text-[0.9375rem] sm:grid-cols-[auto_auto] sm:justify-start">
          {nachAnlage.map((anteil) => (
            <div key={anteil.technischeAnlageId ?? 'ohne'} className="contents">
              <dt className="text-ink-muted">{anteil.anlage ?? 'Ohne Anlage'}</dt>
              <dd className="max-sm:mb-1.5 sm:text-right">
                <Amount value={anteil.betrag} />
              </dd>
            </div>
          ))}
        </dl>
      ) : null}

      {posten.length === 0 ? (
        <EmptyState title="Keine Posten">In dieser Summe ist nichts enthalten.</EmptyState>
      ) : (
        <DataTable
          caption={title}
          dense
          rows={[...posten]}
          rowKey={(entry) => `${entry.quelle}/${entry.buchungId ?? entry.wirtschaftsgutId}/${entry.nr ?? ''}`}
          onOpen={oeffnen}
          columns={[
            {
              key: 'datum',
              header: 'Bezahlt',
              hideOnPhone: true,
              cell: (entry) => (entry.datum ? <span className="tabular-nums">{formatDate(entry.datum)}</span> : <span className="text-ink-muted">–</span>),
            },
            {
              key: 'posten',
              header: 'Posten',
              cell: (entry) => <PostenText posten={entry} jahr={jahr} mitAnlage={mitAnlage} />,
              footer: summe === undefined ? undefined : `Summe aus ${postenAnzahl(posten.length)}`,
            },
            {
              key: 'betrag',
              header: 'Betrag',
              align: 'right',
              cell: (entry) => <Amount value={betrag(entry)} />,
              footer: summe === undefined ? undefined : <Amount value={summe} />,
            },
          ]}
        />
      )}
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}

/** What an item is, in two lines, with what to look at below. */
export function PostenText({ posten, jahr, mitAnlage = true }: { posten: EaPosten; jahr: number; mitAnlage?: boolean }) {
  const wirtschaftsgut = posten.quelle !== 'Buchung'
  const titel = wirtschaftsgut ? posten.text : (posten.partner ?? posten.text)
  const teile = wirtschaftsgut
    ? [posten.quelle === 'Abschreibung' ? `Abschreibung ${jahr}` : 'Restbuchwert beim Abgang', mitAnlage ? posten.anlage : null]
    : [posten.partner ? posten.text : null, posten.belegnummer, mitAnlage ? posten.anlage : null]

  return (
    <span className="grid justify-items-start gap-0.5">
      <span className="[overflow-wrap:anywhere]">{titel}</span>
      <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
        {/* On a phone the date column is left out, so the day of payment goes here. */}
        {posten.datum ? <span className="sm:hidden">bezahlt {formatDate(posten.datum)} · </span> : null}
        {teile.filter(Boolean).join(' · ')}
      </span>
      {posten.privatanteilProzent ? (
        <span className="text-sm text-ink-muted">
          {formatAmount(posten.netto)} € netto, davon {formatPercent(posten.privatanteilProzent)} privat
        </span>
      ) : null}
      {posten.storno ? <Badge>Storno</Badge> : null}
      {posten.hinweise.map((hinweis) => (
        <span key={hinweis} className="text-sm text-warning">
          {hinweisText(hinweis, posten, jahr)}
        </span>
      ))}
    </span>
  )
}
