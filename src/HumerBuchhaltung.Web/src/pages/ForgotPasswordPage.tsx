import { useId, useState, type FormEvent } from 'react'
import { requestPasswordLink } from '../api/auth.ts'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { paths } from '../routing.ts'

export function ForgotPasswordPage() {
  const emailId = useId()
  const [email, setEmail] = useState('')
  const [busy, setBusy] = useState(false)
  const [sentTo, setSentTo] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await requestPasswordLink(email)
      setSentTo(email)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Der Link konnte nicht angefordert werden.')
    } finally {
      setBusy(false)
    }
  }

  if (sentTo) {
    return (
      <AuthCard title="Link ist unterwegs">
        <p className="notice notice-success" role="status">
          Falls es zu <strong>{sentTo}</strong> einen Zugang gibt, ist jetzt eine E-Mail mit einem Link unterwegs.
          Der Link gilt 24 Stunden und nur einmal.
        </p>
        <p className="lead">Kommt keine Nachricht an, bitte den Spam-Ordner prüfen und die Adresse kontrollieren.</p>
        <p className="below-form">
          <AppLink to={paths.home}>Zurück zur Anmeldung</AppLink>
        </p>
      </AuthCard>
    )
  }

  return (
    <AuthCard
      title="Passwort festlegen"
      lead="Wir schicken einen Link an die E-Mail-Adresse des Zugangs. Über ihn lässt sich ein neues Passwort festlegen – auch beim ersten Mal."
    >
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

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <button type="submit" className="primary" disabled={busy || !email}>
          {busy ? 'Wird gesendet …' : 'Link senden'}
        </button>
      </form>

      <p className="below-form">
        <AppLink to={paths.home}>Zurück zur Anmeldung</AppLink>
      </p>
    </AuthCard>
  )
}
