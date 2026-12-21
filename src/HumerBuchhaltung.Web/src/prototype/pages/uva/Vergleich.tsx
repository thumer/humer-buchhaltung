import { useNavigate } from '@tanstack/react-router'
import type { UvaBuchungAbweichung, UvaErgebnis, UvaVergleichErgebnis, UvaVergleichKennzahl } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { cx } from '../../../ui/cx.ts'
import { Badge } from '../../../ui/Feedback.tsx'
import { Stat } from '../../../ui/Figures.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable } from '../../../ui/Table.tsx'
import { useMediaQuery } from '../../../ui/useMediaQuery.ts'
import { abweichungsgrundText, unterschiedText } from './uva.ts'

// Reported against the books: what was reported stays as it was, the books may have changed since. A difference is no
// error; every figure here is the server's, the page only lays them side by side.

/** „Guthaben“, „Zahllast“ or „nichts zu zahlen“: the kind of a result in one word. */
function art(ergebnis: UvaErgebnis): string {
  return ergebnis.betrag === 0 ? 'nichts zu zahlen' : ergebnis.art
}

/**
 * Kennzahl 095 as three figures side by side: as reported, by the books, and the difference with the way it goes in
 * words. On a phone they stand one below the other.
 */
export function VergleichZahlen({
  ergebnis,
  onOpenGemeldet,
  onOpenLautBuechern,
  size = 'md',
  className,
}: {
  ergebnis: UvaVergleichErgebnis
  onOpenGemeldet?: () => void
  onOpenLautBuechern?: () => void
  size?: 'sm' | 'md'
  className?: string
}) {
  // On a phone the three stand one below the other; small, each takes one line, and the page stays short.
  const breit = useMediaQuery('(min-width: 40rem)')
  if (!breit) size = 'sm'
  return (
    // Each figure keeps its own height, so that labels and figures line up at the top.
    <div className={cx('grid items-start gap-3 sm:grid-cols-3', className)}>
      <Stat
        size={size}
        label="Gemeldet"
        amount={ergebnis.gemeldetView.betrag}
        sub={art(ergebnis.gemeldetView)}
        onOpen={onOpenGemeldet}
        openHint="Gemeldete Posten anzeigen"
      />
      <Stat
        size={size}
        label="Laut Büchern"
        amount={ergebnis.lautBuechernView.betrag}
        sub={art(ergebnis.lautBuechernView)}
        onOpen={onOpenLautBuechern}
        openHint="Posten laut Büchern anzeigen"
      />
      <Stat size={size} label="Unterschied" amount={ergebnis.differenz} sub={unterschiedText(ergebnis.differenz)} />
    </div>
  )
}

/** Whether a Kennzahl differs from the report, in its amount or in the tax beside it. */
export function hatUnterschied(kennzahl: UvaVergleichKennzahl): boolean {
  return kennzahl.differenz !== 0 || (kennzahl.steuerDifferenz ?? 0) !== 0
}

/** Whether a Kennzahl has anything in it, reported or by the books; 095 always counts. */
function hatWerte(kennzahl: UvaVergleichKennzahl): boolean {
  return (
    kennzahl.nummer === '095' ||
    kennzahl.gemeldet !== 0 ||
    kennzahl.lautBuechern !== 0 ||
    (kennzahl.gemeldetSteuer ?? 0) !== 0 ||
    (kennzahl.lautBuechernSteuer ?? 0) !== 0
  )
}

/** An amount and, where the form has the tax column, the tax below it. */
function MitSteuer({ betrag, steuer }: { betrag: number; steuer: number | null }) {
  return (
    <span className="grid justify-items-end">
      <Amount value={betrag} />
      {steuer !== null && steuer !== 0 ? (
        <span className="text-sm text-ink-muted">
          Steuer <Amount value={steuer} />
        </span>
      ) : null}
    </span>
  )
}

function Unterschied({ kennzahl }: { kennzahl: UvaVergleichKennzahl }) {
  if (!hatUnterschied(kennzahl)) {
    return (
      <span className="text-ink-muted">
        <span aria-hidden="true">–</span>
        <span className="sr-only">kein Unterschied</span>
      </span>
    )
  }
  return (
    <span className="grid justify-items-end font-semibold">
      <Amount value={kennzahl.differenz} />
      {kennzahl.steuerDifferenz ? (
        <span className="text-sm">
          Steuer <Amount value={kennzahl.steuerDifferenz} />
        </span>
      ) : null}
    </span>
  )
}

