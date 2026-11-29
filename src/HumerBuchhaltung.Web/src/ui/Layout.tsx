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

const ratios = {
  '1:1': 'lg:grid-cols-2',
  '3:2': 'lg:grid-cols-[3fr_2fr]',
  '2:3': 'lg:grid-cols-[2fr_3fr]',
  '2:1': 'lg:grid-cols-[2fr_1fr]',
  '1:2': 'lg:grid-cols-[1fr_2fr]',
} as const

/**
 * Two panes: from the `lg` breakpoint side by side, below it one above the other. For the
 * original document on the left and its fields on the right. The first pane stays in view
 * while the second scrolls; if it is taller than the window, it scrolls by itself.
 */
export function SplitView({
  first,
  second,
  ratio = '1:1',
  sticky = true,
}: {
  first: ReactNode
  second: ReactNode
  /** Widths of first to second pane side by side. */
  ratio?: keyof typeof ratios
  /** false lets the first pane scroll away with the page. */
  sticky?: boolean
}) {
  return (
    <div className={cx('grid items-start gap-6 lg:gap-8', ratios[ratio])}>
      {/* The small inset gives focus rings at the edge of the scrolling pane room to show. */}
      <div className={cx('min-w-0', sticky && 'lg:sticky lg:top-4 lg:-m-1 lg:max-h-[calc(100dvh-2rem)] lg:overflow-y-auto lg:p-1')}>{first}</div>
      <div className="min-w-0">{second}</div>
    </div>
  )
}

/**
 * For a work screen with a document next to its fields: the page leaves the calm reading width
 * of all other pages and takes the width of the window, so that the document beside the fields
 * is readable without zooming. Put it around the whole page; `wide={false}` keeps the reading
 * width while there is no document, without changing what is mounted below.
 */
export function WidePage({ wide = true, children }: { wide?: boolean; children: ReactNode }) {
  return (
    <div data-wide-page={wide ? '' : undefined} className="contents">
      {children}
    </div>
  )
}

/**
 * A row of filters and actions above a list: choices and fields first, actions at the end.
 * Wraps when it does not fit; on a phone each part takes the full width.
 */
export function Toolbar({ label, end, children }: { label: string; end?: ReactNode; children: ReactNode }) {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap items-end gap-x-4 gap-y-3 max-sm:[&>*]:w-full">
      {children}
      {end ? <div className="flex flex-wrap gap-2 sm:ml-auto max-sm:[&>*]:flex-1">{end}</div> : null}
    </div>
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

/**
 * Name and second line of a row. It takes the free width and wraps within it, so that what
 * stands at the end of the row (a count, a badge, a button) stays beside it also on a phone.
 */
export function RowTitle({ title, sub }: { title: ReactNode; sub?: ReactNode }) {
  return (
    <span className="grid min-w-0 flex-[1_1_10rem] gap-0.5">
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
