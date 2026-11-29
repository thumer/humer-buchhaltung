import { Popover } from 'radix-ui'
import { useEffect, useId, useMemo, useRef, useState, type ComponentProps, type KeyboardEvent, type ReactNode } from 'react'
import { Button } from './Button.tsx'
import { cx } from './cx.ts'
import { formatAmount, formatNumber, parseAmount } from './format.ts'

/** What every form field has: a visible label, an optional explanation and an error that says what to do. */
interface FieldBase {
  label: string
  hint?: ReactNode
  error?: string
}

const control =
  'w-full min-h-11 rounded-control border border-line-strong bg-surface px-3 py-2 text-ink ' +
  'placeholder:text-ink-faint aria-[invalid=true]:border-danger disabled:bg-sunken disabled:text-ink-muted'

function Frame({
  id,
  label,
  hint,
  error,
  children,
}: FieldBase & { id: string; children: ReactNode }) {
  return (
    <div className="grid gap-1.5">
      <label htmlFor={id} className="text-[0.9375rem] font-semibold">
        {label}
      </label>
      {children}
      {error ? (
        <p id={`${id}-error`} className="text-sm text-danger" role="alert">
          {error}
        </p>
      ) : hint ? (
        <p id={`${id}-hint`} className="text-sm text-ink-muted">
          {hint}
        </p>
      ) : null}
    </div>
  )
}

function describedBy(id: string, hint: ReactNode, error: string | undefined, ...more: string[]) {
  return [...more, error ? `${id}-error` : hint ? `${id}-hint` : undefined].filter(Boolean).join(' ') || undefined
}

export function TextField({ label, hint, error, className, id, ...input }: FieldBase & ComponentProps<'input'>) {
  const generated = useId()
  const fieldId = id ?? generated
  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <input
        id={fieldId}
        type="text"
        className={cx(control, className)}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(fieldId, hint, error)}
        {...input}
      />
    </Frame>
  )
}

export function SelectField({ label, hint, error, className, id, children, ...select }: FieldBase & ComponentProps<'select'>) {
  const generated = useId()
  const fieldId = id ?? generated
  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <select
        id={fieldId}
        className={cx(control, className)}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(fieldId, hint, error)}
        {...select}
      >
        {children}
      </select>
    </Frame>
  )
}

export function TextAreaField({ label, hint, error, className, id, rows = 3, ...area }: FieldBase & ComponentProps<'textarea'>) {
  const generated = useId()
  const fieldId = id ?? generated
  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <textarea
        id={fieldId}
        rows={rows}
        className={cx(control, className)}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(fieldId, hint, error)}
        {...area}
      />
    </Frame>
  )
}

/** Password input with a show/hide switch, so that long passphrases can be checked while typing. */
export function PasswordField({ label, hint, error, className, id, ...input }: FieldBase & Omit<ComponentProps<'input'>, 'type'>) {
  const generated = useId()
  const fieldId = id ?? generated
  const [visible, setVisible] = useState(false)
  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <div className="grid grid-cols-[1fr_auto] gap-2">
        <input
          id={fieldId}
          type={visible ? 'text' : 'password'}
          className={cx(control, className)}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy(fieldId, hint, error)}
          {...input}
        />
        <Button onClick={() => setVisible((current) => !current)} aria-pressed={visible}>
          {visible ? 'Verbergen' : 'Anzeigen'}
        </Button>
      </div>
    </Frame>
  )
}

type NumberFieldProps = FieldBase &
  Omit<ComponentProps<'input'>, 'type' | 'value' | 'defaultValue' | 'onChange' | 'inputMode'> & {
    /** null while the field is empty. */
    value: number | null
    onValueChange: (value: number | null) => void
    allowNegative?: boolean
  }

/** What MoneyField and PercentField share: a number typed the Austrian way, with its unit on the right. */
function NumberField({
  unit,
  unitName,
  format,
  allowNegative,
  label,
  hint,
  error,
  className,
  id,
  value,
  onValueChange,
  onFocus,
  onBlur,
  ...input
}: NumberFieldProps & { unit: string; unitName: string; format: (value: number) => string; allowNegative: boolean }) {
  const generated = useId()
  const fieldId = id ?? generated
  // While the field has focus it shows exactly what was typed; otherwise the formatted value.
  // A value set from outside meanwhile, such as a form reset, replaces what was typed.
  const [draft, setDraft] = useState<{ text: string; value: number | null } | null>(null)
  const shown = draft !== null && draft.value === value ? draft.text : value === null ? '' : format(value)
  // Everything on the way to a valid number, with at most two decimals. Anything else is not taken.
  const partial = allowNegative ? /^-?[\d.]*(,\d{0,2})?$/ : /^[\d.]*(,\d{0,2})?$/

  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <div className="relative">
        <input
          id={fieldId}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          className={cx(control, 'pr-9 text-right tabular-nums', className)}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy(fieldId, hint, error, `${fieldId}-unit`)}
          {...input}
          value={shown}
          onFocus={(event) => {
            setDraft({ text: shown, value })
            onFocus?.(event)
          }}
          onChange={(event) => {
            const text = event.target.value.replace(/[\s€%]/g, '').replace('−', '-')
            if (!partial.test(text)) return
            const parsed = parseAmount(text)
            setDraft({ text, value: parsed })
            onValueChange(parsed)
          }}
          onBlur={(event) => {
            setDraft(null)
            onBlur?.(event)
          }}
        />
        <span id={`${fieldId}-unit`} className="pointer-events-none absolute inset-y-0 right-3 flex items-center text-ink-muted">
          <span aria-hidden="true">{unit}</span>
          <span className="sr-only">{unitName}</span>
        </span>
      </div>
    </Frame>
  )
}