/**
 * Every Kennzahl in the order of the form: as reported, by the books, and the difference. Rows without a difference
 * stay quiet; a row with one is drawn in full and says „Unterschied“. Kennzahlen empty on both sides are left out. On a
 * phone the three values stand one below the other in the last column, so nothing scrolls sideways.
 */
export function VergleichTabelle({
  kennzahlen,
  caption,
  onOpen,
}: {
  kennzahlen: readonly UvaVergleichKennzahl[]
  caption: string
  /** Opens the items of a Kennzahl by the books. */
  onOpen?: (kennzahl: UvaVergleichKennzahl) => void
}) {
  const zeilen = kennzahlen.filter(hatWerte)
  const weggelassen = kennzahlen.length - zeilen.length
  return (
    <>
      <DataTable
        caption={caption}
        dense
        rows={zeilen}
        rowKey={(kennzahl) => kennzahl.nummer}
        onOpen={onOpen}
        rowTone={(kennzahl) => (hatUnterschied(kennzahl) ? undefined : 'quiet')}
        columns={[
          {
            key: 'kennzahl',
            header: 'Kennzahl',
            cell: (kennzahl) => (
              <span className="grid justify-items-start gap-0.5">
                <span className="font-semibold tabular-nums">KZ {kennzahl.nummer}</span>
                <span className="text-sm [overflow-wrap:anywhere]">{kennzahl.label}</span>
                {hatUnterschied(kennzahl) ? <Badge>Unterschied</Badge> : null}
              </span>
            ),
          },
          {
            key: 'gemeldet',
            header: 'Gemeldet',
            align: 'right',
            hideOnPhone: true,
            cell: (kennzahl) => <MitSteuer betrag={kennzahl.gemeldet} steuer={kennzahl.gemeldetSteuer} />,
          },
          {
            key: 'lautBuechern',
            header: 'Laut Büchern',
            align: 'right',
            hideOnPhone: true,
            cell: (kennzahl) => <MitSteuer betrag={kennzahl.lautBuechern} steuer={kennzahl.lautBuechernSteuer} />,
          },
          {
            key: 'unterschied',
            header: 'Unterschied',
            align: 'right',
            cell: (kennzahl) => (
              <span className="grid justify-items-end gap-0.5">
                <Unterschied kennzahl={kennzahl} />
                {/* On a phone the columns of reported and booked figures are left out; their values stand here. */}
                <span className="text-sm text-ink-muted sm:hidden">
                  gemeldet <Amount value={kennzahl.gemeldet} />
                </span>
                <span className="text-sm text-ink-muted sm:hidden">
                  laut Büchern <Amount value={kennzahl.lautBuechern} />
                </span>
              </span>
            ),
          },
        ]}
      />
      {weggelassen > 0 ? <p className="mt-2 text-sm text-ink-muted">Kennzahlen, die gemeldet und laut Büchern leer sind, stehen nicht in der Tabelle.</p> : null}
    </>
  )
}

/**
 * The Buchungen behind a difference, as the server names them: added after the report, changed since, or now in another
 * period. Each row opens its Buchung. A deleted Buchung has no row; it shows only in the figures.
 */
export function UnterschiedBuchungen({ abweichende, caption }: { abweichende: readonly UvaBuchungAbweichung[]; caption: string }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  if (abweichende.length === 0) return null
  return (
    <DataTable
      caption={caption}
      dense
      rows={[...abweichende]}
      rowKey={(entry) => entry.buchungId}
      onOpen={(entry) => void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: entry.buchungId } })}
      columns={[
        { key: 'datum', header: 'Datum', hideOnPhone: true, cell: (entry) => <span className="tabular-nums">{formatDate(entry.datum)}</span> },
        {
          key: 'buchung',
          header: 'Buchung',
          cell: (entry) => (
            <span className="grid">
              <span className="[overflow-wrap:anywhere]">{entry.partnerName || 'Ohne Partner'}</span>
              <span className="text-sm text-ink-muted tabular-nums">
                <span className="sm:hidden">{formatDate(entry.datum)} · </span>
                <span className="whitespace-nowrap">{entry.belegnummer || 'ohne Belegnummer'}</span>
              </span>
            </span>
          ),
        },
        { key: 'grund', header: 'Was sich geändert hat', cell: (entry) => abweichungsgrundText(entry) },
      ]}
    />
  )
}
