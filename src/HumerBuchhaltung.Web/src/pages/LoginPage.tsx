import { useState, type FormEvent } from 'react'
import { login, sendLoginCode } from '../api/auth.ts'
import { loginWithPasskey, PasskeyError, passkeysSupported } from '../api/passkeys.ts'
import { useSession } from '../auth/session.tsx'
import { AppLink, AuthCard } from '../components/AuthCard.tsx'
import { paths } from '../routing.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, PasswordField, TextField } from '../ui/Field.tsx'

export function LoginPage() {
  const { established } = useSession()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [codeStep, setCodeStep] = useState(false)
  const [passkeyBusy, setPasskeyBusy] = useState(false)

  async function signInWithPasskey() {
    setPasskeyBusy(true)
    setError(null)
    try {
      const result = await loginWithPasskey(rememberMe)
      if (result.session) {
        established(result.session)
        return
      }
    } catch (failure) {
      // Closing the browser's dialog is a decision, not an error worth a red box.
      if (!(failure instanceof PasskeyError && failure.cancelled)) {
        setError(failure instanceof Error ? failure.message : 'Die Anmeldung mit Passkey ist fehlgeschlagen.')
      }
    }
    setPasskeyBusy(false)
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const result = await login(email, password, rememberMe)
      if (result.next === 'Code' || !result.session) {
        setCodeStep(true)
        setBusy(false)
      } else {
        established(result.session)
      }
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Die Anmeldung ist fehlgeschlagen.')
      setBusy(false)
    }
  }

  if (codeStep) {
    return (
      <CodeStep
        rememberMe={rememberMe}
        onBack={() => {
          setCodeStep(false)
          setPassword('')
        }}
      />
    )
  }

  return (
    <AuthCard title="Anmelden">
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
        <PasswordField
          label="Passwort"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="current-password"
          required
        />
        <CheckField
          label="Auf diesem Gerät angemeldet bleiben"
          hint="30 Tage. Nur auf einem eigenen Gerät verwenden."
          checked={rememberMe}
          onChange={(event) => setRememberMe(event.target.checked)}
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <Button type="submit" variant="primary" disabled={busy || passkeyBusy || !email || !password}>
          {busy ? 'Anmeldung läuft …' : 'Weiter'}
        </Button>
      </form>

      {passkeysSupported() ? (
        <div className="grid gap-3 border-t border-line pt-5">
          <Button disabled={busy || passkeyBusy} onClick={() => void signInWithPasskey()}>
            {passkeyBusy ? 'Auf das Gerät warten …' : 'Mit Passkey anmelden'}
          </Button>
          <p className="text-sm text-ink-muted">
            Ohne Passwort und Code, mit Fingerabdruck, Gesicht oder Geräte-PIN. Ein Passkey wird nach der ersten
            Anmeldung unter „Mein Zugang“ eingerichtet.
          </p>
        </div>
      ) : null}

      <p className="text-[0.9375rem]">
        <AppLink to={paths.forgotPassword}>Passwort vergessen oder noch keines festgelegt?</AppLink>
      </p>
    </AuthCard>
  )
}

/** Second sign-in step: the code of the authenticator app, or a recovery code when the phone is not at hand. */
function CodeStep({ rememberMe, onBack }: { rememberMe: boolean; onBack: () => void }) {
  const { established } = useSession()
  const [code, setCode] = useState('')
  const [useRecoveryCode, setUseRecoveryCode] = useState(false)
  const [rememberDevice, setRememberDevice] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const result = await sendLoginCode({ code, useRecoveryCode, rememberMe, rememberDevice })
      if (result.session) {
        established(result.session)
      }
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Der Code konnte nicht geprüft werden.')
      setCode('')
      setBusy(false)
    }
  }

  const complete = useRecoveryCode ? code.trim().length >= 8 : code.replace(/\s/g, '').length === 6

  return (
    <AuthCard
      title={useRecoveryCode ? 'Wiederherstellungscode' : 'Code eingeben'}
      lead={
        useRecoveryCode
          ? 'Einen der Codes eingeben, die beim Einrichten angezeigt wurden. Jeder Code gilt nur einmal.'
          : 'Den sechsstelligen Code aus der Authenticator-App eingeben.'
      }
    >
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          // Remount when switching the kind of code, so that autofocus and attributes apply freshly.
          key={useRecoveryCode ? 'recovery' : 'app'}
          label={useRecoveryCode ? 'Wiederherstellungscode' : 'Code'}
          className={useRecoveryCode ? undefined : 'text-center text-2xl tracking-[0.3em] tabular-nums'}
          value={code}
          onChange={(event) => setCode(event.target.value)}
          autoComplete={useRecoveryCode ? 'off' : 'one-time-code'}
          inputMode={useRecoveryCode ? 'text' : 'numeric'}
          maxLength={useRecoveryCode ? 24 : 7}
          autoCapitalize="characters"
          spellCheck={false}
          autoFocus
          required
        />

        {useRecoveryCode ? null : (
          <CheckField
            label="Diesem Gerät vertrauen"
            hint="30 Tage lang wird hier nicht mehr nach dem Code gefragt."
            checked={rememberDevice}
            onChange={(event) => setRememberDevice(event.target.checked)}
          />
        )}

        {error ? <Notice kind="error">{error}</Notice> : null}
        <Button type="submit" variant="primary" disabled={busy || !complete}>
          {busy ? 'Wird geprüft …' : 'Anmelden'}
        </Button>
      </form>

      <p className="flex flex-wrap justify-between gap-x-4 gap-y-2 text-[0.9375rem]">
        <TextButton
          onClick={() => {
            setUseRecoveryCode((current) => !current)
            setCode('')
            setError(null)
          }}
        >
          {useRecoveryCode ? 'Code aus der App verwenden' : 'Handy nicht zur Hand? Wiederherstellungscode verwenden'}
        </TextButton>
        <TextButton onClick={onBack}>Zurück</TextButton>
      </p>
    </AuthCard>
  )
}
