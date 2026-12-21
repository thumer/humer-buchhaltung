import { useId, type ReactNode } from 'react'
import { FieldGroup } from './Field.tsx'

export interface ChoiceCardOption<T extends string> {
  value: T
  title: string
  /** One or two sentences what the choice means; may carry live details such as a size. */
  description?: ReactNode
  /** This one choice cannot be taken (yet); its description should say why. */
  disabled?: boolean
}

/**
 * One of a few choices that each need a sentence of explanation, as cards: the whole card is the
 * label, the radio button stays visible. Tab reaches the chosen card, the arrow keys move between
 * them (native radio buttons). For short choices without explanation take `Segmented`.
 */
export function ChoiceCards<T extends string>({
  legend,
  hint,
  error,
  name,
  options,
  value,
  disabled,
  onChange,
}: {
  legend: string
  hint?: ReactNode
  error?: string
  /** Groups the radio buttons; unique on the page. */
  name?: string
  options: readonly ChoiceCardOption<T>[]
  value: T
  disabled?: boolean
  onChange: (value: T) => void
}) {
  const generated = useId()
  const group = name ?? generated
  return (
    <FieldGroup legend={legend} hint={hint} error={error}>
      <div className="grid gap-2">
        {options.map((option) => (
          <ChoiceCard
            key={option.value}
            name={group}
            title={option.title}
            checked={value === option.value}
            disabled={disabled || option.disabled}
            onChange={() => onChange(option.value)}
          >
            {option.description}
          </ChoiceCard>
        ))}
      </div>
    </FieldGroup>
  )
}

function ChoiceCard({
  name,
  title,
  checked,
  disabled,
  onChange,
  children,
}: {
  name: string
  title: string
  checked: boolean
  disabled?: boolean
  onChange: () => void
  children?: ReactNode
}) {
  const id = useId()
  return (
    <label
      htmlFor={id}
      className="grid cursor-pointer grid-cols-[auto_1fr] items-start gap-3 rounded-control border border-line bg-surface p-3 hover:border-line-strong has-[:checked]:border-accent has-[:checked]:bg-accent-soft has-[:disabled]:cursor-not-allowed has-[:disabled]:opacity-70"
    >
      <input id={id} type="radio" name={name} checked={checked} disabled={disabled} onChange={onChange} className="mt-1 size-5 accent-accent" />
      <span className="grid gap-0.5">
        <span className="font-semibold">{title}</span>
        {children ? <span className="text-sm text-ink-muted">{children}</span> : null}
      </span>
    </label>
  )
}
