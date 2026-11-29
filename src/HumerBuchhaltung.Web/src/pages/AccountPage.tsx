import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRouteContext } from '@tanstack/react-router'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import { addPasskey, PasskeyError, passkeysSupported, removePasskey, type Passkey } from '../api/passkeys.ts'
import { errorText, keys, passkeysQuery } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { PasswordField, TextField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { PageHeader, Row, RowList, RowTitle, Section } from '../ui/Layout.tsx'

/** The signed-in person's own account: who they are and how they sign in. */
export function AccountPage() {
  const { user } = useRouteContext({ from: '__root__' })
  const queryClient = useQueryClient()
  const { data: passkeys, isPending, error, refetch } = useQuery(passkeysQuery)
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<Passkey | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const supported = passkeysSupported()

  function done(text: string) {
    void queryClient.invalidateQueries({ queryKey: keys.passkeys })
    setNotice(text)
    setAdding(false)
    setRemoving(null)
  }

  return (
    <>
      <PageHeader title="Mein Zugang" lead={`${user.displayName} · ${user.email}`} />

      <Section
        title="Passkeys"
        lead="Mit einem Passkey gelingt die Anmeldung mit Fingerabdruck, Gesicht oder der PIN des Geräts – ohne Passwort und ohne Code aus der App. Passwort und Authenticator-App bleiben als Ersatz erhalten."
        actions={
          supported ? (
            <Button variant="primary" onClick={() => setAdding(true)}>
              Passkey hinzufügen
            </Button>
          ) : null
        }
      >
        <div className="grid gap-4">
          {supported ? null : (
            <Notice kind="warning">
              Dieser Browser unterstützt keine Passkeys. Mit einem aktuellen Browser lässt sich hier einer hinzufügen.
            </Notice>
          )}
          {notice ? <Notice kind="success">{notice}</Notice> : null}

          {isPending ? (
            <Loading>Passkeys werden geladen …</Loading>
          ) : error ? (
            <div className="grid justify-items-start gap-3">
              <Notice kind="error">{errorText(error)}</Notice>
              <Button onClick={() => void refetch()}>Erneut versuchen</Button>
            </div>
          ) : passkeys.length === 0 ? (
            <EmptyState title="Noch kein Passkey eingerichtet" />
          ) : (
            <RowList>
              {passkeys.map((passkey) => (
                <Row key={passkey.id}>
                  <RowTitle title={passkey.name} sub={`Hinzugefügt am ${formatDate(passkey.createdAt.slice(0, 10))}`} />
                  <Button size="sm" onClick={() => setRemoving(passkey)}>
                    Entfernen
                  </Button>
                </Row>
              ))}
            </RowList>
          )}
        </div>
      </Section>

      {adding ? (
        <AddPasskeyDialog
          onClose={() => setAdding(false)}
          onDone={(passkey) => done(`Passkey „${passkey.name}“ hinzugefügt. Er steht ab sofort auf der Anmeldeseite zur Verfügung.`)}
        />
      ) : null}
      {removing ? (
        <RemovePasskeyDialog passkey={removing} onClose={() => setRemoving(null)} onDone={() => done(`Passkey „${removing.name}“ entfernt.`)} />
      ) : null}
    </>
  )
}

function AddPasskeyDialog({ onClose, onDone }: { onClose: () => void; onDone: (passkey: Passkey) => void }) {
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
        setError(errorText(failure, 'Der Passkey konnte nicht angelegt werden.'))
      }
      setBusy(false)
    }
  }

  return (
    <Dialog
      title="Passkey hinzufügen"
      description="Nach „Weiter“ fragt das Gerät nach Fingerabdruck, Gesicht oder PIN und legt den Passkey an."
      onClose={onClose}
    >
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="Bezeichnung"
          value={name}
          onChange={(event) => setName(event.target.value)}
          autoComplete="off"
          maxLength={60}
          placeholder="z. B. Handy oder Laptop"
          hint="Hilft später zu erkennen, auf welchem Gerät der Passkey liegt."
          autoFocus
          required
        />
        <PasswordField
          label="Passwort zur Bestätigung"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="current-password"
          error={passwordError}
          required
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !name.trim() || !password}>
            {busy ? 'Auf das Gerät warten …' : 'Weiter'}
          </Button>
        </DialogActions>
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
      setError(errorText(failure, 'Der Passkey konnte nicht entfernt werden.'))
      setBusy(false)
    }
  }

  return (
    <Dialog
      title="Passkey entfernen?"
      description={`Mit „${passkey.name}“ ist danach keine Anmeldung mehr möglich. Am Gerät selbst bleibt der Eintrag stehen und kann dort gelöscht werden.`}
      onClose={onClose}
    >
      {error ? <Notice kind="error">{error}</Notice> : null}
      <DialogActions>
        <Button disabled={busy} onClick={onClose}>
          Abbrechen
        </Button>
        <Button variant="danger" disabled={busy} onClick={() => void remove()}>
          {busy ? 'Einen Moment …' : 'Entfernen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
