import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRouteContext } from '@tanstack/react-router'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText, keys, usersQuery } from '../api/queries.ts'
import {
  activateUser,
  deactivateUser,
  inviteUser,
  resetUserSecondFactor,
  sendUserPasswordLink,
  updateUser,
  withdrawInvitation,
  type UserActionResult,
  type UserSummary,
} from '../api/users.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, TextField } from '../ui/Field.tsx'
import { formatDateTime, formatTime } from '../ui/format.ts'
import { PageHeader, RowButton, RowList, RowTitle } from '../ui/Layout.tsx'

type Result = { kind: 'success' | 'warning'; text: string }

/** Administration of the people who can sign in. Only reachable for administrators. */
export function UsersPage() {
  const { user } = useRouteContext({ from: '__root__' })
  const queryClient = useQueryClient()
  const { data: users, isPending, error, refetch } = useQuery(usersQuery)
  const [creating, setCreating] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [result, setResult] = useState<Result | null>(null)

  function applied(next: Result) {
    void queryClient.invalidateQueries({ queryKey: keys.users })
    setResult(next)
    setCreating(false)
    setSelectedId(null)
  }

  const selected = users?.find((entry) => entry.id === selectedId) ?? null

  return (
    <>
      <PageHeader
        title="Benutzer"
        lead="Wer sich anmelden darf. Zugänge werden hier angelegt; selbst registrieren kann sich niemand."
        actions={
          <Button variant="primary" onClick={() => setCreating(true)}>
            Zugang anlegen
          </Button>
        }
      />

      <div className="mt-8 grid gap-4">
        {result ? <Notice kind={result.kind}>{result.text}</Notice> : null}

        {isPending ? (
          <Loading>Benutzer werden geladen …</Loading>
        ) : error ? (
          <div className="grid justify-items-start gap-3">
            <Notice kind="error">{errorText(error)}</Notice>
            <Button onClick={() => void refetch()}>Erneut versuchen</Button>
          </div>
        ) : (
          <RowList>
            {users.map((entry) => (
              <RowButton key={entry.id} onClick={() => setSelectedId(entry.id)}>
                <RowTitle
                  title={
                    <>
                      {entry.displayName}
                      {entry.id === user.id ? <span className="font-normal text-ink-muted"> (ich)</span> : null}
                    </>
                  }
                  sub={entry.email}
                />
                <span className="grid gap-1.5 sm:justify-items-end">
                  <Badges user={entry} />
                  <span className="text-sm text-ink-muted">
                    {entry.lastSignInAt ? `Zuletzt angemeldet: ${formatDateTime(entry.lastSignInAt)}` : 'Noch nie angemeldet'}
                  </span>
                </span>
              </RowButton>
            ))}
          </RowList>
        )}
      </div>

      {creating ? <CreateDialog onClose={() => setCreating(false)} onDone={applied} /> : null}
      {selected ? (
        <UserDialog key={selected.id} user={selected} isSelf={selected.id === user.id} onClose={() => setSelectedId(null)} onDone={applied} />
      ) : null}
    </>
  )
}

function Badges({ user }: { user: UserSummary }) {
  return (
    <span className="flex flex-wrap gap-1.5 empty:hidden">
      {user.isAdmin ? <Badge tone="accent">Administrator</Badge> : null}
      {user.status === 'Invited' ? <Badge tone="warning">Eingeladen</Badge> : null}
      {user.status === 'Deactivated' ? <Badge>Deaktiviert</Badge> : null}
      {user.lockedUntil ? <Badge tone="danger">Gesperrt bis {formatTime(user.lockedUntil)}</Badge> : null}
      {user.status === 'Active' && !user.secondFactorEnabled ? <Badge tone="warning">Zweiter Faktor fehlt</Badge> : null}
    </span>
  )
}

function AdminCheck({ checked, onChange, disabled }: { checked: boolean; onChange: (value: boolean) => void; disabled?: boolean }) {
  return (
    <CheckField
      label="Administrator"
      hint={
        disabled
          ? 'Das eigene Administratorrecht kann nur ein anderer Administrator entziehen.'
          : 'Darf Zugänge und Mandanten verwalten. Der Zugriff auf einen Mandanten wird getrennt vergeben.'
      }
      checked={checked}
      disabled={disabled}
      onChange={(event) => onChange(event.target.checked)}
    />
  )
}

