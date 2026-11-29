import { useState, type ReactNode } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { useSession } from '../auth/session.tsx'
import { paths, usePath } from '../routing.ts'
import { AppLink } from './AuthCard.tsx'

/** Frame of the signed-in application: brand, navigation, user and sign-out. Replaced with the design system (S0-8). */
export function Shell({ user, children }: { user: CurrentUser; children: ReactNode }) {
  const { signOut } = useSession()
  const path = usePath()
  const [leaving, setLeaving] = useState(false)

  return (
    <div className="shell">
      <header className="shell-header">
        <span className="shell-brand">
          <AppLink to={paths.home}>Humer Buchhaltung</AppLink>
        </span>

        <nav className="shell-nav" aria-label="Bereiche">
          {user.isAdmin ? (
            <>
              <span aria-current={path === paths.users ? 'page' : undefined}>
                <AppLink to={paths.users}>Benutzer</AppLink>
              </span>
              <span aria-current={path === paths.mandantenAdmin ? 'page' : undefined}>
                <AppLink to={paths.mandantenAdmin}>Mandanten</AppLink>
              </span>
              <span aria-current={path === paths.adminAudit ? 'page' : undefined}>
                <AppLink to={paths.adminAudit}>Protokoll</AppLink>
              </span>
            </>
          ) : null}
          <span aria-current={path === paths.account ? 'page' : undefined}>
            <AppLink to={paths.account}>Mein Zugang</AppLink>
          </span>
        </nav>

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

      <main className="shell-main">{children}</main>
    </div>
  )
}
