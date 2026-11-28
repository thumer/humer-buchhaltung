import { useState, type FormEvent } from 'react'
import { setPassword } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { PasswordField } from '../components/PasswordField.tsx'
import { paths } from '../routing.ts'

const minimumLength = 12

interface LinkData {
  email: string
  token: string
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
  return { email, token }
}

export function SetPasswordPage() {
  const [link] = useState(takeLinkData)
  const [password, setPasswordValue] = useState('')
  const [repeat, setRepeat] = useState('')
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [passwordError, setPasswordError] = useState<string | undefined>()

  if (!link) {
    return (
      <AuthCard title="Link unvollständig">
        <p className="notice notice-error" role="alert">
          Dieser Link enthält keine gültigen Angaben. Bitte den Link aus der E-Mail vollständig öffnen oder einen
          neuen anfordern.
        </p>
        <p className="below-form">
          <AppLink to={paths.forgotPassword}>Neuen Link anfordern</AppLink>
        </p>
      </AuthCard>
    )
  }

  if (done) {
    return (
      <AuthCard title="Passwort gespeichert">
        <p className="notice notice-success" role="status">
          Das neue Passwort gilt ab sofort.
        </p>
        <p className="below-form">
          <AppLink to={paths.home}>Zur Anmeldung</AppLink>
        </p>
      </AuthCard>
    )
  }

  const tooShort = password.length > 0 && password.length < minimumLength
  const mismatch = repeat.length > 0 && repeat !== password

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!link) return
    setBusy(true)
    setError(null)
    setPasswordError(undefined)
    try {
      await setPassword(link.email, link.token, password)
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
      <form onSubmit={submit} noValidate>
        {/* Lets password managers store the new password under the right account. */}
        <input type="text" value={link.email} autoComplete="username" readOnly hidden />

        <PasswordField
          label="Neues Passwort"
          value={password}
          onChange={setPasswordValue}
          autoComplete="new-password"
          hint={`Mindestens ${minimumLength} Zeichen. Ein Satz aus mehreren Wörtern ist gut merkbar und sicher.`}
          error={passwordError ?? (tooShort ? `Noch ${minimumLength - password.length} Zeichen.` : undefined)}
          autoFocus
        />
        <PasswordField
          label="Passwort wiederholen"
          value={repeat}
          onChange={setRepeat}
          autoComplete="new-password"
          error={mismatch ? 'Die beiden Eingaben stimmen nicht überein.' : undefined}
        />

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}{' '}
            <AppLink to={paths.forgotPassword}>Neuen Link anfordern</AppLink>
          </p>
        ) : null}

        <button
          type="submit"
          className="primary"
          disabled={busy || password.length < minimumLength || repeat !== password}
        >
          {busy ? 'Wird gespeichert …' : 'Passwort speichern'}
        </button>
      </form>
    </AuthCard>
  )
}
