import { useEffect, useId, useState, type FormEvent } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import {
  activateUser,
  deactivateUser,
  inviteUser,
  listUsers,
  resetUserSecondFactor,
  sendUserPasswordLink,
  updateUser,
  type UserActionResult,
  type UserSummary,
} from '../api/users.ts'
import { Dialog } from '../components/Dialog.tsx'
import { Shell } from '../components/Shell.tsx'

type Notice = { kind: 'success' | 'warning'; text: string }

const dateTime = new Intl.DateTimeFormat('de-AT', { dateStyle: 'medium', timeStyle: 'short' })
const timeOnly = new Intl.DateTimeFormat('de-AT', { timeStyle: 'short' })

function messageOf(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}

/** Administration of the people who can sign in. Only reachable for administrators. */
export function UsersPage({ user }: { user: CurrentUser }) {
  const [users, setUsers] = useState<UserSummary[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [creating, setCreating] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [notice, setNotice] = useState<Notice | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    listUsers(abort.signal)
      .then((list) => {
        setUsers(list)
        setLoadError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setLoadError(messageOf(failure, 'Die Benutzer konnten nicht geladen werden.'))
      })
    return () => abort.abort()
  }, [attempt])

  /** Puts a changed or new user into the list and reports what happened. */
  function applied(result: UserActionResult, next: Notice) {
    setUsers((current) => {
      const others = (current ?? []).filter((entry) => entry.id !== result.user.id)
      return [...others, result.user].sort((a, b) => a.displayName.localeCompare(b.displayName, 'de'))
    })
    setNotice(next)
    setCreating(false)
    setSelectedId(null)
  }

  const selected = users?.find((entry) => entry.id === selectedId) ?? null

  return (
    <Shell user={user}>
      <div className="page-header">
        <div>
          <h1>Benutzer</h1>
          <p className="lead">Wer sich anmelden darf. Zugänge werden hier angelegt; selbst registrieren kann sich niemand.</p>
        </div>
        <button type="button" className="primary" onClick={() => setCreating(true)}>
          Zugang anlegen
        </button>
      </div>

      {notice ? (
        <p className={`notice notice-${notice.kind} page-notice`} role="status">
          {notice.text}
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
      ) : users === null ? (
        <p className="status page-notice" role="status">
          Benutzer werden geladen …
        </p>
      ) : (
        <ul className="user-list">
          {users.map((entry) => (
            <li key={entry.id}>
              <button type="button" className="user-row" onClick={() => setSelectedId(entry.id)}>
                <span className="user-main">
                  <span className="user-name">
                    {entry.displayName}
                    {entry.id === user.id ? <span className="user-self"> (ich)</span> : null}
                  </span>
                  <span className="user-email">{entry.email}</span>
                </span>
                <span className="user-meta">
                  <Badges user={entry} />
                  <span className="user-last">
                    {entry.lastSignInAt
                      ? `Zuletzt angemeldet: ${dateTime.format(new Date(entry.lastSignInAt))}`
                      : 'Noch nie angemeldet'}
                  </span>
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}

      {creating ? <CreateDialog onClose={() => setCreating(false)} onDone={applied} /> : null}
      {selected ? (
        <UserDialog
          key={selected.id}
          user={selected}
          isSelf={selected.id === user.id}
          onClose={() => setSelectedId(null)}
          onDone={applied}
        />
      ) : null}
    </Shell>
  )
}

function Badges({ user }: { user: UserSummary }) {
  const locked = user.lockedUntil ? new Date(user.lockedUntil) : null
  return (
    <span className="badges">
      {user.isAdmin ? <span className="badge badge-accent">Administrator</span> : null}
      {user.status === 'Invited' ? <span className="badge badge-warning">Eingeladen</span> : null}
      {user.status === 'Deactivated' ? <span className="badge badge-muted">Deaktiviert</span> : null}
      {locked ? <span className="badge badge-danger">Gesperrt bis {timeOnly.format(locked)}</span> : null}
      {user.status === 'Active' && !user.secondFactorEnabled ? (
        <span className="badge badge-warning">Zweiter Faktor fehlt</span>
      ) : null}
    </span>
  )
}

function CreateDialog({ onClose, onDone }: { onClose: () => void; onDone: (result: UserActionResult, notice: Notice) => void }) {
  const emailId = useId()
  const nameId = useId()
  const [email, setEmail] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [isAdmin, setIsAdmin] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Readonly<Record<string, readonly string[]>>>({})

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = await inviteUser({ email, displayName, isAdmin })
      onDone(
        result,
        result.emailSent
          ? { kind: 'success', text: `Zugang für ${result.user.displayName} angelegt. Die Einladung ist an ${result.user.email} unterwegs.` }
          : {
              kind: 'warning',
              text: `Zugang für ${result.user.displayName} angelegt, aber die Einladung konnte nicht gesendet werden. Bitte später beim Zugang „Einladung erneut senden“ wählen.`,
            },
      )
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
      } else {
        setError(messageOf(failure, 'Der Zugang konnte nicht angelegt werden.'))
      }
      setBusy(false)
    }
  }

  const emailError = fieldErrors['email']?.[0]
  const nameError = fieldErrors['displayName']?.[0]

  return (
    <Dialog title="Zugang anlegen" onClose={onClose}>
      <form onSubmit={submit} noValidate>
        <div className="field">
          <label htmlFor={emailId}>E-Mail-Adresse</label>
          <input
            id={emailId}
            type="email"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            autoComplete="off"
            inputMode="email"
            autoCapitalize="none"
            spellCheck={false}
            aria-invalid={emailError ? true : undefined}
            aria-describedby={`${emailId}-hint`}
            autoFocus
            required
          />
          {emailError ? (
            <p className="field-error" id={`${emailId}-hint`} role="alert">
              {emailError}
            </p>
          ) : (
            <p className="field-hint" id={`${emailId}-hint`}>
              An diese Adresse geht der Link zum Festlegen des Passworts. Sie ist zugleich der Anmeldename.
            </p>
          )}
        </div>

        <div className="field">
          <label htmlFor={nameId}>Name</label>
          <input
            id={nameId}
            type="text"
            value={displayName}
            onChange={(event) => setDisplayName(event.target.value)}
            autoComplete="off"
            maxLength={100}
            aria-invalid={nameError ? true : undefined}
            required
          />
          {nameError ? (
            <p className="field-error" role="alert">
              {nameError}
            </p>
          ) : null}
        </div>

        <AdminCheck checked={isAdmin} onChange={setIsAdmin} />

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <div className="dialog-actions">
          <button type="button" className="quiet" onClick={onClose}>
            Abbrechen
          </button>
          <button type="submit" className="primary" disabled={busy || !email.trim() || !displayName.trim()}>
            {busy ? 'Wird angelegt …' : 'Anlegen und einladen'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}

function AdminCheck({ checked, onChange, disabled }: { checked: boolean; onChange: (value: boolean) => void; disabled?: boolean }) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} disabled={disabled} onChange={(event) => onChange(event.target.checked)} />
      <span>
        Administrator
        <small>
          {disabled
            ? 'Das eigene Administratorrecht kann nur ein anderer Administrator entziehen.'
            : 'Darf Zugänge verwalten. Der Zugriff auf Mandanten wird getrennt vergeben.'}
        </small>
      </span>
    </label>
  )
}

