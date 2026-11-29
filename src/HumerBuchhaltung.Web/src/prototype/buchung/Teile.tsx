import { ChevronRight } from 'lucide-react'
import { useId, type ReactNode } from 'react'
import { cx } from '../../ui/cx.ts'
import { Amount } from '../../ui/Layout.tsx'
import type { Betraege } from '../calc.ts'
import { SicherheitBadge } from '../components/StatusBadge.tsx'
import type { Sicherheit } from '../model.ts'

/**
 * Optional fields that stay out of the way until wanted: a quiet button that opens them, with a
 * line saying what is in there while closed. Closed content is not rendered, so Tab skips it.
 * TODO(shared): a candidate for src/ui (other forms have optional parts too).
 */
export function Aufklapper({
  label,
  zusammenfassung,
  offen,
  onOffenChange,
  children,
}: {
  label: string
  /** While closed: what is set in there, or what applies when nothing is. */
  zusammenfassung?: ReactNode
  offen: boolean
  onOffenChange: (offen: boolean) => void
  children: ReactNode
}) {
  const id = useId()
  return (
    <div className="grid gap-3">
      <div>
        <button
          type="button"
          aria-expanded={offen}
          aria-controls={id}
          onClick={() => onOffenChange(!offen)}
          className="-mx-2 inline-flex min-h-11 items-center gap-1.5 rounded-control px-2 text-left font-semibold text-accent hover:bg-sunken"
        >
          <ChevronRight aria-hidden="true" className={cx('size-4 shrink-0 transition-transform motion-reduce:transition-none', offen && 'rotate-90')} />
          {label}
        </button>
        {!offen && zusammenfassung ? <p className="text-sm text-ink-muted">{zusammenfassung}</p> : null}
      </div>
      {offen ? (
        <div id={id} className="grid gap-4">
          {children}
        </div>
      ) : null}
    </div>
  )
}

/** Netto, tax and gross of a Buchung: gross large, the other two beside it. */
export function Summen({ betraege, className }: { betraege: Betraege; className?: string }) {
  return (
    <dl className={cx('grid gap-x-6 gap-y-3 rounded-card bg-sunken px-5 py-4 sm:grid-cols-[1fr_auto_auto] sm:items-end', className)}>
      <div className="grid gap-0.5 max-sm:order-first">
        <dt className="text-[0.9375rem] text-ink-muted">Summe brutto</dt>
        <dd>
          <Amount value={betraege.brutto} emphasis />
        </dd>
      </div>
      <div className="flex items-baseline justify-between gap-4 sm:grid sm:justify-items-end sm:gap-0.5">
        <dt className="text-[0.9375rem] text-ink-muted">Netto</dt>
        <dd className="text-lg">
          <Amount value={betraege.netto} />
        </dd>
      </div>
      <div className="flex items-baseline justify-between gap-4 sm:grid sm:justify-items-end sm:gap-0.5">
        <dt className="text-[0.9375rem] text-ink-muted">Umsatzsteuer</dt>
        <dd className="text-lg">
          <Amount value={betraege.ust} />
        </dd>
      </div>
    </dl>
  )
}

/** The hint of a field the recognition was unsure about; nothing for sure ones. */
export function Feldmarke({ sicherheit, children }: { sicherheit: Sicherheit | undefined; children?: ReactNode }) {
  if (!sicherheit || sicherheit === 'Hoch') return children ?? null
  return (
    <span className="inline-flex flex-wrap items-center gap-x-2 gap-y-1">
      <SicherheitBadge sicherheit={sicherheit} />
      <span>{children ?? 'Bitte mit dem Beleg vergleichen.'}</span>
    </span>
  )
}

/** A hint of a field, with the recognition mark in front when there is one. */
export function mitMarke(sicherheit: Sicherheit | undefined, hint: ReactNode): ReactNode {
  if (!sicherheit || sicherheit === 'Hoch') return hint
  return <Feldmarke sicherheit={sicherheit}>{hint}</Feldmarke>
}
