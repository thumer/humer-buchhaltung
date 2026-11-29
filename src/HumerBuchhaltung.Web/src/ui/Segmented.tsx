import { RadioGroup } from 'radix-ui'
import { useId, type ReactNode } from 'react'
import { cx } from './cx.ts'

export interface SegmentedOption<Value extends string> {
  value: Value
  label: ReactNode
  /** A number next to the label, such as how many items the choice shows. */
  count?: number
  disabled?: boolean
}

/**
 * A choice among two to five options in one row, such as Alle / Einnahmen / Ausgaben or the
 * four quarters. It is a group of radio buttons: Tab reaches the chosen option, the arrow keys
 * move and choose at once. On a phone it spans the width; options that do not fit scroll.
 */
export function Segmented<Value extends string>({
  label,
  hideLabel,
  hint,
  value,
  onValueChange,
  options,
  disabled,
  className,
}: {
  /** Says what is chosen. Always read by screen readers. */
  label: string
  /** Only where the options explain themselves, for example quarters under the heading of the UVA. */
  hideLabel?: boolean
  /** A sentence below the row, such as what the chosen option means; read with the group. */
  hint?: ReactNode
  value: Value
  onValueChange: (value: Value) => void
  options: readonly SegmentedOption<Value>[]
  disabled?: boolean
  className?: string
}) {
  const labelId = useId()
  const hintId = useId()
  return (
    <div className={cx('grid min-w-0 gap-1.5', className)}>
      <span id={labelId} className={hideLabel ? 'sr-only' : 'text-[0.9375rem] font-semibold'}>
        {label}
      </span>
      <RadioGroup.Root
        aria-labelledby={labelId}
        aria-describedby={hint ? hintId : undefined}
        value={value}
        onValueChange={(next) => onValueChange(next as Value)}
        disabled={disabled}
        orientation="horizontal"
        // Radix chooses the option the arrow key moves to only while the key is still held;
        // choosing here as well keeps it working for tools that press and release at once.
        onKeyDown={(event) => {
          const step = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0
          if (step === 0 || disabled || !(event.target instanceof HTMLButtonElement)) return
          const enabled = options.filter((option) => !option.disabled)
          const from = enabled.findIndex((option) => option.value === (event.target as HTMLButtonElement).value)
          const next = enabled[(from + step + enabled.length) % enabled.length]
          if (from >= 0 && next && next.value !== value) onValueChange(next.value)
        }}
        // Options that do not fit scroll sideways; the cut-off option at the edge shows that there is more.
        className="flex max-w-full gap-1 overflow-x-auto rounded-control bg-sunken p-1 [scrollbar-width:none] sm:w-fit"
      >
        {options.map((option) => (
          <RadioGroup.Item
            key={option.value}
            value={option.value}
            disabled={option.disabled}
            className={cx(
              // The same weight in both states, so that choosing does not shift the row. `relative`
              // keeps text hidden for screen readers inside the scrolling row instead of widening the page.
              'relative flex min-h-9 flex-1 shrink-0 items-center justify-center gap-1.5 rounded-[0.4375rem] px-2.5 font-medium whitespace-nowrap sm:px-3.5',
              'text-ink-muted transition-colors enabled:hover:text-ink disabled:cursor-not-allowed disabled:opacity-55',
              'data-[state=checked]:bg-surface data-[state=checked]:text-ink data-[state=checked]:shadow-sm data-[state=checked]:ring-1 data-[state=checked]:ring-line-strong',
            )}
          >
            {option.label}
            {option.count !== undefined ? <span className="text-sm text-ink-muted tabular-nums">{option.count}</span> : null}
          </RadioGroup.Item>
        ))}
      </RadioGroup.Root>
      {hint ? (
        <p id={hintId} className="text-sm text-ink-muted">
          {hint}
        </p>
      ) : null}
    </div>
  )
}
