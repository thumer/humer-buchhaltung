import { ChevronRight } from 'lucide-react'
import { Progress as Radix } from 'radix-ui'
import { useId, type ReactNode } from 'react'
import { cx } from './cx.ts'
import { formatAmount } from './format.ts'

type Tone = 'neutral' | 'accent' | 'warning' | 'danger'

const tones: Record<Tone, string> = {
  neutral: 'text-ink',
  accent: 'text-accent',
  warning: 'text-warning',
  danger: 'text-danger',
}

const figureSizes = { sm: 'text-xl', md: 'text-3xl', lg: 'text-4xl sm:text-5xl' } as const
const euroSizes = { sm: 'text-base', md: 'text-xl', lg: 'text-2xl' } as const

/** Either an amount in euro, set like `Amount`, or anything else such as a count. */
type StatValue = { amount: number; value?: never } | { value: ReactNode; amount?: never }

export type StatProps = StatValue & {
  label: string
  /** A second line that explains the figure: "davon 2 seit über einer Woche". */
  sub?: ReactNode
  /** Colours the figure. The colour never says something alone; `sub` says it in words. */
  tone?: Tone
  /**
   * `sm` for several sums in a row, such as above the Buchungsliste; on a phone, where they stand
   * one below the other, label and figure share a line. `lg` for the one result a view is about.
   */
  size?: 'sm' | 'md' | 'lg'
  /** Makes the figure a button that opens the items behind it. */
  onOpen?: () => void
  /** Read by screen readers after the figure when it can be opened. */
  openHint?: string
  className?: string
}

/**
 * A key figure with its label, for the start page and for sums that show their items when
 * chosen. With `onOpen` the whole figure is one button, marked with an arrow.
 */
export function Stat({ label, sub, tone = 'neutral', size = 'md', onOpen, openHint = 'Einzelposten anzeigen', className, ...figure }: StatProps) {
  const klein = size === 'sm'
  const content = (
    // Small on a phone: label and figure on one line, the explanation below both.
    <span className={cx('block', klein && 'max-sm:grid max-sm:grid-cols-[minmax(0,1fr)_auto] max-sm:items-baseline max-sm:gap-x-3')}>
      <span className="block text-[0.9375rem] text-ink-muted">{label}</span>
      <span className={cx('mt-1 block leading-tight font-semibold tracking-tight tabular-nums', figureSizes[size], klein && 'max-sm:mt-0', tones[tone])}>
        {figure.amount !== undefined ? (
          <>
            <span className="whitespace-nowrap">{formatAmount(figure.amount)}</span>{' '}
            <span className={cx('font-medium text-ink-muted', euroSizes[size])}>€</span>
          </>
        ) : (
          figure.value
        )}
      </span>
      {sub ? <span className={cx('mt-1 block text-sm text-ink-muted', klein && 'max-sm:col-span-2 max-sm:mt-0.5')}>{sub}</span> : null}
    </span>
  )

  const frame = cx('block w-full rounded-card border border-line bg-surface text-left', klein ? 'px-4 py-3 max-sm:py-2.5' : size === 'lg' ? 'px-6 py-5' : 'px-5 py-4', className)

  if (!onOpen) {
    return <div className={frame}>{content}</div>
  }

  return (
    <button type="button" onClick={onOpen} className={cx(frame, 'group relative pr-11 transition-colors hover:border-line-strong hover:bg-sunken')}>
      {content}
      <span className="sr-only">, {openHint}</span>
      <ChevronRight
        aria-hidden="true"
        className={cx('absolute right-3 size-5 text-ink-faint transition-colors group-hover:text-ink', klein ? 'top-3' : size === 'lg' ? 'top-5' : 'top-4')}
      />
    </button>
  )
}

/**
 * How far something has come, as a calm bar with label and value: "Stand des Quartals,
 * 9 von 12 erwarteten Vorgängen". Not for loading; that is `Loading`.
 */
export function Progress({
  label,
  value,
  max,
  valueText = `${value} von ${max}`,
  className,
}: {
  label: string
  value: number
  /** Greater than zero. */
  max: number
  /** The value in words, shown on the right and read by screen readers. */
  valueText?: string
  className?: string
}) {
  const labelId = useId()
  const limit = max > 0 ? max : 1
  const done = Math.min(Math.max(max > 0 ? value : 0, 0), limit)
  return (
    <div className={cx('grid gap-2', className)}>
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
        <span id={labelId} className="text-[0.9375rem] font-semibold">
          {label}
        </span>
        <span className="text-ink-muted tabular-nums">{valueText}</span>
      </div>
      <Radix.Root value={done} max={limit} getValueLabel={() => valueText} aria-labelledby={labelId} className="h-2 overflow-hidden rounded-full bg-line">
        <Radix.Indicator
          className="h-full rounded-full bg-accent transition-[width] duration-300 motion-reduce:transition-none"
          style={{ width: `${(done / limit) * 100}%` }}
        />
      </Radix.Root>
    </div>
  )
}

export interface FigureListItem {
  label: string
  /** An amount in euro, set like `Amount`, or anything else such as a count or „erfüllt“. */
  figure: number | ReactNode
  /** A sentence below the label: where the figure comes from or what follows from it. */
  hint?: ReactNode
  /** The result the list leads to; set apart by a line above it. */
  result?: boolean
}

/**
 * A short statement of figures, label on the left and figure on the right like a receipt: how a few amounts lead to a
 * result. Each figure is given as the server reports it; the list adds nothing up. On a phone a long label wraps beside
 * the figure.
 */
export function FigureList({ items, label, className }: { items: readonly FigureListItem[]; label?: string; className?: string }) {
  return (
    <dl aria-label={label} className={cx('grid max-w-2xl', className)}>
      {items.map((item) => (
        <div
          key={item.label}
          className={cx(
            'grid grid-cols-[minmax(0,1fr)_auto] items-baseline gap-x-4 py-2 first:border-t-0',
            item.result ? 'border-t-2 border-line-strong font-semibold' : 'border-t border-line',
          )}
        >
          <dt className="min-w-0">
            {item.label}
            {item.hint ? <span className="mt-0.5 block text-sm font-normal text-ink-muted">{item.hint}</span> : null}
          </dt>
          <dd className="text-right tabular-nums">
            {typeof item.figure === 'number' ? (
              <span className="whitespace-nowrap">
                {formatAmount(item.figure)} <span className="text-ink-muted">€</span>
              </span>
            ) : (
              item.figure
            )}
          </dd>
        </div>
      ))}
    </dl>
  )
}