function CreateDialog({ onClose, onDone }: { onClose: () => void; onDone: (result: Result) => void }) {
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
      const { user, emailSent } = await inviteUser({ email, displayName, isAdmin })
      onDone(
        emailSent
          ? { kind: 'success', text: `Zugang für ${user.displayName} angelegt. Die Einladung ist an ${user.email} unterwegs.` }
          : {
              kind: 'warning',
              text: `Zugang für ${user.displayName} angelegt, aber die Einladung konnte nicht gesendet werden. Bitte später beim Zugang „Einladung erneut senden“ wählen.`,
            },
      )
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
      } else {
        setError(errorText(failure, 'Der Zugang konnte nicht angelegt werden.'))
      }
      setBusy(false)
    }
  }

  return (
    <Dialog title="Zugang anlegen" onClose={onClose}>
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
          error={fieldErrors['email']?.[0]}
          hint="An diese Adresse geht der Link zum Festlegen des Passworts. Sie ist zugleich der Anmeldename."
          autoFocus
          required
        />
        <TextField
          label="Name"
          value={displayName}
          onChange={(event) => setDisplayName(event.target.value)}
          autoComplete="off"
          maxLength={100}
          error={fieldErrors['displayName']?.[0]}
          required
        />
        <AdminCheck checked={isAdmin} onChange={setIsAdmin} />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !email.trim() || !displayName.trim()}>
            {busy ? 'Wird angelegt …' : 'Anlegen und einladen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

type Confirmation = 'deactivate' | 'resetSecondFactor' | 'withdraw'

function UserDialog({
  user,
  isSelf,
  onClose,
  onDone,
}: {
  user: UserSummary
  isSelf: boolean
  onClose: () => void
  onDone: (result: Result) => void
}) {
  const [displayName, setDisplayName] = useState(user.displayName)
  const [isAdmin, setIsAdmin] = useState(user.isAdmin)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [nameError, setNameError] = useState<string | undefined>(undefined)
  const [confirming, setConfirming] = useState<Confirmation | null>(null)

  const changed = displayName.trim() !== user.displayName || isAdmin !== user.isAdmin
  const deactivated = user.status === 'Deactivated'

  /** Runs one action; on success the dialog closes and the page reports the result. */
  async function run(action: () => Promise<UserActionResult>, report: (result: UserActionResult) => Result) {
    setBusy(true)
    setError(null)
    setNameError(undefined)
    try {
      onDone(report(await action()))
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['displayName']?.[0] : undefined
      if (fieldMessage) {
        setNameError(fieldMessage)
      } else {
        setError(errorText(failure, 'Das hat nicht funktioniert.'))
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

  const withdraw = () =>
    run(
      () => withdrawInvitation(user.id),
      (result) => ({ kind: 'success', text: `Einladung von ${result.user.displayName} zurückgezogen. Den Zugang gibt es nicht mehr.` }),
    )

  const activate = () =>
    run(
      () => activateUser(user.id),
      (result) => ({
        kind: 'success',
        text: deactivated ? `Zugang von ${result.user.displayName} aktiviert.` : `Sperre von ${result.user.displayName} aufgehoben.`,
      }),
    )

  if (confirming === 'withdraw') {
    return (
      <Dialog
        title="Einladung zurückziehen?"
        description={`Der Zugang von ${user.displayName} (${user.email}) wird gelöscht, samt seiner Zuordnungen zu Mandanten. Das geht nur, weil er nie verwendet wurde, und lässt sich nicht rückgängig machen. Im Protokoll bleibt stehen, dass es ihn gab.`}
        onClose={onClose}
      >
        <DialogActions>
          <Button disabled={busy} onClick={() => setConfirming(null)}>
            Abbrechen
          </Button>
          <Button variant="danger" disabled={busy} onClick={() => void withdraw()}>
            {busy ? 'Einen Moment …' : 'Zugang löschen'}
          </Button>
        </DialogActions>
      </Dialog>
    )
  }

  if (confirming) {
    const isReset = confirming === 'resetSecondFactor'
    return (
      <Dialog
        title={isReset ? 'Zweiten Faktor zurücksetzen?' : 'Zugang deaktivieren?'}
        description={
          isReset
            ? `Authenticator-App, Wiederherstellungscodes und Passkeys von ${user.displayName} werden entfernt, laufende Anmeldungen enden. Bei der nächsten Anmeldung genügt das Passwort, um einen neuen zweiten Faktor einzurichten. Nur zurücksetzen, wenn sicher ist, dass ${user.displayName} selbst darum bittet.`
            : `${user.displayName} kann sich nicht mehr anmelden, laufende Anmeldungen enden innerhalb weniger Minuten. Der Zugang und alles, was damit erfasst wurde, bleiben erhalten und er lässt sich jederzeit wieder aktivieren.`
        }
        onClose={onClose}
      >
        <DialogActions>
          <Button disabled={busy} onClick={() => setConfirming(null)}>
            Abbrechen
          </Button>
          <Button variant="danger" disabled={busy} onClick={() => void (isReset ? resetSecondFactor() : deactivate())}>
            {busy ? 'Einen Moment …' : isReset ? 'Zurücksetzen' : 'Deaktivieren'}
          </Button>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Dialog title={user.displayName} description={user.email} onClose={onClose}>
      <Badges user={user} />

      <form onSubmit={save} noValidate className="mt-4 grid gap-4">
        <TextField
          label="Name"
          value={displayName}
          onChange={(event) => setDisplayName(event.target.value)}
          autoComplete="off"
          maxLength={100}
          error={nameError}
          required
        />
        <AdminCheck checked={isAdmin} onChange={setIsAdmin} disabled={isSelf && user.isAdmin} />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions className="mt-0">
          <Button type="submit" variant="primary" disabled={busy || !changed || !displayName.trim()}>
            Speichern
          </Button>
        </DialogActions>
      </form>

      <section aria-label="Weitere Aktionen" className="mt-6 grid gap-4 border-t border-line pt-5">
        {deactivated ? (
          <Action label="Zugang aktivieren" hint="Die Anmeldung ist danach wieder möglich." disabled={busy} onClick={() => void activate()} />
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
        {user.neverUsed && !isSelf ? (
          <Action
            label="Einladung zurückziehen"
            hint="Löscht diesen Zugang. Nur möglich, solange kein Passwort festgelegt wurde und sich niemand angemeldet hat."
            disabled={busy}
            onClick={() => setConfirming('withdraw')}
          />
        ) : null}
      </section>
    </Dialog>
  )
}

function Action({ label, hint, disabled, onClick }: { label: string; hint: string; disabled: boolean; onClick: () => void }) {
  return (
    <div className="grid justify-items-start gap-1.5">
      <Button disabled={disabled} onClick={onClick}>
        {label}
      </Button>
      <p className="text-sm text-ink-muted">{hint}</p>
    </div>
  )
}