/**
 * An amount in euro, typed the Austrian way: "1234,5", "1.234,50" or "-12" (see `parseAmount`).
 * Shows "1.234,50" once the field is left. Characters that cannot belong to an amount and a
 * third decimal are not taken. The value is a number or null while the field is empty;
 * with React Hook Form it goes through `Controller`.
 */
export function MoneyField({ allowNegative = true, ...props }: NumberFieldProps) {
  return <NumberField {...props} allowNegative={allowNegative} unit="€" unitName="Euro" format={formatAmount} />
}

/** A rate or share in percent, such as a tax rate or a private share: "20" or "12,5". Like MoneyField. */
export function PercentField({ allowNegative = false, ...props }: NumberFieldProps) {
  return <NumberField {...props} allowNegative={allowNegative} unit="%" unitName="Prozent" format={formatNumber} />
}

/**
 * A date, typed day by day (TT.MM.JJJJ) or picked from the browser's calendar, as everywhere
 * else in the application. The value is ISO ("2026-11-29"), as the API expects it; it works
 * with `register` like a TextField.
 */
export function DateField({ max = '9999-12-31', className, ...props }: FieldBase & Omit<ComponentProps<'input'>, 'type'>) {
  // The upper limit keeps the year at four digits; without one browsers accept six.
  return <TextField type="date" max={max} className={cx('tabular-nums', className)} {...props} />
}

/** One entry offered by a SuggestField. */
export interface Suggestion {
  /** Unique among the suggestions, for example the id of a partner. */
  id: string
  /** What goes into the field when the suggestion is taken. */
  text: string
  /** A second line that helps to tell suggestions apart. */
  detail?: string
}

const locale = 'de-AT'

/** The suggestion with the typed part in bold, so that one sees why it is offered. */
function Highlight({ text, query }: { text: string; query: string }) {
  const start = query ? text.toLocaleLowerCase(locale).indexOf(query) : -1
  if (start < 0) return text
  return (
    <>
      {text.slice(0, start)}
      <span className="font-semibold">{text.slice(start, start + query.length)}</span>
      {text.slice(start + query.length)}
    </>
  )
}

/**
 * A text field that offers suggestions while typing, for example partners. Arrow down opens
 * the list and moves through it, Enter takes the highlighted suggestion, Escape closes the
 * list; any other text stays allowed. The field filters the suggestions by what was typed;
 * with `filter={false}` they are shown as given, for example when the server searches.
 */
