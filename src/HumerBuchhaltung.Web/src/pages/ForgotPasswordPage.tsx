import { useState, type FormEvent } from 'react'
import { requestPasswordLink } from '../api/auth.ts'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { paths } from '../routing.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { TextField } from '../ui/Field.tsx'

export function ForgotPasswordPage() {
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
        <Notice kind="success">
          Falls es zu <strong>{sentTo}</strong> einen Zugang gibt, ist jetzt eine E-Mail mit einem Link unterwegs. Der
          Link gilt 24 Stunden und nur einmal.
        </Notice>
        <p className="text-ink-muted">Kommt keine Nachricht an, bitte den Spam-Ordner prüfen und die Adresse kontrollieren.</p>
        <p className="text-[0.9375rem]">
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
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="E-Mail-Adresse"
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
        {error ? <Notice kind="error">{error}</Notice> : null}
        <Button type="submit" variant="primary" disabled={busy || !email}>
          {busy ? 'Wird gesendet …' : 'Link senden'}
        </Button>
      </form>

      <p className="text-[0.9375rem]">
        <AppLink to={paths.home}>Zurück zur Anmeldung</AppLink>
      </p>
    </AuthCard>
  )
}
