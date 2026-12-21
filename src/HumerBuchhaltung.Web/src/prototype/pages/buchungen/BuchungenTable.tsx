import { Link } from '@tanstack/react-router'
import { ArrowDownLeft, ArrowUpRight, GitCompareArrows, Landmark, Undo2 } from 'lucide-react'
import { createContext, useContext, useState, type ReactNode } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { cx } from '../../../ui/cx.ts'
import { Badge } from '../../../ui/Feedback.tsx'
import { formatCount, formatDate } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable, type Column, type TableSort } from '../../../ui/Table.tsx'
import { fehltBeleg } from '../../calc.ts'
import type { BuchungArt } from '../../model.ts'
import { StatusBadge } from '../../components/StatusBadge.tsx'
import { fehltBankzeile, istUnbezahlt, nachBetrag, nachStichtag, privatanteilText, zaehltWoanders, type BuchungRow, type DoppeltHinweis } from './list.ts'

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

/** The second line: partner, Kategorie, how many positions the amounts add up and the Privatanteil. */
function Details({ row }: { row: BuchungRow }) {
  const { buchung } = row
  const anzahl =
    row.positionen.length < buchung.positionen.length
      ? `${row.positionen.length} von ${buchung.positionen.length} Positionen (Kategorie-Filter)`
      : buchung.positionen.length > 1
        ? `${buchung.positionen.length} Positionen`
        : undefined
  const privat = privatanteilText(row.positionen)
  return (
    <span className="text-sm text-ink-muted [overflow-wrap:break-word]">
      {[row.partnerName, row.kategorien.join(', ')].filter(Boolean).join(' · ')}
      {[anzahl, privat].map((text) =>
        text ? (
          <span key={text}>
            {' · '}
            <span className="whitespace-nowrap">{text}</span>
          </span>
        ) : null,
      )}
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

/** The sections of the opened Buchung a mark leads to. */
type Abschnitt = 'belege' | 'zahlung'

// A mark that can be activated: the badge stays as it is; hover and focus show that it leads somewhere.
const markLook = 'inline-flex rounded-full no-underline hover:[&>span]:underline hover:[&>span]:underline-offset-2'

/**
 * The row the keyboard is in. Tab reaches the marks of that row only, so that leaving the list
 * does not take a stop at every mark of every row; the arrow keys move between rows as before.
 */
const ActiveRow = createContext<string | undefined>(undefined)

function useMarkTabIndex(row: BuchungRow): 0 | -1 {
  return useContext(ActiveRow) === row.buchung.id ? 0 : -1
}

/**
 * A mark that leads to the part of the Buchung it is about. A link inside the row: Tab reaches
 * it, Enter and a click follow it instead of opening the row. `hint` follows the visible words for
 * screen readers and shows as a tooltip.
 */
function MarkLink({
  row,
  abschnitt,
  hint,
  iconOnly,
  className,
  children,
}: {
  row: BuchungRow
  abschnitt: Abschnitt
  hint: string
  /** Without visible words the hint is the whole name of the link. */
  iconOnly?: boolean
  className?: string
  children: ReactNode
}) {
  const mandantId = useMandantId()
  const tabIndex = useMarkTabIndex(row)
  return (
    <Link
      to="/m/$mandantId/buchungen/$buchungId"
      params={{ mandantId, buchungId: row.buchung.id }}
      hash={abschnitt}
      title={hint}
      tabIndex={tabIndex}
      className={cx(markLook, className)}
    >
      {children}
      <span className="sr-only">{iconOnly ? hint : `: ${hint}`}</span>
    </Link>
  )
}

/** How the payment stands: unpaid, paid through the bank (with its lines), or by bank without a line. */
function ZahlungMark({ row, ohneUva }: { row: BuchungRow; ohneUva?: boolean }) {
  if (istUnbezahlt(row)) {
    // The server's sentence says when it will count; the words of before only where it has none.
    const satz = row.buchung.zaehlt?.satz
    const hint = satz
      ? `${satz} Zahlung eintragen`
      : !row.buchung.stichtagVorlaeufig
      ? 'Noch nicht bezahlt. Zahlung eintragen'
      : ohneUva
        ? 'Noch nicht bezahlt; das Datum ist das Belegdatum, gezählt wird erst mit der Zahlung. Zahlung eintragen'
        : 'Noch nicht bezahlt; das Datum ist das Belegdatum, das Quartal steht erst mit der Zahlung fest. Zahlung eintragen'
    return (
      <MarkLink row={row} abschnitt="zahlung" hint={hint}>
        <Badge tone="warning">unbezahlt</Badge>
      </MarkLink>
    )
  }
  const { bankzeilen } = row
  const [erste] = bankzeilen
  if (erste) {
    // An icon only: the case that needs nothing. Its words are there for screen readers and as a tooltip.
    const hint = bankzeilen.length === 1 ? `Bezahlt über die Bank, Bankzeile vom ${formatDate(erste.buchungsdatum)}` : `Bezahlt über die Bank, ${bankzeilen.length} Bankzeilen`
    return (
      <MarkLink row={row} abschnitt="zahlung" hint={hint} iconOnly className="min-h-6 items-center gap-0.5 rounded px-1 text-sm text-ink-muted tabular-nums hover:bg-sunken hover:text-ink">
        <Landmark aria-hidden="true" className="size-4 shrink-0" />
        {bankzeilen.length > 1 ? <span aria-hidden="true">{bankzeilen.length}</span> : null}
      </MarkLink>
    )
  }
  if (fehltBankzeile(row)) {
    return (
      <MarkLink row={row} abschnitt="zahlung" hint={`Laut Eingabe am ${formatDate(row.buchung.zahlungsdatum ?? '')} über die Bank bezahlt, aber keine Bankzeile zugeordnet`}>
        <Badge>ohne Bankzeile</Badge>
      </MarkLink>
    )
  }
  return null
}

function KeinBeleg({ row }: { row: BuchungRow }) {
  return (
    <MarkLink row={row} abschnitt="belege" hint="Zu dieser Buchung ist noch kein Beleg abgelegt. Beleg nachreichen">
      <Badge tone="warning">Kein Beleg</Badge>
    </MarkLink>
  )
}

/**
 * The server takes the row and another one for the same business case booked twice: names the other one and leads to
 * the pair on the page „Mögliche Doppelte“, where a person compares and decides.
 */
function DoppeltMark({ row, hinweis }: { row: BuchungRow; hinweis: DoppeltHinweis }) {
  const mandantId = useMandantId()
  const tabIndex = useMarkTabIndex(row)
  const { andere } = hinweis
  const sicher = hinweis.staerke === 'Sicher' ? 'Sicher' : 'Wahrscheinlich'
  const hint = `${sicher} derselbe Geschäftsfall wie ${andere.belegnummer ? `${andere.belegnummer} ` : ''}vom ${formatDate(andere.belegdatum)}. Unter „Mögliche Doppelte“ vergleichen`
  return (
    <Link to="/m/$mandantId/buchungen/doppelte" params={{ mandantId }} search={{ paar: hinweis.paar }} title={hint} tabIndex={tabIndex} className={markLook}>
      <Badge tone="warning">Möglicherweise doppelt</Badge>
      <span className="sr-only">: {hint}</span>
    </Link>
  )
}

/**
 * Where the row stands against the UVA and the closing of its year, as the server says it: „Gemeldet“ is information, not a
 * lock; a mark says when the books differ from the report (changed since, or added after it). A closed year is the one lock.
 */
function StandMarks({ row, ohneUva }: { row: BuchungRow; ohneUva?: boolean }) {
  const { status, abgeschlossenIn, uva } = row.buchung
  const abweichung = !ohneUva && uva?.weichtAb ? (status === 'Gemeldet' ? 'seit Meldung geändert' : 'nach Meldung dazugekommen') : null
  return (
    <>
      {/* A confirmed Buchung that is not reported is the normal case and gets no mark. */}
      {status === 'Geprueft' ? null : <StatusBadge status={status} />}
      {abgeschlossenIn !== undefined && status !== 'Festgeschrieben' ? <Badge>Jahr {abgeschlossenIn} abgeschlossen</Badge> : null}
      {abweichung ? (
        <span className="inline-flex items-center gap-1 text-sm font-medium text-ink" title="Die UVA zeigt den Unterschied zur Meldung.">
          <GitCompareArrows aria-hidden="true" className="size-3.5 shrink-0" />
          {abweichung}
        </span>
      ) : null}
    </>
  )
}

/** Everything a row says beyond its amounts; only what needs attention or explains something. */
function Marks({ row, ohneUva, doppelt }: { row: BuchungRow; ohneUva?: boolean; doppelt: DoppeltHinweis | undefined }) {
  return (
    <>
      <StandMarks row={row} ohneUva={ohneUva} />
      <ZahlungMark row={row} ohneUva={ohneUva} />
      {fehltBeleg(row.buchung) ? <KeinBeleg row={row} /> : null}
      {doppelt ? <DoppeltMark row={row} hinweis={doppelt} /> : null}
    </>
  )
}

/**
 * The day that decides the period; while unpaid the Belegdatum, which the mark „unbezahlt“ says. An Ausgabe caught up under
 * the earlier rule names the period it counts in (only older data; new Buchungen count in the period of their dates). A
 * Belegdatum in another period than the one the Buchung counts in is named with where it counts, as the server says it.
 */
function Tag({ row, mitZusatz = true }: { row: BuchungRow; mitZusatz?: boolean }) {
  return (
    <span className="whitespace-nowrap tabular-nums">
      {formatDate(row.buchung.stichtag)}
      {mitZusatz ? <TagZusatz row={row} /> : null}
    </span>
  )
}

/** What the day alone does not say: where a caught-up Ausgabe or a Buchung with its Belegdatum elsewhere counts. */
function TagZusatz({ row }: { row: BuchungRow }) {
  const { belegdatum, nachgeholtIn, nachgeholtAus } = row.buchung
  const woanders = nachgeholtIn ? undefined : zaehltWoanders(row.buchung)
  if (nachgeholtIn) {
    return (
      <span className="block text-sm whitespace-normal text-ink-muted">
        nachgeholt aus {nachgeholtAus} – zählt im {nachgeholtIn}
      </span>
    )
  }
  return woanders ? (
    <span className="block text-sm whitespace-normal text-ink-muted tabular-nums" title={row.buchung.zaehlt?.satz ?? undefined}>
      Beleg vom {formatDate(belegdatum)} – {woanders}
    </span>
  ) : null
}

/** Where the Buchung came from, quietly: „von Hand“, „aus Beleg“, „aus Bankzeile“. */
function Herkunft({ row }: { row: BuchungRow }) {
  return row.herkunft ? (
    <span className="text-sm whitespace-nowrap text-ink-muted">
      <span className="sr-only">Herkunft: </span>
      {row.herkunft}
    </span>
  ) : null
}

/**
 * The Buchungsliste: one row per Buchung, as in the familiar list per quarter, with the sums of
 * exactly the rows shown in the foot. Expenses carry a minus, so the sums are income minus
 * expenses. On a phone date, Beleg-Nr., origin and the marks move into the text column.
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
  doppelte,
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
  /** The possible duplicates of the server by Buchung (`doppeltHinweise`); empty while unknown. */
  doppelte: ReadonlyMap<string, DoppeltHinweis>
  empty: ReactNode
}) {
  const [activeRow, setActiveRow] = useState<string>()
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
          <Tag row={row} />
          <Belegnummer value={row.buchung.belegnummer} />
          <Herkunft row={row} />
        </span>
      ),
      hideOnPhone: true,
    },
    {
      key: 'text',
      header: 'Text · Partner',
      cell: (row) => (
        <span className="flex items-start gap-2.5" data-buchung-id={row.buchung.id}>
          <ArtIcon art={row.buchung.art} className="mt-px" />
          <span className="grid min-w-0 gap-0.5">
            <Texte row={row} />
            <Details row={row} />
            <StornoHinweis row={row} />
            {/* Date, Beleg-Nr., origin and the marks have no column of their own on a phone. */}
            <span className="grid gap-1 text-sm text-ink-muted sm:hidden">
              <span className="tabular-nums">
                <Tag row={row} mitZusatz={false} /> · <Belegnummer value={row.buchung.belegnummer} />
                {row.herkunft ? (
                  <>
                    {' · '}
                    <Herkunft row={row} />
                  </>
                ) : null}
              </span>
              <TagZusatz row={row} />
              <span className="flex flex-wrap items-center gap-x-2 gap-y-1 empty:hidden">
                <Marks row={row} ohneUva={ohneUva} doppelt={doppelte.get(row.buchung.id)} />
              </span>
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
          <Marks row={row} ohneUva={ohneUva} doppelt={doppelte.get(row.buchung.id)} />
        </span>
      ),
      hideOnPhone: true,
    },
  ]

  return (
    <ActiveRow.Provider value={activeRow}>
      {/* Follows the focus into a row (or one of its marks) to know whose marks Tab reaches. */}
      <div
        onFocus={(event) => {
          const id = event.target.closest('tr')?.querySelector('[data-buchung-id]')?.getAttribute('data-buchung-id') ?? undefined
          if (id !== undefined && id !== activeRow) setActiveRow(id)
        }}
      >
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
      </div>
    </ActiveRow.Provider>
  )
}
