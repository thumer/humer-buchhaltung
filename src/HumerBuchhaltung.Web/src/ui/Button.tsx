import type { ComponentProps } from 'react'
import { cx } from './cx.ts'

type Variant = 'primary' | 'secondary' | 'ghost' | 'danger'
type Size = 'md' | 'sm'

const variants: Record<Variant, string> = {
  // The one action a page is about. At most one per view.
  primary: 'bg-accent text-accent-ink font-semibold enabled:hover:bg-accent-hover',
  secondary: 'border border-line-strong bg-surface text-ink font-medium enabled:hover:bg-sunken',
  ghost: 'text-ink font-medium enabled:hover:bg-sunken',
  danger: 'bg-danger text-surface font-semibold enabled:hover:bg-danger-hover',
}

const sizes: Record<Size, string> = {
  // 44 px high: comfortably hit with a finger.
  md: 'min-h-11 px-4 text-base',
  sm: 'min-h-9 px-3 text-sm',
}

export interface ButtonProps extends ComponentProps<'button'> {
  variant?: Variant
  size?: Size
}

export function Button({ variant = 'secondary', size = 'md', type = 'button', className, ...props }: ButtonProps) {
  return (
    <button
      type={type}
      className={cx(
        'inline-flex items-center justify-center gap-2 rounded-control transition-colors',
        'disabled:cursor-not-allowed disabled:opacity-55',
        variants[variant],
        sizes[size],
        className,
      )}
      {...props}
    />
  )
}

// A link is never disabled, so it hovers always; its colour is set against the underlined link style.
const linkVariants: Record<Exclude<Variant, 'danger'>, string> = {
  primary: 'bg-accent text-accent-ink font-semibold hover:bg-accent-hover hover:text-accent-ink',
  secondary: 'border border-line-strong bg-surface text-ink font-medium hover:bg-sunken hover:text-ink',
  ghost: 'text-ink font-medium hover:bg-sunken hover:text-ink',
}

/**
 * The look of a Button for a link that navigates: `<Link className={buttonLook()}>` or `<a href>`,
 * such as „In neuem Tab öffnen“ or the way to the page that is the next step. Same sizes and
 * variants as Button, except „danger“: what is final is never a mere link.
 */
export function buttonLook({ variant = 'secondary', size = 'md' }: { variant?: Exclude<Variant, 'danger'>; size?: Size } = {}): string {
  return cx('inline-flex items-center justify-center gap-2 rounded-control no-underline transition-colors', linkVariants[variant], sizes[size])
}

/** A button that reads like a link, for actions that do not navigate. */
export function TextButton({ type = 'button', className, ...props }: ComponentProps<'button'>) {
  return (
    <button
      type={type}
      className={cx(
        'rounded text-left text-accent underline underline-offset-[3px] enabled:hover:text-accent-hover disabled:opacity-55',
        className,
      )}
      {...props}
    />
  )
}
