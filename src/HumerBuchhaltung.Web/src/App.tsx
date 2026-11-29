import type { CurrentUser } from './api/auth.ts'
import { useSession } from './auth/session.tsx'
import { AuthCard } from './components/AuthCard.tsx'
import { AccountPage } from './pages/AccountPage.tsx'
import { AdminAuditPage, MandantAuditPage } from './pages/AuditPages.tsx'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage.tsx'
import { HomePage } from './pages/HomePage.tsx'
import { LoginPage } from './pages/LoginPage.tsx'
import { MandantenAdminPage } from './pages/MandantenAdminPage.tsx'
import { SecondFactorSetupPage } from './pages/SecondFactorSetupPage.tsx'
import { SetPasswordPage } from './pages/SetPasswordPage.tsx'
import { UsersPage } from './pages/UsersPage.tsx'
import { matchMandantAudit, paths, usePath } from './routing.ts'

export function App() {
  const path = usePath()
  const { session, retry } = useSession()

  // Reachable in every state: the link from the e-mail must work whether or not someone is signed in.
  if (path === paths.setPassword) {
    return <SetPasswordPage />
  }

  switch (session.status) {
    case 'loading':
      return (
        <main className="stage" aria-busy="true">
          <p className="status" role="status">
            Einen Moment …
          </p>
        </main>
      )
    case 'unavailable':
      return (
        <AuthCard title="Nicht erreichbar">
          <p className="notice notice-error" role="alert">
            {session.message}
          </p>
          <button type="button" className="primary" onClick={retry}>
            Erneut versuchen
          </button>
        </AuthCard>
      )
    case 'signedOut':
      return path === paths.forgotPassword ? <ForgotPasswordPage /> : <LoginPage />
    case 'setupRequired':
      return <SecondFactorSetupPage user={session.user} />
    case 'signedIn':
      return <SignedIn user={session.user} path={path} />
  }
}

function SignedIn({ user, path }: { user: CurrentUser; path: string }) {
  if (path === paths.account) {
    return <AccountPage user={user} />
  }

  const mandantId = matchMandantAudit(path)
  if (mandantId) {
    return <MandantAuditPage user={user} mandantId={mandantId} />
  }

  // The server refuses the administration to everyone else anyway; this only avoids an empty page.
  if (user.isAdmin) {
    switch (path) {
      case paths.users:
        return <UsersPage user={user} />
      case paths.mandantenAdmin:
        return <MandantenAdminPage user={user} />
      case paths.adminAudit:
        return <AdminAuditPage user={user} />
    }
  }

  return <HomePage user={user} />
}
