import type { ReactNode } from 'react'
import { navigate } from '../routing.ts'

/** Centered card used by the pages that are reachable without a session. */
export function AuthCard({ title, lead, children }: { title: string; lead?: ReactNode; children: ReactNode }) {
  return (
    <main className="grid min-h-dvh place-items-center px-4 py-6">
      <section aria-labelledby="card-title" className="w-full max-w-md rounded-card border border-line bg-surface p-6 sm:p-8">
        <p className="text-[0.8125rem] font-semibold tracking-[0.08em] text-accent uppercase">Humer Buchhaltung</p>
        <h1 id="card-title" className="mt-1">
          {title}
        </h1>
        {lead ? <p className="mt-3 text-ink-muted">{lead}</p> : null}
        <div className="mt-6 grid gap-5">{children}</div>
      </section>
    </main>
  )
}

/** Link between the pages that are reachable without a session; navigates without a page reload. */
export function AppLink({ to, children }: { to: string; children: ReactNode }) {
  return (
    <a
      href={to}
      onClick={(event) => {
        // Let the browser handle "open in new tab" and similar.
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.button !== 0) return
        event.preventDefault()
        navigate(to)
      }}
    >
      {children}
    </a>
  )
}