type Confirmation = 'deactivate' | 'resetSecondFactor'

function UserDialog({
  user,
  isSelf,
  onClose,
  onDone,
}: {
  user: UserSummary
  isSelf: boolean
  onClose: () => void
  onDone: (result: UserActionResult, notice: Notice) => void
}) {
  const nameId = useId()
  const [displayName, setDisplayName] = useState(user.displayName)
  const [isAdmin, setIsAdmin] = useState(user.isAdmin)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [nameError, setNameError] = useState<string | null>(null)
  const [confirming, setConfirming] = useState<Confirmation | null>(null)

  const changed = displayName.trim() !== user.displayName || isAdmin !== user.isAdmin
  const deactivated = user.status === 'Deactivated'

  /** Runs one action; on success the dialog closes and the page reports the result. */
  async function run(action: () => Promise<UserActionResult>, notice: (result: UserActionResult) => Notice) {
    setBusy(true)
    setError(null)
    setNameError(null)
    try {
      const result = await action()
      onDone(result, notice(result))
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['displayName']?.[0] : undefined
      if (fieldMessage) {
        setNameError(fieldMessage)
      } else {
        setError(messageOf(failure, 'Das hat nicht funktioniert.'))
      }
      setConfirming(null)
      setBusy(false)
    }
  }

  function save(event: FormEvent) {
    event.preventDefault()
    void run(
      () => updateUser(user.id, { displayName, isAdmin }),
      (result) => ({ kind: 'success', text: `Änderungen für ${result.user.displayName} gespeichert.` }),
    )
  }

  const sendLink = () =>
    run(
      () => sendUserPasswordLink(user.id),
      (result) =>
        result.emailSent
          ? { kind: 'success', text: `Der Link ist an ${result.user.email} unterwegs.` }
          : { kind: 'warning', text: 'Die E-Mail konnte nicht gesendet werden. Bitte später erneut versuchen.' },
    )

  const resetSecondFactor = () =>
    run(
      () => resetUserSecondFactor(user.id),
      (result) =>
        result.emailSent
          ? {
              kind: 'success',
              text: `Zweiter Faktor von ${result.user.displayName} zurückgesetzt. Bei der nächsten Anmeldung wird er neu eingerichtet.`,
            }
          : {
              kind: 'warning',
              text: `Zweiter Faktor von ${result.user.displayName} zurückgesetzt. Die Benachrichtigung per E-Mail konnte nicht gesendet werden.`,
            },
    )

  const deactivate = () =>
    run(
      () => deactivateUser(user.id),
      (result) => ({ kind: 'success', text: `Zugang von ${result.user.displayName} deaktiviert.` }),
    )

  const activate = () =>
    run(
      () => activateUser(user.id),
      (result) => ({
        kind: 'success',
        text: deactivated
          ? `Zugang von ${result.user.displayName} aktiviert.`
          : `Sperre von ${result.user.displayName} aufgehoben.`,
      }),
    )

  if (confirming) {
    const isReset = confirming === 'resetSecondFactor'
    return (
      <Dialog title={isReset ? 'Zweiten Faktor zurücksetzen?' : 'Zugang deaktivieren?'} onClose={onClose}>
        <p className="lead">
          {isReset
            ? `Authenticator-App, Wiederherstellungscodes und Passkeys von ${user.displayName} werden entfernt, laufende Anmeldungen enden. Bei der nächsten Anmeldung genügt das Passwort, um einen neuen zweiten Faktor einzurichten. Nur zurücksetzen, wenn sicher ist, dass ${user.displayName} selbst darum bittet.`
            : `${user.displayName} kann sich nicht mehr anmelden, laufende Anmeldungen enden innerhalb weniger Minuten. Der Zugang und alles, was damit erfasst wurde, bleiben erhalten und er lässt sich jederzeit wieder aktivieren.`}
        </p>
        <div className="dialog-actions">
          <button type="button" className="quiet" disabled={busy} onClick={() => setConfirming(null)}>
            Abbrechen
          </button>
          <button
            type="button"
            className="primary danger"
            disabled={busy}
            onClick={() => void (isReset ? resetSecondFactor() : deactivate())}
          >
            {busy ? 'Einen Moment …' : isReset ? 'Zurücksetzen' : 'Deaktivieren'}
          </button>
        </div>
      </Dialog>
    )
  }

  return (
    <Dialog title={user.displayName} onClose={onClose}>
      <p className="dialog-sub">{user.email}</p>
      <Badges user={user} />

      <form onSubmit={save} noValidate>
        <div className="field">
          <label htmlFor={nameId}>Name</label>
          <input
            id={nameId}
            type="text"
            value={displayName}
            onChange={(event) => setDisplayName(event.target.value)}
            autoComplete="off"
            maxLength={100}
            aria-invalid={nameError ? true : undefined}
            required
          />
          {nameError ? (
            <p className="field-error" role="alert">
              {nameError}
            </p>
          ) : null}
        </div>

        <AdminCheck checked={isAdmin} onChange={setIsAdmin} disabled={isSelf && user.isAdmin} />

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <div className="dialog-actions">
          <button type="submit" className="primary" disabled={busy || !changed || !displayName.trim()}>
            Speichern
          </button>
        </div>
      </form>

      <section className="more-actions" aria-label="Weitere Aktionen">
        {deactivated ? (
          <Action
            label="Zugang aktivieren"
            hint="Die Anmeldung ist danach wieder möglich."
            disabled={busy}
            onClick={() => void activate()}
          />
        ) : (
          <>
            {user.lockedUntil ? (
              <Action
                label="Sperre aufheben"
                hint="Nach zu vielen Fehlversuchen gesperrt. Aufheben erlaubt sofort neue Versuche."
                disabled={busy}
                onClick={() => void activate()}
              />
            ) : null}
            <Action
              label={user.status === 'Invited' ? 'Einladung erneut senden' : 'Link zum Passwort senden'}
              hint="Schickt einen neuen Link zum Festlegen des Passworts; er gilt 24 Stunden."
              disabled={busy}
              onClick={() => void sendLink()}
            />
            {user.secondFactorEnabled && !isSelf ? (
              <Action
                label="Zweiten Faktor zurücksetzen"
                hint="Wenn das Handy verloren ging oder getauscht wurde."
                disabled={busy}
                onClick={() => setConfirming('resetSecondFactor')}
              />
            ) : null}
            {isSelf ? null : (
              <Action
                label="Zugang deaktivieren"
                hint="Sperrt die Anmeldung; nichts wird gelöscht."
                disabled={busy}
                onClick={() => setConfirming('deactivate')}
              />
            )}
          </>
        )}
      </section>
    </Dialog>
  )
}

function Action({ label, hint, disabled, onClick }: { label: string; hint: string; disabled: boolean; onClick: () => void }) {
  return (
    <div className="action">
      <button type="button" className="quiet" disabled={disabled} onClick={onClick}>
        {label}
      </button>
      <p className="field-hint">{hint}</p>
    </div>
  )
}
