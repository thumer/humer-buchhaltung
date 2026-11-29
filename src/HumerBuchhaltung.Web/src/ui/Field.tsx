import { useId, useState, type ComponentProps, type ReactNode } from 'react'
import { Button } from './Button.tsx'
import { cx } from './cx.ts'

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

function describedBy(id: string, hint: ReactNode, error: string | undefined) {
  return error ? `${id}-error` : hint ? `${id}-hint` : undefined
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
