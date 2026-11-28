import { useEffect, useId, useState, type FormEvent } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import { addPasskey, listPasskeys, PasskeyError, passkeysSupported, removePasskey, type Passkey } from '../api/passkeys.ts'
import { Dialog } from '../components/Dialog.tsx'
import { PasswordField } from '../components/PasswordField.tsx'
import { Shell } from '../components/Shell.tsx'

const dateOnly = new Intl.DateTimeFormat('de-AT', { dateStyle: 'medium' })

function messageOf(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}

/** The signed-in person's own account: who they are and how they sign in. */
export function AccountPage({ user }: { user: CurrentUser }) {
  const [passkeys, setPasskeys] = useState<Passkey[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<Passkey | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const supported = passkeysSupported()

  useEffect(() => {
    const abort = new AbortController()
    listPasskeys(abort.signal)
      .then((list) => {
        setPasskeys(list)
        setLoadError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setLoadError(messageOf(failure, 'Die Passkeys konnten nicht geladen werden.'))
      })
    return () => abort.abort()
  }, [attempt])

  return (
    <Shell user={user}>
      <h1>Mein Zugang</h1>
      <p className="lead">
        {user.displayName} · {user.email}
      </p>

      <section className="panel" aria-labelledby="passkeys-title">
        <div className="page-header">
          <div>
            <h2 id="passkeys-title">Passkeys</h2>
            <p className="lead">
              Mit einem Passkey gelingt die Anmeldung mit Fingerabdruck, Gesicht oder der PIN des Geräts – ohne
              Passwort und ohne Code aus der App. Passwort und Authenticator-App bleiben als Ersatz erhalten.
            </p>
          </div>
          {supported ? (
            <button type="button" className="primary" onClick={() => setAdding(true)}>
              Passkey hinzufügen
            </button>
          ) : null}
        </div>

        {supported ? null : (
          <p className="notice notice-warning">
            Dieser Browser unterstützt keine Passkeys. Mit einem aktuellen Browser lässt sich hier einer hinzufügen.
          </p>
        )}

        {notice ? (
          <p className="notice notice-success page-notice" role="status">
            {notice}
          </p>
        ) : null}

        {loadError ? (
          <div className="page-notice">
            <p className="notice notice-error" role="alert">
              {loadError}
            </p>
            <button type="button" className="quiet" onClick={() => setAttempt((value) => value + 1)}>
              Erneut versuchen
            </button>
          </div>
        ) : passkeys === null ? (
          <p className="status page-notice" role="status">
            Passkeys werden geladen …
          </p>
        ) : passkeys.length === 0 ? (
          <p className="status page-notice">Noch kein Passkey eingerichtet.</p>
        ) : (
          <ul className="user-list">
            {passkeys.map((passkey) => (
              <li key={passkey.id} className="passkey-row">
                <span className="user-main">
                  <span className="user-name">{passkey.name}</span>
                  <span className="user-email">Hinzugefügt am {dateOnly.format(new Date(passkey.createdAt))}</span>
                </span>
                <button type="button" className="quiet" onClick={() => setRemoving(passkey)}>
                  Entfernen
                </button>
              </li>
            ))}
          </ul>
        )}
      </section>

      {adding ? (
        <AddPasskeyDialog
          onClose={() => setAdding(false)}
          onDone={(passkey) => {
            setPasskeys((current) => [...(current ?? []), passkey])
            setNotice(`Passkey „${passkey.name}“ hinzugefügt. Er steht ab sofort auf der Anmeldeseite zur Verfügung.`)
            setAdding(false)
          }}
        />
      ) : null}

      {removing ? (
        <RemovePasskeyDialog
          passkey={removing}
          onClose={() => setRemoving(null)}
          onDone={() => {
            setPasskeys((current) => (current ?? []).filter((entry) => entry.id !== removing.id))
            setNotice(`Passkey „${removing.name}“ entfernt.`)
            setRemoving(null)
          }}
        />
      ) : null}
    </Shell>
  )
}

function AddPasskeyDialog({ onClose, onDone }: { onClose: () => void; onDone: (passkey: Passkey) => void }) {
  const nameId = useId()
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [passwordError, setPasswordError] = useState<string | undefined>(undefined)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setPasswordError(undefined)
    try {
      onDone(await addPasskey(password, name))
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['password']?.[0] : undefined
      if (fieldMessage) {
        setPasswordError(fieldMessage)
        setPassword('')
      } else if (failure instanceof PasskeyError && failure.cancelled) {
        setError(`${failure.message} Mit „Weiter“ lässt es sich erneut versuchen.`)
      } else {
        setError(messageOf(failure, 'Der Passkey konnte nicht angelegt werden.'))
      }
      setBusy(false)
    }
  }

  return (
    <Dialog title="Passkey hinzufügen" onClose={onClose}>
      <p className="lead">
        Nach „Weiter“ fragt das Gerät nach Fingerabdruck, Gesicht oder PIN und legt den Passkey an.
      </p>
      <form onSubmit={submit} noValidate>
        <div className="field">
          <label htmlFor={nameId}>Bezeichnung</label>
          <input
            id={nameId}
            type="text"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoComplete="off"
            maxLength={60}
            placeholder="z. B. Handy oder Laptop"
            aria-describedby={`${nameId}-hint`}
            autoFocus
            required
          />
          <p className="field-hint" id={`${nameId}-hint`}>
            Hilft später zu erkennen, auf welchem Gerät der Passkey liegt.
          </p>
        </div>

        <PasswordField
          label="Passwort zur Bestätigung"
          value={password}
          onChange={setPassword}
          autoComplete="current-password"
          error={passwordError}
        />

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <div className="dialog-actions">
          <button type="button" className="quiet" onClick={onClose}>
            Abbrechen
          </button>
          <button type="submit" className="primary" disabled={busy || !name.trim() || !password}>
            {busy ? 'Auf das Gerät warten …' : 'Weiter'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}

function RemovePasskeyDialog({ passkey, onClose, onDone }: { passkey: Passkey; onClose: () => void; onDone: () => void }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function remove() {
    setBusy(true)
    setError(null)
    try {
      await removePasskey(passkey.id)
      onDone()
    } catch (failure) {
      setError(messageOf(failure, 'Der Passkey konnte nicht entfernt werden.'))
      setBusy(false)
    }
  }

  return (
    <Dialog title="Passkey entfernen?" onClose={onClose}>
      <p className="lead">
        Mit „{passkey.name}“ ist danach keine Anmeldung mehr möglich. Am Gerät selbst bleibt der Eintrag stehen und
        kann dort gelöscht werden.
      </p>
      {error ? (
        <p className="notice notice-error" role="alert">
          {error}
        </p>
      ) : null}
      <div className="dialog-actions">
        <button type="button" className="quiet" disabled={busy} onClick={onClose}>
          Abbrechen
        </button>
        <button type="button" className="primary danger" disabled={busy} onClick={() => void remove()}>
          {busy ? 'Einen Moment …' : 'Entfernen'}
        </button>
      </div>
    </Dialog>
  )
}
