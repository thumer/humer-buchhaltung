import type { ReactNode } from 'react'
import { cx } from './cx.ts'
import { formatAmount } from './format.ts'

/** Title of a page with a short explanation and, on the right, its main action. */
export function PageHeader({ title, lead, actions }: { title: string; lead?: ReactNode; actions?: ReactNode }) {
  return (
    <header className="flex flex-wrap items-end justify-between gap-x-6 gap-y-4">
      <div className="min-w-0">
        <h1>{title}</h1>
        {lead ? <p className="mt-2 max-w-prose text-ink-muted">{lead}</p> : null}
      </div>
      {actions ? <div className="flex flex-wrap gap-2 max-sm:w-full max-sm:[&>*]:flex-1">{actions}</div> : null}
    </header>
  )
}

/** A raised area that groups what belongs together. */
export function Card({ className, children }: { className?: string; children: ReactNode }) {
  return <div className={cx('rounded-card border border-line bg-surface', className)}>{children}</div>
}

/** A part of a page with its own heading. */
export function Section({
  title,
  lead,
  actions,
  children,
}: {
  title: string
  lead?: ReactNode
  actions?: ReactNode
  children: ReactNode
}) {
  return (
    <section className="mt-10 first:mt-8">
      <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
        <div className="min-w-0">
          <h2>{title}</h2>
          {lead ? <p className="mt-1 max-w-prose text-ink-muted">{lead}</p> : null}
        </div>
        {actions ? <div className="flex flex-wrap gap-2 max-sm:w-full max-sm:[&>*]:flex-1">{actions}</div> : null}
      </div>
      <div className="mt-4">{children}</div>
    </section>
  )
}

/** A list of things to open, each row one large target. */
export function RowList({ children, className }: { children: ReactNode; className?: string }) {
  return (
    <ul className={cx('divide-y divide-line overflow-hidden rounded-card border border-line bg-surface', className)}>{children}</ul>
  )
}

const row = 'flex w-full flex-wrap items-center justify-between gap-x-6 gap-y-2 px-4 py-3.5 text-left'

/** A row that opens something when chosen. */
export function RowButton({ onClick, children }: { onClick: () => void; children: ReactNode }) {
  return (
    <li>
      <button type="button" onClick={onClick} className={cx(row, 'hover:bg-sunken focus-visible:-outline-offset-2')}>
        {children}
      </button>
    </li>
  )
}

/** A row that only shows something, possibly with its own buttons. */
export function Row({ children }: { children: ReactNode }) {
  return <li className={row}>{children}</li>
}

/** Name and second line of a row. */
export function RowTitle({ title, sub }: { title: ReactNode; sub?: ReactNode }) {
  return (
    <span className="grid min-w-0 gap-0.5">
      <span className="font-semibold [overflow-wrap:anywhere]">{title}</span>
      {sub ? <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{sub}</span> : null}
    </span>
  )
}

/**
 * A monetary amount: right-aligned digits of equal width, Austrian format. `emphasis`
 * is for the one figure a view is about.
 */
export function Amount({ value, emphasis, className }: { value: number; emphasis?: boolean; className?: string }) {
  return (
    <span className={cx('whitespace-nowrap tabular-nums', emphasis && 'text-3xl font-semibold tracking-tight', className)}>
      {formatAmount(value)} <span className={emphasis ? 'text-xl font-medium text-ink-muted' : 'text-ink-muted'}>€</span>
    </span>
  )
}
