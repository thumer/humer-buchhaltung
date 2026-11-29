import { useState, type FormEvent } from 'react'
import { getPasswordLinkOptions, requestPasswordLink } from '../api/auth.ts'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { paths } from '../routing.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { TextField } from '../ui/Field.tsx'

/**
 * Asks for a link to set a password, in two steps: first the address one signs in with, then
 * where the link should go. The stored addresses are shown shortened; the one to use has to be
 * typed out in full, so that only someone who knows it can have a link sent there.
 */
export function ForgotPasswordPage() {
  const [email, setEmail] = useState('')
  const [options, setOptions] = useState<string[] | null>(null)
  const [sendTo, setSendTo] = useState('')
  const [busy, setBusy] = useState(false)
  const [sent, setSent] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function showOptions(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      setOptions((await getPasswordLinkOptions(email)).addresses)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Das hat nicht funktioniert. Bitte erneut versuchen.')
    } finally {
      setBusy(false)
    }
  }

  async function send(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await requestPasswordLink(email, sendTo)
      setSent(true)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Der Link konnte nicht angefordert werden.')
    } finally {
      setBusy(false)
    }
  }

  if (sent) {
    return (
      <AuthCard title="Link ist unterwegs">
        <Notice kind="success">
          Falls <strong>{sendTo.trim()}</strong> zu diesem Zugang gehört, ist jetzt eine E-Mail mit einem Link dorthin unterwegs. Der Link gilt
          24 Stunden und nur einmal.
        </Notice>
        <p className="text-ink-muted">
          Kommt keine Nachricht an, bitte den Spam-Ordner prüfen und kontrollieren, ob die Adresse richtig getippt war.
        </p>
        <p className="text-[0.9375rem]">
          <AppLink to={paths.home}>Zurück zur Anmeldung</AppLink>
        </p>
      </AuthCard>
    )
  }

  if (options) {
    return (
      <AuthCard title="Wohin soll der Link gehen?" lead={<>Für den Zugang <strong>{email.trim()}</strong>.</>}>
        <form onSubmit={send} noValidate className="grid gap-4">
          <div>
            <p className="text-[0.9375rem] font-semibold">{options.length === 1 ? 'Hinterlegte Adresse' : 'Hinterlegte Adressen'}</p>
            <ul className="mt-1.5 grid gap-1">
              {options.map((address) => (
                <li key={address} className="rounded-control bg-sunken px-3 py-2 font-mono text-[0.9375rem] [overflow-wrap:anywhere]">
                  {address}
                </li>
              ))}
            </ul>
          </div>

          <TextField
            label="Adresse vollständig eintippen"
            type="email"
            value={sendTo}
            onChange={(event) => setSendTo(event.target.value)}
            autoComplete="email"
            inputMode="email"
            autoCapitalize="none"
            spellCheck={false}
            hint="Die Adressen sind zum Schutz verkürzt. Der Link geht nur los, wenn die getippte Adresse zu diesem Zugang gehört."
            autoFocus
            required
          />
          {error ? <Notice kind="error">{error}</Notice> : null}
          <Button type="submit" variant="primary" disabled={busy || !sendTo.trim()}>
            {busy ? 'Wird gesendet …' : 'Link senden'}
          </Button>
        </form>

        <p className="text-[0.9375rem]">
          <TextButton
            onClick={() => {
              setOptions(null)
              setSendTo('')
              setError(null)
            }}
          >
            Andere Anmeldeadresse eingeben
          </TextButton>
        </p>
      </AuthCard>
    )
  }

  return (
    <AuthCard
      title="Passwort festlegen"
      lead="Wir schicken einen Link, über den sich ein neues Passwort festlegen lässt – auch beim ersten Mal. Zuerst bitte die Adresse, mit der die Anmeldung erfolgt."
    >
      <form onSubmit={showOptions} noValidate className="grid gap-4">
        <TextField
          label="E-Mail-Adresse des Zugangs"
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
        <Button type="submit" variant="primary" disabled={busy || !email.trim()}>
          {busy ? 'Einen Moment …' : 'Weiter'}
        </Button>
      </form>

      <p className="text-[0.9375rem]">
        <AppLink to={paths.home}>Zurück zur Anmeldung</AppLink>
      </p>
    </AuthCard>
  )
}
