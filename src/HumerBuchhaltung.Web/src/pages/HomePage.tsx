import { useState } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { useSession } from '../auth/session.tsx'

/** Frame of the signed-in application. The real start page follows with the design system (S0-8). */
export function HomePage({ user }: { user: CurrentUser }) {
  const { signOut } = useSession()
  const [leaving, setLeaving] = useState(false)

  return (
    <div className="shell">
      <header className="shell-header">
        <span className="shell-brand">Humer Buchhaltung</span>
        <div className="shell-user">
          <span className="shell-user-name" title={user.email}>
            {user.displayName || user.email}
          </span>
          <button
            type="button"
            className="quiet"
            disabled={leaving}
            onClick={() => {
              setLeaving(true)
              void signOut()
            }}
          >
            {leaving ? 'Abmelden …' : 'Abmelden'}
          </button>
        </div>
      </header>

      <main className="shell-main">
        <h1>Guten Tag{user.displayName ? `, ${user.displayName}` : ''}</h1>
        <p className="lead">
          Die Anmeldung funktioniert. Mandanten, Belege und Auswertungen folgen mit den nächsten Arbeitspaketen.
        </p>
      </main>
    </div>
  )
}
