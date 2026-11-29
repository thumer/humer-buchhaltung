import { useState, type FormEvent } from 'react'
import { setPassword } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { paths } from '../routing.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, PasswordField } from '../ui/Field.tsx'

const minimumLength = 10

interface LinkData {
  email: string
  token: string
  /** The link of an invitation: the first password of a new account, with nothing to reset yet. */
  firstPassword: boolean
}

/**
 * Reads address and token from the URL fragment and removes them from the address bar,
 * so that the token does not stay in the browser history. The fragment is never sent to the server.
 */
function takeLinkData(): LinkData | null {
  const fragment = new URLSearchParams(window.location.hash.replace(/^#/, ''))
  const email = fragment.get('email')
  const token = fragment.get('token')
  if (!email || !token) return null
  window.history.replaceState(null, '', window.location.pathname)
  return { email, token, firstPassword: fragment.get('neu') === '1' }
}

export function SetPasswordPage() {
  const [link] = useState(takeLinkData)
  const [password, setPasswordValue] = useState('')
  const [repeat, setRepeat] = useState('')
  const [resetSecondFactor, setResetSecondFactor] = useState(false)
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [passwordError, setPasswordError] = useState<string | undefined>()

  if (!link) {
    return (
      <AuthCard title="Link unvollständig">
        <Notice kind="error">
          Dieser Link enthält keine gültigen Angaben. Bitte den Link aus der E-Mail vollständig öffnen oder einen neuen
          anfordern.
        </Notice>
        <p className="text-[0.9375rem]">
          <AppLink to={paths.forgotPassword}>Neuen Link anfordern</AppLink>
        </p>
      </AuthCard>
    )
  }

  if (done) {
    return (
      <AuthCard title="Passwort gespeichert">
        <Notice kind="success">
          Das neue Passwort gilt ab sofort.
          {resetSecondFactor ? ' Bei der nächsten Anmeldung wird die Authenticator-App neu eingerichtet.' : null}
        </Notice>
        <p className="text-[0.9375rem]">
          <AppLink to={paths.home}>Zur Anmeldung</AppLink>
        </p>
      </AuthCard>
    )
  }

  const missing = minimumLength - password.length
  const mismatch = repeat.length > 0 && repeat !== password

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!link) return
    setBusy(true)
    setError(null)
    setPasswordError(undefined)
    try {
      await setPassword(link.email, link.token, password, resetSecondFactor)
      setDone(true)
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['newPassword']?.[0] : undefined
      if (fieldMessage) {
        setPasswordError(fieldMessage)
      } else {
        setError(failure instanceof Error ? failure.message : 'Das Passwort konnte nicht gespeichert werden.')
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthCard title="Neues Passwort" lead={<>Für den Zugang <strong>{link.email}</strong>.</>}>
      <form onSubmit={submit} noValidate className="grid gap-4">
        {/* Lets password managers store the new password under the right account. */}
        <input type="text" value={link.email} autoComplete="username" readOnly hidden />

        <PasswordField
          label="Neues Passwort"
          value={password}
          onChange={(event) => setPasswordValue(event.target.value)}
          autoComplete="new-password"
          hint={
            password.length > 0 && missing > 0
              ? `Noch ${missing} Zeichen.`
              : `Mindestens ${minimumLength} Zeichen. Ein Satz aus mehreren Wörtern ist gut merkbar und sicher.`
          }
          error={passwordError}
          autoFocus
          required
        />
        <PasswordField
          label="Passwort wiederholen"
          value={repeat}
          onChange={(event) => setRepeat(event.target.value)}
          autoComplete="new-password"
          error={mismatch ? 'Die beiden Eingaben stimmen nicht überein.' : undefined}
          required
        />

        {link.firstPassword ? null : (
          <CheckField
            label="Ich habe mein Handy nicht mehr: auch den zweiten Faktor zurücksetzen"
            hint="Entfernt Authenticator-App, Wiederherstellungscodes und Passkeys dieses Zugangs. Bei der nächsten Anmeldung wird die Authenticator-App neu eingerichtet."
            checked={resetSecondFactor}
            onChange={(event) => setResetSecondFactor(event.target.checked)}
          />
        )}

        {error ? (
          <Notice kind="error">
            {error} <AppLink to={paths.forgotPassword}>Neuen Link anfordern</AppLink>
          </Notice>
        ) : null}

        <Button type="submit" variant="primary" disabled={busy || missing > 0 || repeat !== password}>
          {busy ? 'Wird gespeichert …' : 'Passwort speichern'}
        </Button>
      </form>
    </AuthCard>
  )
}
