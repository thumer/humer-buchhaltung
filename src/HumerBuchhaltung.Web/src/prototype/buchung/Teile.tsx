import type { ReactNode } from 'react'
import { cx } from '../../ui/cx.ts'
import { Amount } from '../../ui/Layout.tsx'
import type { Betraege } from '../calc.ts'
import { SicherheitBadge } from '../components/StatusBadge.tsx'
import type { Sicherheit } from '../model.ts'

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
