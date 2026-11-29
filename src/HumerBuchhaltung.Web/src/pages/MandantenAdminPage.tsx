import { useEffect, useId, useState, type FormEvent } from 'react'
import type { CurrentUser } from '../api/auth.ts'
import { ApiError } from '../api/client.ts'
import {
  createMandant,
  listAllMandanten,
  mandantTypes,
  setMandantUsers,
  updateMandant,
  type MandantType,
  type MandantWithAccess,
} from '../api/mandanten.ts'
import { listUsers, type UserSummary } from '../api/users.ts'
import { Dialog } from '../components/Dialog.tsx'
import { Shell } from '../components/Shell.tsx'

function messageOf(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}

/** Administration of Mandanten: which exist and who may work in each. Only for administrators. */
export function MandantenAdminPage({ user }: { user: CurrentUser }) {
  const [mandanten, setMandanten] = useState<MandantWithAccess[] | null>(null)
  const [users, setUsers] = useState<UserSummary[]>([])
  const [loadError, setLoadError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [creating, setCreating] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    Promise.all([listAllMandanten(abort.signal), listUsers(abort.signal)])
      .then(([mandantList, userList]) => {
        setMandanten(mandantList)
        setUsers(userList)
        setLoadError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setLoadError(messageOf(failure, 'Die Mandanten konnten nicht geladen werden.'))
      })
    return () => abort.abort()
  }, [attempt])

  function applied(mandant: MandantWithAccess, text: string) {
    setMandanten((current) => {
      const others = (current ?? []).filter((entry) => entry.id !== mandant.id)
      return [...others, mandant].sort((a, b) => a.name.localeCompare(b.name, 'de'))
    })
    setNotice(text)
    setCreating(false)
    setSelectedId(null)
  }

  const selected = mandanten?.find((entry) => entry.id === selectedId) ?? null
  const nameOf = (id: string) => users.find((entry) => entry.id === id)?.displayName ?? 'Unbekannt'

  return (
    <Shell user={user}>
      <div className="page-header">
        <div>
          <h1>Mandanten</h1>
          <p className="lead">
            Welche Mandanten es gibt und wer darin arbeiten darf. Das Administratorrecht allein gibt keinen Zugriff auf
            einen Mandanten.
          </p>
        </div>
        <button type="button" className="primary" onClick={() => setCreating(true)}>
          Mandant anlegen
        </button>
      </div>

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
      ) : mandanten === null ? (
        <p className="status page-notice" role="status">
          Mandanten werden geladen …
        </p>
      ) : mandanten.length === 0 ? (
        <p className="status page-notice">Noch kein Mandant angelegt.</p>
      ) : (
        <ul className="user-list">
          {mandanten.map((mandant) => (
            <li key={mandant.id}>
              <button type="button" className="user-row" onClick={() => setSelectedId(mandant.id)}>
                <span className="user-main">
                  <span className="user-name">{mandant.name}</span>
                  <span className="user-email">{mandant.type}</span>
                </span>
                <span className="user-meta">
                  <span className="user-last">
                    {mandant.userIds.length === 0
                      ? 'Niemand zugeordnet'
                      : mandant.userIds.map(nameOf).sort((a, b) => a.localeCompare(b, 'de')).join(', ')}
                  </span>
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}

      {creating ? (
        <MandantDialog
          users={users}
          onClose={() => setCreating(false)}
          onDone={(mandant) => applied(mandant, `Mandant „${mandant.name}“ angelegt.`)}
        />
      ) : null}
      {selected ? (
        <MandantDialog
          key={selected.id}
          mandant={selected}
          users={users}
          onClose={() => setSelectedId(null)}
          onDone={(mandant) => applied(mandant, `Änderungen für „${mandant.name}“ gespeichert.`)}
        />
      ) : null}
    </Shell>
  )
}

function MandantDialog({
  mandant,
  users,
  onClose,
  onDone,
}: {
  mandant?: MandantWithAccess
  users: UserSummary[]
  onClose: () => void
  onDone: (mandant: MandantWithAccess) => void
}) {
  const nameId = useId()
  const typeId = useId()
  const [name, setName] = useState(mandant?.name ?? '')
  const [type, setType] = useState<MandantType | ''>(mandant?.type ?? '')
  const [userIds, setUserIds] = useState<ReadonlySet<string>>(new Set(mandant?.userIds ?? []))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Readonly<Record<string, readonly string[]>>>({})

  function toggle(id: string, checked: boolean) {
    setUserIds((current) => {
      const next = new Set(current)
      if (checked) next.add(id)
      else next.delete(id)
      return next
    })
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (type === '') return
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const saved = mandant ? await updateMandant(mandant.id, { name, type }) : await createMandant({ name, type })
      const before = new Set(saved.userIds)
      const unchanged = before.size === userIds.size && [...userIds].every((id) => before.has(id))
      onDone(unchanged ? saved : await setMandantUsers(saved.id, [...userIds]))
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
      } else {
        setError(messageOf(failure, 'Der Mandant konnte nicht gespeichert werden.'))
      }
      setBusy(false)
    }
  }

  const nameError = fieldErrors['name']?.[0]
  const typeError = fieldErrors['type']?.[0]
  const usersError = fieldErrors['userIds']?.[0]

  return (
    <Dialog title={mandant ? mandant.name : 'Mandant anlegen'} onClose={onClose}>
      <form onSubmit={submit} noValidate>
        <div className="field">
          <label htmlFor={nameId}>Name</label>
          <input
            id={nameId}
            type="text"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoComplete="off"
            maxLength={100}
            aria-invalid={nameError ? true : undefined}
            autoFocus={!mandant}
            required
          />
          {nameError ? (
            <p className="field-error" role="alert">
              {nameError}
            </p>
          ) : null}
        </div>

        <div className="field">
          <label htmlFor={typeId}>Art</label>
          <select
            id={typeId}
            value={type}
            onChange={(event) => setType(event.target.value as MandantType | '')}
            aria-invalid={typeError ? true : undefined}
            required
          >
            <option value="" disabled>
              Bitte wählen
            </option>
            {mandantTypes.map((entry) => (
              <option key={entry} value={entry}>
                {entry}
              </option>
            ))}
          </select>
          {typeError ? (
            <p className="field-error" role="alert">
              {typeError}
            </p>
          ) : null}
        </div>

        <fieldset className="field choices">
          <legend>Wer darf in diesem Mandanten arbeiten?</legend>
          {users.map((entry) => (
            <label className="check" key={entry.id}>
              <input type="checkbox" checked={userIds.has(entry.id)} onChange={(event) => toggle(entry.id, event.target.checked)} />
              <span>
                {entry.displayName}
                <small>
                  {entry.email}
                  {entry.status === 'Deactivated' ? ' · deaktiviert' : entry.status === 'Invited' ? ' · eingeladen' : ''}
                </small>
              </span>
            </label>
          ))}
          <p className="field-hint">Alle Zugeordneten haben im Mandanten dieselben vollen Rechte.</p>
          {usersError ? (
            <p className="field-error" role="alert">
              {usersError}
            </p>
          ) : null}
        </fieldset>

        {error ? (
          <p className="notice notice-error" role="alert">
            {error}
          </p>
        ) : null}

        <div className="dialog-actions">
          <button type="button" className="quiet" onClick={onClose}>
            Abbrechen
          </button>
          <button type="submit" className="primary" disabled={busy || !name.trim() || type === ''}>
            {busy ? 'Wird gespeichert …' : mandant ? 'Speichern' : 'Anlegen'}
          </button>
        </div>
      </form>
    </Dialog>
  )
}
