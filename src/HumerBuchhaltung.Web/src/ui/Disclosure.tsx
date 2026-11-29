import { ChevronRight } from 'lucide-react'
import { useId, type ReactNode } from 'react'
import { cx } from './cx.ts'

/**
 * Optional fields or details that stay out of the way until wanted: a quiet button opens them,
 * and while closed a line says what is in there or what applies. Closed content is not
 * rendered, so Tab skips it.
 */
export function Disclosure({
  label,
  summary,
  open,
  onOpenChange,
  children,
}: {
  label: string
  /** While closed: what is set in there, or what applies when nothing is. */
  summary?: ReactNode
  open: boolean
  onOpenChange: (open: boolean) => void
  children: ReactNode
}) {
  const id = useId()
  return (
    <div className="grid gap-3">
      <div>
        <button
          type="button"
          aria-expanded={open}
          aria-controls={id}
          onClick={() => onOpenChange(!open)}
          className="-mx-2 inline-flex min-h-11 items-center gap-1.5 rounded-control px-2 text-left font-semibold text-accent hover:bg-sunken"
        >
          <ChevronRight aria-hidden="true" className={cx('size-4 shrink-0 transition-transform motion-reduce:transition-none', open && 'rotate-90')} />
          {label}
        </button>
        {!open && summary ? <p className="text-sm text-ink-muted">{summary}</p> : null}
      </div>
      {open ? (
        <div id={id} className="grid gap-4">
          {children}
        </div>
      ) : null}
    </div>
  )
}
