import QRCode from 'qrcode'
import { useEffect, useId, useState, type FormEvent } from 'react'
import { enableSecondFactor, getSecondFactorSetup, type CurrentUser, type SecondFactorSetup } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { useSession } from '../auth/session.tsx'
import { AuthCard } from '../components/AuthCard.tsx'

/**
 * Shown after the first sign-in: nobody sees any data before an authenticator app is connected.
 * Step 1 connects the app, step 2 hands out the recovery codes.
 */
export function SecondFactorSetupPage({ user }: { user: CurrentUser }) {
  const { established, signOut } = useSession()
  const codeId = useId()
  const [setup, setSetup] = useState<SecondFactorSetup | null>(null)
  const [qrCode, setQrCode] = useState<string | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [showKey, setShowKey] = useState(false)
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    getSecondFactorSetup(abort.signal)
      .then(async (data) => {
        const image = await QRCode.toDataURL(data.authenticatorUri, { margin: 1, width: 220 })
        if (abort.signal.aborted) return
        setSetup(data)
        setQrCode(image)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setLoadError(failure instanceof Error ? failure.message : 'Die Einrichtung konnte nicht geladen werden.')
      })
    return () => abort.abort()
  }, [])

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const result = await enableSecondFactor(code)
      setRecoveryCodes(result.codes)
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['code']?.[0] : undefined
      setError(fieldMessage ?? (failure instanceof Error ? failure.message : 'Der Code konnte nicht geprüft werden.'))
      setCode('')
    } finally {
      setBusy(false)
    }
  }

  if (recoveryCodes) {
    return <RecoveryCodesStep codes={recoveryCodes} onDone={() => established({ user, secondFactorVerified: true })} />
  }

  if (loadError) {
    return (
      <AuthCard title="Einrichtung nicht möglich">
        <p className="notice notice-error" role="alert">
          {loadError}
        </p>
        <button type="button" className="primary" onClick={() => void signOut()}>
          Abmelden
        </button>
      </AuthCard>
    )
  }

  return (
    <AuthCard
      title="Zweiten Faktor einrichten"
      lead="Zum Schutz der Daten braucht jede Anmeldung zusätzlich einen Code vom Handy. Das wird jetzt einmalig eingerichtet."
    >
      <ol className="steps">
        <li>
          Auf dem Handy eine Authenticator-App öffnen, zum Beispiel Microsoft Authenticator oder Google Authenticator.
        </li>
        <li>
          Dort ein Konto hinzufügen und diesen QR-Code scannen.
          <div className="qr">
            {qrCode ? (
              <img src={qrCode} width={220} height={220} alt="QR-Code für die Authenticator-App" />
            ) : (
              <p className="status" role="status">
                QR-Code wird erzeugt …
              </p>
            )}
          </div>
          {setup ? (
            showKey ? (
              <p className="manual-key">
                Schlüssel zum Eintippen: <code>{setup.sharedKey}</code>
              </p>
            ) : (
              <button type="button" className="link" onClick={() => setShowKey(true)}>
                Scannen geht nicht? Schlüssel anzeigen
              </button>
            )
          ) : null}
        </li>
        <li>Den sechsstelligen Code eingeben, den die App jetzt anzeigt.</li>
      </ol>

      <form onSubmit={submit} noValidate>
        <div className="field">
          <label htmlFor={codeId}>Code aus der App</label>
          <input
            id={codeId}
            className="code-input"
            type="text"
            value={code}
            onChange={(event) => setCode(event.target.value)}
            autoComplete="one-time-code"
            inputMode="numeric"
            maxLength={7}
            required
          />
        </div>

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <button type="submit" className="primary" disabled={busy || !setup || code.replace(/\s/g, '').length !== 6}>
          {busy ? 'Wird geprüft …' : 'Bestätigen'}
        </button>
      </form>

      <p className="below-form">
        <button type="button" className="link" onClick={() => void signOut()}>
          Abbrechen und abmelden
        </button>
      </p>
    </AuthCard>
  )
}

function RecoveryCodesStep({ codes, onDone }: { codes: string[]; onDone: () => void }) {
  const [confirmed, setConfirmed] = useState(false)
  const [copied, setCopied] = useState(false)

  async function copy() {
    try {
      await navigator.clipboard.writeText(codes.join('\n'))
      setCopied(true)
    } catch {
      setCopied(false)
    }
  }

  return (
    <AuthCard
      title="Wiederherstellungscodes"
      lead="Der zweite Faktor ist eingerichtet. Diese Codes helfen, wenn das Handy verloren geht oder getauscht wird: Jeder Code ersetzt einmal den Code aus der App."
    >
      <ul className="recovery-codes" aria-label="Wiederherstellungscodes">
        {codes.map((code) => (
          <li key={code}>
            <code>{code}</code>
          </li>
        ))}
      </ul>

      <div className="button-row">
        <button type="button" className="quiet" onClick={() => void copy()}>
          {copied ? 'Kopiert' : 'Kopieren'}
        </button>
        <button type="button" className="quiet" onClick={() => window.print()}>
          Drucken
        </button>
      </div>

      <p className="notice notice-warning">
        Die Codes werden nur jetzt angezeigt. Bitte ausdrucken oder im Passwort-Manager ablegen, nicht am Handy selbst.
      </p>

      <label className="check">
        <input type="checkbox" checked={confirmed} onChange={(event) => setConfirmed(event.target.checked)} />
        <span>Ich habe die Codes sicher aufbewahrt.</span>
      </label>

      <button type="button" className="primary" disabled={!confirmed} onClick={onDone}>
        Weiter zur Anwendung
      </button>
    </AuthCard>
  )
}