export function SuggestField({
  label,
  hint,
  error,
  className,
  id,
  value,
  onValueChange,
  suggestions,
  onPick,
  filter = true,
  limit = 8,
  onKeyDown,
  onBlur,
  ...input
}: FieldBase &
  Omit<ComponentProps<'input'>, 'type' | 'value' | 'defaultValue' | 'onChange' | 'role'> & {
    value: string
    onValueChange: (text: string) => void
    suggestions: readonly Suggestion[]
    /** Called after `onValueChange` when a suggestion is taken, to fill in what belongs to it. */
    onPick?: (suggestion: Suggestion) => void
    filter?: boolean
    /** How many suggestions are shown at most. */
    limit?: number
  }) {
  const generated = useId()
  const fieldId = id ?? generated
  const listId = `${fieldId}-list`
  const anchor = useRef<HTMLDivElement>(null)
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)

  const query = value.trim().toLocaleLowerCase(locale)
  const matches = useMemo(
    () => (filter && query ? suggestions.filter((suggestion) => suggestion.text.toLocaleLowerCase(locale).includes(query)) : suggestions).slice(0, limit),
    [suggestions, filter, query, limit],
  )
  // Nothing left to offer once the field holds exactly the one remaining suggestion.
  const expanded = open && matches.length > 0 && !(matches.length === 1 && matches[0]?.text === value)
  const current = expanded && active < matches.length ? active : -1
  const optionId = (index: number) => `${listId}-${index}`

  useEffect(() => {
    if (current >= 0) document.getElementById(`${listId}-${current}`)?.scrollIntoView({ block: 'nearest' })
  }, [current, listId])

  function pick(suggestion: Suggestion) {
    onValueChange(suggestion.text)
    onPick?.(suggestion)
    setOpen(false)
    setActive(-1)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    onKeyDown?.(event)
    if (event.defaultPrevented) return
    switch (event.key) {
      case 'ArrowDown':
        if (expanded) setActive((current + 1) % matches.length)
        else {
          setOpen(true)
          setActive(0)
        }
        break
      case 'ArrowUp':
        if (!expanded) return
        setActive(current <= 0 ? matches.length - 1 : current - 1)
        break
      case 'Enter': {
        // Without a highlighted suggestion Enter does what it always does, such as sending the form.
        const chosen = matches[current]
        if (!chosen) return
        pick(chosen)
        break
      }
      case 'Escape':
        if (!expanded) return
        setOpen(false)
        break
      default:
        return
    }
    event.preventDefault()
  }

  return (
    <Frame id={fieldId} label={label} hint={hint} error={error}>
      <Popover.Root
        open={expanded}
        onOpenChange={(next) => {
          if (!next) setOpen(false)
        }}
      >
        <Popover.Anchor asChild>
          <div ref={anchor}>
            <input
              id={fieldId}
              type="text"
              role="combobox"
              autoComplete="off"
              aria-autocomplete="list"
              aria-expanded={expanded}
              aria-controls={expanded ? listId : undefined}
              aria-activedescendant={current >= 0 ? optionId(current) : undefined}
              className={cx(control, className)}
              aria-invalid={error ? true : undefined}
              aria-describedby={describedBy(fieldId, hint, error)}
              {...input}
              value={value}
              onChange={(event) => {
                onValueChange(event.target.value)
                setOpen(true)
                setActive(-1)
              }}
              onKeyDown={handleKeyDown}
              onBlur={(event) => {
                setOpen(false)
                onBlur?.(event)
              }}
            />
          </div>
        </Popover.Anchor>
        <Popover.Portal>
          <Popover.Content
            role="listbox"
            id={listId}
            aria-label={`Vorschläge für ${label}`}
            align="start"
            sideOffset={4}
            collisionPadding={8}
            // Focus stays in the field the whole time; the list only follows it.
            onOpenAutoFocus={(event) => event.preventDefault()}
            onCloseAutoFocus={(event) => event.preventDefault()}
            onInteractOutside={(event) => {
              if (event.target instanceof Node && anchor.current?.contains(event.target)) event.preventDefault()
            }}
            onMouseDown={(event) => event.preventDefault()}
            className="z-50 max-h-[min(20rem,var(--radix-popover-content-available-height))] w-(--radix-popover-trigger-width) overflow-y-auto rounded-control border border-line bg-surface p-1.5 shadow-xl"
          >
            {matches.map((suggestion, index) => (
              <div
                key={suggestion.id}
                id={optionId(index)}
                role="option"
                aria-selected={index === current}
                onMouseMove={() => setActive(index)}
                onClick={() => pick(suggestion)}
                className="grid min-h-10 cursor-pointer content-center gap-0.5 rounded-md px-2.5 py-2 aria-selected:bg-sunken"
              >
                <span className="[overflow-wrap:anywhere]">{filter ? <Highlight text={suggestion.text} query={query} /> : suggestion.text}</span>
                {suggestion.detail ? <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{suggestion.detail}</span> : null}
              </div>
            ))}
          </Popover.Content>
        </Popover.Portal>
      </Popover.Root>
    </Frame>
  )
}

/** A checkbox with its label; the whole line is clickable. */
export function CheckField({
  label,
  hint,
  className,
  ...input
}: { label: ReactNode; hint?: ReactNode } & Omit<ComponentProps<'input'>, 'type'>) {
  return (
    <label className={cx('grid grid-cols-[auto_1fr] items-start gap-2.5', input.disabled && 'cursor-not-allowed', className)}>
      <input type="checkbox" className="mt-0.5 size-5 accent-accent" {...input} />
      <span>
        {label}
        {hint ? <small className="block text-sm text-ink-muted">{hint}</small> : null}
      </span>
    </label>
  )
}

/** A group of related choices with a common question. */
export function FieldGroup({ legend, hint, error, children }: { legend: string; hint?: ReactNode; error?: string; children: ReactNode }) {
  return (
    <fieldset className="grid gap-2.5">
      <legend className="mb-2 text-[0.9375rem] font-semibold">{legend}</legend>
      {children}
      {error ? (
        <p className="text-sm text-danger" role="alert">
          {error}
        </p>
      ) : hint ? (
        <p className="text-sm text-ink-muted">{hint}</p>
      ) : null}
    </fieldset>
  )
}
