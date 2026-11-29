import QRCode from 'qrcode'
import { useEffect, useState, type FormEvent } from 'react'
import { enableSecondFactor, getSecondFactorSetup, type CurrentUser, type SecondFactorSetup } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { useSession } from '../auth/session.tsx'
import { AuthCard } from '../components/AuthCard.tsx'
import { Button, TextButton } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, TextField } from '../ui/Field.tsx'

/**
 * Shown after the first sign-in: nobody sees any data before an authenticator app is connected.
 * Step 1 connects the app, step 2 hands out the recovery codes.
 */
export function SecondFactorSetupPage({ user }: { user: CurrentUser }) {
  const { established, signOut } = useSession()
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
    // Demo mode signs everyone in completely, so this step only ever happens in real operation.
    return <RecoveryCodesStep codes={recoveryCodes} onDone={() => established({ user, secondFactorVerified: true, demoMode: false })} />
  }

  if (loadError) {
    return (
      <AuthCard title="Einrichtung nicht möglich">
        <Notice kind="error">{loadError}</Notice>
        <Button variant="primary" onClick={() => void signOut()}>
          Abmelden
        </Button>
      </AuthCard>
    )
  }

  return (
    <AuthCard
      title="Zweiten Faktor einrichten"
      lead="Zum Schutz der Daten braucht jede Anmeldung zusätzlich einen Code vom Handy. Das wird jetzt einmalig eingerichtet."
    >
      <ol className="grid list-decimal gap-3 pl-5">
        <li>Auf dem Handy eine Authenticator-App öffnen, zum Beispiel Microsoft Authenticator oder Google Authenticator.</li>
        <li>
          Dort ein Konto hinzufügen und diesen QR-Code scannen.
          <div className="my-3 grid min-h-[220px] place-items-center">
            {qrCode ? (
              // A QR code must stay dark on light to be scannable, also in dark mode.
              <img src={qrCode} width={220} height={220} alt="QR-Code für die Authenticator-App" className="rounded-lg bg-white p-2" />
            ) : (
              <Loading>QR-Code wird erzeugt …</Loading>
            )}
          </div>
          {setup ? (
            showKey ? (
              <p className="text-[0.9375rem]">
                Schlüssel zum Eintippen: <code>{setup.sharedKey}</code>
              </p>
            ) : (
              <TextButton className="text-[0.9375rem]" onClick={() => setShowKey(true)}>
                Scannen geht nicht? Schlüssel anzeigen
              </TextButton>
            )
          ) : null}
        </li>
        <li>Den sechsstelligen Code eingeben, den die App jetzt anzeigt.</li>
      </ol>

      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="Code aus der App"
          className="text-center text-2xl tracking-[0.3em] tabular-nums"
          value={code}
          onChange={(event) => setCode(event.target.value)}
          autoComplete="one-time-code"
          inputMode="numeric"
          maxLength={7}
          required
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <Button type="submit" variant="primary" disabled={busy || !setup || code.replace(/\s/g, '').length !== 6}>
          {busy ? 'Wird geprüft …' : 'Bestätigen'}
        </Button>
      </form>

      <p className="text-[0.9375rem]">
        <TextButton onClick={() => void signOut()}>Abbrechen und abmelden</TextButton>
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
      <ul aria-label="Wiederherstellungscodes" className="grid grid-cols-2 gap-x-4 gap-y-2 rounded-control border border-line bg-sunken p-4 text-center">
        {codes.map((code) => (
          <li key={code}>
            <code>{code}</code>
          </li>
        ))}
      </ul>

      <div className="no-print flex gap-2">
        <Button onClick={() => void copy()}>{copied ? 'Kopiert' : 'Kopieren'}</Button>
        <Button onClick={() => window.print()}>Drucken</Button>
      </div>

      <Notice kind="warning">
        Die Codes werden nur jetzt angezeigt. Bitte ausdrucken oder im Passwort-Manager ablegen, nicht am Handy selbst.
      </Notice>

      <div className="no-print grid gap-5">
        <CheckField label="Ich habe die Codes sicher aufbewahrt." checked={confirmed} onChange={(event) => setConfirmed(event.target.checked)} />
        <Button variant="primary" disabled={!confirmed} onClick={onDone}>
          Weiter zur Anwendung
        </Button>
      </div>
    </AuthCard>
  )
}
