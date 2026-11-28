import type { ReactNode } from 'react'
import { navigate } from '../routing.ts'

/** Centered card used by the pages that are reachable without a session. */
export function AuthCard({ title, lead, children }: { title: string; lead?: ReactNode; children: ReactNode }) {
  return (
    <main className="stage">
      <section className="card" aria-labelledby="card-title">
        <p className="eyebrow">Humer Buchhaltung</p>
        <h1 id="card-title">{title}</h1>
        {lead ? <p className="lead">{lead}</p> : null}
        {children}
      </section>
    </main>
  )
}

/** Link that navigates inside the application without a page reload. */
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
