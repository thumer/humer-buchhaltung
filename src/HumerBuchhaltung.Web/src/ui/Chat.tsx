import type { ReactNode } from 'react'
import { cx } from './cx.ts'

/**
 * One message of a conversation: a line with who and when above, the text in a bubble below. What a person wrote stands
 * on the right on the accent's soft colour; what came back stands on the left on the surface. `leise` is for a calm
 * sentence instead of an answer (not reachable, limit reached). Line breaks of the text are kept.
 */
export function ChatBubble({
  seite,
  kopf,
  leise = false,
  children,
  danach,
}: {
  seite: 'links' | 'rechts'
  kopf: ReactNode
  leise?: boolean
  children: ReactNode
  /** What belongs below the bubble: cards, a quiet line. */
  danach?: ReactNode
}) {
  // One column that cannot grow past the thread: a long cited name is cut inside the bubble instead of widening the page.
  return (
    <li className={cx('grid grid-cols-[minmax(0,1fr)] gap-2', seite === 'rechts' ? 'justify-items-end' : 'justify-items-start')}>
      <p className="text-xs text-ink-muted">{kopf}</p>
      <div
        className={cx(
          'max-w-[min(42rem,100%)] rounded-card px-4 py-3 whitespace-pre-wrap [overflow-wrap:anywhere]',
          seite === 'rechts' ? 'bg-accent-soft text-ink' : 'border border-line bg-surface',
          leise && 'text-ink-muted',
        )}
      >
        {children}
      </div>
      {danach}
    </li>
  )
}

/** The look of a small link inside running text that names a record, such as a cited Buchung. */
export function chipLook(): string {
  return 'mx-0.5 inline-flex max-w-full items-baseline gap-1 rounded-control border border-line bg-sunken px-1.5 py-0.5 text-sm no-underline hover:border-accent'
}

/** „Denkt nach …“ with what happens right now, announced politely to screen readers. Empty while nothing runs. */
export function Thinking({ children }: { children?: ReactNode }) {
  return (
    <div aria-live="polite" className="min-h-6 text-sm text-ink-muted">
      {children ? (
        <span className="inline-flex items-center gap-2">
          <span aria-hidden="true" className="size-2 animate-pulse rounded-full bg-accent" />
          {children}
        </span>
      ) : null}
    </div>
  )
}
