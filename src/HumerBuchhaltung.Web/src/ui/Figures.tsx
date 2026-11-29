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

/** Either an amount in euro, set like `Amount`, or anything else such as a count. */
type StatValue = { amount: number; value?: never } | { value: ReactNode; amount?: never }

export type StatProps = StatValue & {
  label: string
  /** A second line that explains the figure: "davon 2 seit über einer Woche". */
  sub?: ReactNode
  /** Colours the figure. The colour never says something alone; `sub` says it in words. */
  tone?: Tone
  /** `sm` for several sums in a row, such as above the Buchungsliste. */
  size?: 'md' | 'sm'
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
  const content = (
    <>
      <span className="block text-[0.9375rem] text-ink-muted">{label}</span>
      <span className={cx('mt-1 block leading-tight font-semibold tracking-tight tabular-nums', size === 'sm' ? 'text-xl' : 'text-3xl', tones[tone])}>
        {figure.amount !== undefined ? (
          <>
            <span className="whitespace-nowrap">{formatAmount(figure.amount)}</span>{' '}
            <span className={cx('font-medium text-ink-muted', size === 'sm' ? 'text-base' : 'text-xl')}>€</span>
          </>
        ) : (
          figure.value
        )}
      </span>
      {sub ? <span className="mt-1 block text-sm text-ink-muted">{sub}</span> : null}
    </>
  )

  const frame = cx('block w-full rounded-card border border-line bg-surface text-left', size === 'sm' ? 'px-4 py-3' : 'px-5 py-4', className)

  if (!onOpen) {
    return <div className={frame}>{content}</div>
  }

  return (
    <button type="button" onClick={onOpen} className={cx(frame, 'group relative pr-11 transition-colors hover:border-line-strong hover:bg-sunken')}>
      {content}
      <span className="sr-only">, {openHint}</span>
      <ChevronRight
        aria-hidden="true"
        className={cx('absolute right-3 size-5 text-ink-faint transition-colors group-hover:text-ink', size === 'sm' ? 'top-3' : 'top-4')}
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
