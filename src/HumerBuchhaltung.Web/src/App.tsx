import { useSession } from './auth/session.tsx'
import { AuthCard } from './components/AuthCard.tsx'
import { AccountPage } from './pages/AccountPage.tsx'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage.tsx'
import { HomePage } from './pages/HomePage.tsx'
import { LoginPage } from './pages/LoginPage.tsx'
import { SecondFactorSetupPage } from './pages/SecondFactorSetupPage.tsx'
import { SetPasswordPage } from './pages/SetPasswordPage.tsx'
import { UsersPage } from './pages/UsersPage.tsx'
import { paths, usePath } from './routing.ts'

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
      if (path === paths.account) {
        return <AccountPage user={session.user} />
      }

      // The server refuses these requests for everyone else anyway; this only avoids an empty page.
      return path === paths.users && session.user.isAdmin ? (
        <UsersPage user={session.user} />
      ) : (
        <HomePage user={session.user} />
      )
  }
}
