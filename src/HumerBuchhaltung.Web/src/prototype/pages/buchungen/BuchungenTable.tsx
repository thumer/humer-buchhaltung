import { ArrowDownLeft, ArrowUpRight, Undo2 } from 'lucide-react'
import type { ReactNode } from 'react'
import { cx } from '../../../ui/cx.ts'
import { Badge } from '../../../ui/Feedback.tsx'
import { formatCount, formatDate } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable, type Column, type TableSort } from '../../../ui/Table.tsx'
import { fehltBeleg } from '../../calc.ts'
import type { BuchungArt } from '../../model.ts'
import { StatusBadge } from '../../components/StatusBadge.tsx'
import { nachBetrag, nachStichtag, type BuchungRow } from './list.ts'

export type SumKey = 'netto' | 'ust' | 'brutto'

/** At most this many position texts in a row; the Buchung itself shows all of them. */
const maxTexte = 3

/** Income or expense as a shape, next to the sign of the amounts: never by colour alone. */
export function ArtIcon({ art, className }: { art: BuchungArt; className?: string }) {
  const Icon = art === 'Einnahme' ? ArrowDownLeft : ArrowUpRight
  return (
    <span
      className={cx(
        'grid size-6 shrink-0 place-items-center rounded-full',
        art === 'Einnahme' ? 'bg-accent-soft text-accent' : 'bg-sunken text-ink-muted',
        className,
      )}
    >
      <Icon aria-hidden="true" className="size-3.5" strokeWidth={2.5} />
      <span className="sr-only">{art}:</span>
    </span>
  )
}

/** A sum in the foot of the table; it opens the positions it is made of. */
function SumButton({ value, label, onOpen }: { value: number; label: string; onOpen: () => void }) {
  return (
    <button
      type="button"
      onClick={onOpen}
      className="-mx-1.5 rounded px-1.5 py-0.5 font-semibold underline decoration-line-strong decoration-dotted underline-offset-4 hover:bg-sunken hover:decoration-ink"
    >
      <Amount value={value} />
      <span className="sr-only">, {label}: Einzelposten anzeigen</span>
    </button>
  )
}

function Texte({ row }: { row: BuchungRow }) {
  const texte = row.positionen.map((position) => position.bezeichnung)
  const rest = texte.length - maxTexte
  return (
    <span className="grid [overflow-wrap:break-word]">
      {texte.slice(0, maxTexte).map((text, index) => (
        <span key={index}>{text}</span>
      ))}
      {rest > 0 ? <span className="text-ink-muted">und {rest} weitere</span> : null}
    </span>
  )
}

/** The second line: partner, Kategorie and how many positions the amounts add up. */
function Details({ row }: { row: BuchungRow }) {
  const { buchung } = row
  const anzahl =
    row.positionen.length < buchung.positionen.length
      ? `${row.positionen.length} von ${buchung.positionen.length} Positionen (Kategorie-Filter)`
      : buchung.positionen.length > 1
        ? `${buchung.positionen.length} Positionen`
        : undefined
  return (
    <span className="text-sm text-ink-muted [overflow-wrap:break-word]">
      {[row.partnerName, row.kategorien.join(', ')].filter(Boolean).join(' · ')}
      {anzahl ? (
        <>
          {' · '}
          <span className="whitespace-nowrap">{anzahl}</span>
        </>
      ) : null}
    </span>
  )
}

/** Storno and original point at each other, so that the pair is recognisable in any order. */
function StornoHinweis({ row }: { row: BuchungRow }) {
  const { original, storniertDurch } = row.buchung
  const text = original ? `Storno zu ${original.belegnummer} vom ${formatDate(original.datum)}` : storniertDurch ? `Storniert am ${formatDate(storniertDurch.datum)}` : null
  if (!text) return null
  return (
    <span className="flex items-start gap-1.5 text-sm font-medium">
      <Undo2 aria-hidden="true" className="mt-0.5 size-3.5 shrink-0" />
      <span>{text}</span>
    </span>
  )
}

/** Breaks only between words, never inside „RE-2026-0231“, so that a number reads as one. */
function Belegnummer({ value }: { value: string }) {
  return (
    <span className="text-sm text-ink-muted">
      {value.split(' ').map((word, index) => (
        <span key={index}>
          {index > 0 ? ' ' : null}
          <span className="whitespace-nowrap">{word}</span>
        </span>
      ))}
    </span>
  )
}

function KeinBeleg() {
  return <Badge tone="warning">Kein Beleg</Badge>
}

/**
 * The day that decides the quarter. Not yet paid, the Buchung belongs to no period yet: the
 * Belegdatum stands in and says so, in words as well as by its mark.
 */
