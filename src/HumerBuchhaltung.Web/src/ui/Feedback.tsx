import type { ReactNode } from 'react'
import { cx } from './cx.ts'

type NoticeKind = 'error' | 'success' | 'warning' | 'info'

const noticeKinds: Record<NoticeKind, string> = {
  error: 'bg-danger-soft text-danger',
  success: 'bg-accent-soft text-ink',
  warning: 'bg-warning-soft text-ink',
  info: 'bg-sunken text-ink',
}

/**
 * A message in the flow of the page. Errors are announced at once, everything else politely.
 * A `div`, not a `p`: the message may be a list of several points.
 */
export function Notice({ kind = 'info', className, children }: { kind?: NoticeKind; className?: string; children: ReactNode }) {
  return (
    <div
      role={kind === 'error' ? 'alert' : 'status'}
      className={cx('rounded-control px-3.5 py-3 [overflow-wrap:anywhere]', noticeKinds[kind], className)}
    >
      {children}
    </div>
  )
}

type Tone = 'neutral' | 'accent' | 'warning' | 'danger'

const tones: Record<Tone, string> = {
  neutral: 'border-line bg-sunken text-ink-muted',
  accent: 'border-transparent bg-accent-soft text-accent',
  warning: 'border-transparent bg-warning-soft text-warning',
  danger: 'border-transparent bg-danger-soft text-danger',
}

/** A short state next to a name: "Eingeladen", "Gemeldet". */
export function Badge({ tone = 'neutral', children }: { tone?: Tone; children: ReactNode }) {
  return (
    <span className={cx('inline-block rounded-full border px-2.5 py-0.5 text-[0.8125rem] font-semibold whitespace-nowrap', tones[tone])}>
      {children}
    </span>
  )
}

/** Shown while something loads. */
export function Loading({ children = 'Einen Moment …', className }: { children?: ReactNode; className?: string }) {
  return (
    <p role="status" className={cx('text-ink-muted', className)}>
      {children}
    </p>
  )
}

/** For a list with nothing in it yet: says so and offers the next step. */
export function EmptyState({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="rounded-card border border-dashed border-line-strong px-5 py-8 text-center">
      <p className="font-semibold">{title}</p>
      {children ? <p className="mx-auto mt-1 max-w-prose text-ink-muted">{children}</p> : null}
      {action ? <div className="mt-4 flex justify-center">{action}</div> : null}
    </div>
  )
}
