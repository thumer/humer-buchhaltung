import { useId, useState, type FormEvent } from 'react'
import { login } from '../api/auth.ts'
import { useSession } from '../auth/session.tsx'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { PasswordField } from '../components/PasswordField.tsx'
import { paths } from '../routing.ts'

export function LoginPage() {
  const { signedIn } = useSession()
  const emailId = useId()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      signedIn(await login(email, password, rememberMe))
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Die Anmeldung ist fehlgeschlagen.')
      setBusy(false)
    }
  }

  return (
    <AuthCard title="Anmelden">
      <form onSubmit={submit} noValidate>
        <div className="field">
          <label htmlFor={emailId}>E-Mail-Adresse</label>
          <input
            id={emailId}
            type="email"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            autoComplete="username"
            inputMode="email"
            autoCapitalize="none"
            spellCheck={false}
            autoFocus
            required
          />
        </div>

        <PasswordField label="Passwort" value={password} onChange={setPassword} autoComplete="current-password" />

        <label className="check">
          <input type="checkbox" checked={rememberMe} onChange={(event) => setRememberMe(event.target.checked)} />
          <span>
            Auf diesem Gerät angemeldet bleiben
            <small>30 Tage. Nur auf einem eigenen Gerät verwenden.</small>
          </span>
        </label>

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <button type="submit" className="primary" disabled={busy || !email || !password}>
          {busy ? 'Anmeldung läuft …' : 'Anmelden'}
        </button>
      </form>

      <p className="below-form">
        <AppLink to={paths.forgotPassword}>Passwort vergessen oder noch keines festgelegt?</AppLink>
      </p>
    </AuthCard>
  )
}
