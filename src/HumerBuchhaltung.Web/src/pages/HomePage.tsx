import type { CurrentUser } from '../api/auth.ts'
import { Shell } from '../components/Shell.tsx'

/** Placeholder start page. The real one follows with the design system (S0-8). */
export function HomePage({ user }: { user: CurrentUser }) {
  return (
    <Shell user={user}>
      <h1>Guten Tag{user.displayName ? `, ${user.displayName}` : ''}</h1>
      <p className="lead">
        Die Anmeldung funktioniert. Mandanten, Belege und Auswertungen folgen mit den nächsten Arbeitspaketen.
      </p>
    </Shell>
  )
}
