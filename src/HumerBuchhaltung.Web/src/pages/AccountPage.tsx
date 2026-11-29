import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRouteContext } from '@tanstack/react-router'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import { addPasskey, PasskeyError, passkeysSupported, removePasskey, type Passkey } from '../api/passkeys.ts'
import { changePassword, setSecondEmail } from '../api/auth.ts'
import { errorText, keys, passkeysQuery, secondEmailQuery } from '../api/queries.ts'
import { minimumPasswordLength, passwordHint } from '../auth/passwordRules.ts'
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

      <PasswordSection />

      <SecondEmailSection />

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

/** Changing the own password while signed in; the current one confirms it. */
function PasswordSection() {
  const [changing, setChanging] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  return (
    <Section
      title="Passwort"
      lead="Das Passwort lässt sich hier jederzeit ändern. Wer es vergessen hat, legt über „Passwort vergessen“ auf der Anmeldeseite ein neues fest."
      actions={<Button onClick={() => setChanging(true)}>Passwort ändern</Button>}
    >
      {notice ? <Notice kind="success">{notice}</Notice> : null}

      {changing ? (
        <ChangePasswordDialog
          onClose={() => setChanging(false)}
          onDone={() => {
            setNotice('Das neue Passwort gilt ab sofort. Andere Anmeldungen mit diesem Zugang enden innerhalb weniger Minuten.')
            setChanging(false)
          }}
        />
      ) : null}
    </Section>
  )
}

function ChangePasswordDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const { user } = useRouteContext({ from: '__root__' })
  const [current, setCurrent] = useState('')
  const [password, setPassword] = useState('')
  const [repeat, setRepeat] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Readonly<Record<string, readonly string[]>>>({})

  const missing = minimumPasswordLength - password.length
  const mismatch = repeat.length > 0 && repeat !== password

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      await changePassword(current, password)
      onDone()
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
        if (failure.fieldErrors['currentPassword']) setCurrent('')
      } else {
        setError(errorText(failure, 'Das Passwort konnte nicht geändert werden.'))
      }
      setBusy(false)
    }
  }

  return (
    <Dialog title="Passwort ändern" onClose={onClose}>
      <form onSubmit={submit} noValidate className="grid gap-4">
        {/* Lets password managers store the new password under the right account. */}
        <input type="text" value={user.email} autoComplete="username" readOnly hidden />

        <PasswordField
          label="Aktuelles Passwort"
          value={current}
          onChange={(event) => setCurrent(event.target.value)}
          autoComplete="current-password"
          error={fieldErrors['currentPassword']?.[0]}
          autoFocus
          required
        />
        <PasswordField
          label="Neues Passwort"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="new-password"
          hint={password.length > 0 && missing > 0 ? `Noch ${missing} Zeichen.` : passwordHint}
          error={fieldErrors['newPassword']?.[0]}
          required
        />
        <PasswordField
          label="Neues Passwort wiederholen"
          value={repeat}
          onChange={(event) => setRepeat(event.target.value)}
          autoComplete="new-password"
          error={mismatch ? 'Die beiden Eingaben stimmen nicht überein.' : undefined}
          required
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !current || missing > 0 || repeat !== password}>
            {busy ? 'Wird gespeichert …' : 'Passwort ändern'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/**
 * A second address of the same person, for the day the first mailbox is out of reach: the link
 * for setting a password can go there too. Only the person sets it, with the password.
 */
function SecondEmailSection() {
  const queryClient = useQueryClient()
  const { data, isPending, error, refetch } = useQuery(secondEmailQuery)
  const [editing, setEditing] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  return (
    <Section
      title="Zweite E-Mail-Adresse"
      lead="Für den Fall, dass das erste Postfach nicht erreichbar ist: Unter „Passwort vergessen“ kann der Link auch an diese Adresse gehen. Angemeldet wird weiterhin mit der ersten Adresse."
      actions={data ? <Button onClick={() => setEditing(true)}>{data.email ? 'Ändern' : 'Adresse hinterlegen'}</Button> : null}
    >
      <div className="grid gap-4">
        {notice ? <Notice kind="success">{notice}</Notice> : null}
        {isPending ? (
          <Loading>Adresse wird geladen …</Loading>
        ) : error ? (
          <div className="grid justify-items-start gap-3">
            <Notice kind="error">{errorText(error)}</Notice>
            <Button onClick={() => void refetch()}>Erneut versuchen</Button>
          </div>
        ) : data.email ? (
          <RowList>
            <Row>
              <RowTitle title={data.email} sub="Wer dieses Postfach lesen kann, kann sich einen Link zum Festlegen des Passworts schicken lassen." />
            </Row>
          </RowList>
        ) : (
          <EmptyState title="Keine zweite Adresse hinterlegt" />
        )}
      </div>

      {editing && data ? (
        <SecondEmailDialog
          current={data.email}
          onClose={() => setEditing(false)}
          onDone={(email) => {
            void queryClient.invalidateQueries({ queryKey: keys.secondEmail })
            setNotice(email ? `Zweite Adresse ${email} hinterlegt. Eine Nachricht dazu ging an die erste Adresse.` : 'Zweite Adresse entfernt.')
            setEditing(false)
          }}
        />
      ) : null}
    </Section>
  )
}

function SecondEmailDialog({ current, onClose, onDone }: { current: string | null; onClose: () => void; onDone: (email: string | null) => void }) {
  const [email, setEmail] = useState(current ?? '')
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Readonly<Record<string, readonly string[]>>>({})

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      onDone((await setSecondEmail(email.trim(), password)).email)
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
        if (failure.fieldErrors['password']) setPassword('')
      } else {
        setError(errorText(failure, 'Die Adresse konnte nicht gespeichert werden.'))
      }
      setBusy(false)
    }
  }

  const removes = current !== null && email.trim() === ''

  return (
    <Dialog
      title="Zweite E-Mail-Adresse"
      description="Nur eine eigene Adresse eintragen: Wer ihr Postfach lesen kann, kommt über „Passwort vergessen“ in diesen Zugang."
      onClose={onClose}
    >
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="E-Mail-Adresse"
          type="email"
          value={email}
          onChange={(event) => setEmail(event.target.value)}
          autoComplete="off"
          inputMode="email"
          autoCapitalize="none"
          spellCheck={false}
          maxLength={256}
          hint={current ? 'Feld leeren, um die zweite Adresse zu entfernen.' : undefined}
          error={fieldErrors['email']?.[0]}
          autoFocus
        />
        <PasswordField
          label="Passwort zur Bestätigung"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="current-password"
          error={fieldErrors['password']?.[0]}
          required
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !password || (current === null && !email.trim())}>
            {busy ? 'Wird gespeichert …' : removes ? 'Adresse entfernen' : 'Speichern'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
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