function Tag({ row, ohneUva }: { row: BuchungRow; ohneUva?: boolean }) {
  const offen = ohneUva ? 'Noch nicht bezahlt: Belegdatum; es zählt erst der Tag der Zahlung' : 'Noch nicht bezahlt: Belegdatum, das Quartal steht noch nicht fest'
  const { stichtag, stichtagVorlaeufig, nachgeholtIn, nachgeholtAus } = row.buchung
  return (
    <span className="whitespace-nowrap tabular-nums">
      {formatDate(stichtag)}
      {nachgeholtIn ? (
        <span className="block text-sm whitespace-normal text-ink-muted">
          nachgeholt aus {nachgeholtAus} – zählt im {nachgeholtIn}
        </span>
      ) : null}
      {stichtagVorlaeufig ? (
        <>
          <span aria-hidden="true" title={offen}>
            {' '}
            (offen)
          </span>
          <span className="sr-only">, {offen.charAt(0).toLowerCase() + offen.slice(1)}</span>
        </>
      ) : null}
    </span>
  )
}

/**
 * The Buchungsliste: one row per Buchung, as in the familiar list per quarter, with the sums of
 * exactly the rows shown in the foot. Expenses carry a minus, so the sums are income minus
 * expenses. On a phone date, Beleg-Nr. and the missing Beleg move into the text column.
 */
export function BuchungenTable({
  rows,
  ohneUva,
  sums,
  sort,
  onSortChange,
  markiert,
  onOpen,
  onOpenSum,
  empty,
}: {
  rows: BuchungRow[]
  /** A Mandant without UVA: the date says what counts, not which quarter. */
  ohneUva?: boolean
  sums: Record<SumKey, number>
  sort: TableSort
  onSortChange: (sort: TableSort) => void
  /** The Buchung just saved: marked, scrolled into view and focused. */
  markiert?: string
  onOpen: (row: BuchungRow) => void
  onOpenSum: (key: SumKey) => void
  empty: ReactNode
}) {
  const hasRows = rows.length > 0
  const sumFooter = (key: SumKey, label: string) => (hasRows ? <SumButton value={sums[key]} label={label} onOpen={() => onOpenSum(key)} /> : undefined)

  const columns: Column<BuchungRow>[] = [
    {
      // Date above Beleg-Nr. in one column: the list is only as wide as the page, and the text needs the room.
      key: 'datum',
      header: (
        <span className="grid justify-items-start">
          <span>Datum</span>
          <span>Beleg-Nr.</span>
        </span>
      ),
      sortLabel: 'Datum',
      compare: nachStichtag,
      cell: (row) => (
        <span className="grid gap-0.5">
          <Tag row={row} ohneUva={ohneUva} />
          <Belegnummer value={row.buchung.belegnummer} />
        </span>
      ),
      hideOnPhone: true,
    },
    {
      key: 'text',
      header: 'Text · Partner',
      cell: (row) => (
        <span className="flex items-start gap-2.5">
          <ArtIcon art={row.buchung.art} className="mt-px" />
          <span className="grid min-w-0 gap-0.5">
            <Texte row={row} />
            <Details row={row} />
            <StornoHinweis row={row} />
            {/* Date, Beleg-Nr. and the missing Beleg have no column of their own on a phone. */}
            <span className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm text-ink-muted tabular-nums sm:hidden">
              <span>
                <Tag row={row} ohneUva={ohneUva} /> · <Belegnummer value={row.buchung.belegnummer} />
              </span>
              {fehltBeleg(row.buchung) ? <KeinBeleg /> : null}
            </span>
          </span>
        </span>
      ),
      footer: hasRows ? `Summe aus ${formatCount(rows.length, 'Buchung', 'Buchungen')}` : undefined,
    },
    {
      key: 'netto',
      header: 'Netto',
      compare: nachBetrag('netto'),
      firstDescending: true,
      align: 'right',
      cell: (row) => <Amount value={row.betraege.netto} />,
      footer: sumFooter('netto', 'Summe netto'),
    },
    {
      key: 'ust',
      header: 'USt',
      sortLabel: 'Umsatzsteuer',
      compare: nachBetrag('ust'),
      firstDescending: true,
      align: 'right',
      cell: (row) => <Amount value={row.betraege.ust} />,
      footer: sumFooter('ust', 'Summe Umsatzsteuer'),
      hideOnPhone: true,
    },
    {
      key: 'brutto',
      header: 'Brutto',
      compare: nachBetrag('brutto'),
      firstDescending: true,
      align: 'right',
      cell: (row) => <Amount value={row.betraege.brutto} />,
      footer: sumFooter('brutto', 'Summe brutto'),
      hideOnPhone: true,
    },
    {
      key: 'stand',
      header: 'Stand',
      cell: (row) => (
        <span className="grid justify-items-start gap-1">
          <StatusBadge status={row.buchung.status} />
          {fehltBeleg(row.buchung) ? <KeinBeleg /> : null}
        </span>
      ),
      hideOnPhone: true,
    },
  ]

  return (
    <DataTable
      caption="Buchungen: Datum und Beleg-Nr., Text und Partner, Netto, Umsatzsteuer, Brutto und Stand; Ausgaben mit Minus"
      dense
      columns={columns}
      rows={rows}
      rowKey={(row) => row.buchung.id}
      sort={sort}
      onSortChange={onSortChange}
      current={markiert}
      revealCurrent
      onOpen={onOpen}
      empty={empty}
    />
  )
}
