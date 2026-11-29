import { RouterProvider } from '@tanstack/react-router'
import { useMemo } from 'react'
import type { CurrentUser } from './api/auth.ts'
import { queryClient } from './api/queries.ts'
import { createAppRouter } from './app/router.tsx'
import { useSession } from './auth/session.tsx'
import { AuthCard } from './components/AuthCard.tsx'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage.tsx'
import { LoginPage } from './pages/LoginPage.tsx'
import { SecondFactorSetupPage } from './pages/SecondFactorSetupPage.tsx'
import { SetPasswordPage } from './pages/SetPasswordPage.tsx'
import { paths, usePath } from './routing.ts'
import { Button } from './ui/Button.tsx'
import { Loading, Notice } from './ui/Feedback.tsx'

/**
 * Decides by the session what is shown at all. Without a complete session there are only the
 * few pages around signing in; the application itself, with its own router, exists only for
 * a signed-in person.
 */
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
        <main className="grid min-h-dvh place-items-center" aria-busy="true">
          <Loading />
        </main>
      )
    case 'unavailable':
      return (
        <AuthCard title="Nicht erreichbar">
          <Notice kind="error">{session.message}</Notice>
          <Button variant="primary" onClick={retry}>
            Erneut versuchen
          </Button>
        </AuthCard>
      )
    case 'signedOut':
      return path === paths.forgotPassword ? <ForgotPasswordPage /> : <LoginPage />
    case 'setupRequired':
      return <SecondFactorSetupPage user={session.user} />
    case 'signedIn':
      return <SignedIn user={session.user} />
  }
}

function SignedIn({ user }: { user: CurrentUser }) {
  // One router per signed-in person; another person gets a fresh one without remembered pages.
  const router = useMemo(() => createAppRouter({ user, queryClient }), [user])
  return <RouterProvider router={router} />
}
