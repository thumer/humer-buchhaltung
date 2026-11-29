import { useEffect, useState } from 'react'
import type { AuditChange, AuditEntry, AuditPage } from '../api/audit.ts'

const dateTime = new Intl.DateTimeFormat('de-AT', { dateStyle: 'medium', timeStyle: 'short' })

const actionWords = { Created: 'angelegt', Changed: 'geändert', Deleted: 'gelöscht' } as const

const fieldNames: Record<string, string> = {
  Name: 'Name',
  Type: 'Art',
  Email: 'E-Mail-Adresse',
  DisplayName: 'Name',
  IsAdmin: 'Administrator',
  TwoFactorEnabled: 'Zweiter Faktor',
  LockoutEnd: 'Gesperrt bis',
  User: 'Person',
  Mandant: 'Mandant',
}

/** Says in one German sentence what happened. Unknown kinds of records fall back to their technical name. */
function describe(entry: AuditEntry): string {
  const label = entry.entityLabel
  const mandant = entry.changes.find((change) => change.field === 'Mandant')
  const mandantName = mandant?.after ?? mandant?.before
  switch (entry.entityType) {
    case 'Mandant':
      return `Mandant „${label}“ ${actionWords[entry.action]}`
    case 'MandantAccess':
      return entry.action === 'Deleted'
        ? `Zugriff von ${label}${mandantName ? ` auf „${mandantName}“` : ''} entzogen`
        : `Zugriff für ${label}${mandantName ? ` auf „${mandantName}“` : ''} erteilt`
    case 'User':
      return entry.action === 'Created' ? `Zugang für ${label} angelegt` : `Zugang von ${label} ${actionWords[entry.action]}`
    case 'UserPasskey':
      return entry.action === 'Deleted' ? `Passkey „${label}“ entfernt` : `Passkey „${label}“ hinzugefügt`
    default:
      return `${entry.entityType} „${label}“ ${actionWords[entry.action]}`
  }
}

/** The changes worth listing below the sentence. For access rights the sentence already says it all. */
function details(entry: AuditEntry): AuditChange[] {
  return entry.entityType === 'MandantAccess' ? [] : entry.changes
}

function formatValue(field: string, value: string | null): string {
  if (value === null || value === '') return '–'
  if (value === 'true') return 'ja'
  if (value === 'false') return 'nein'
  if (field === 'LockoutEnd') {
    const date = new Date(value)
    // A deactivated account is locked "for ever".
    return date.getUTCFullYear() > 3000 ? 'dauerhaft (deaktiviert)' : dateTime.format(date)
  }
  return value
}

function ChangeLine({ change, action }: { change: AuditChange; action: AuditEntry['action'] }) {
  if (change.field === 'Password') {
    return <li>Passwort festgelegt oder geändert</li>
  }
  const name = fieldNames[change.field] ?? change.field
  if (action === 'Created') {
    return (
      <li>
        {name}: {formatValue(change.field, change.after)}
      </li>
    )
  }
  if (action === 'Deleted') {
    return (
      <li>
        {name}: {formatValue(change.field, change.before)}
      </li>
    )
  }
  return (
    <li>
      {name}: {formatValue(change.field, change.before)} → {formatValue(change.field, change.after)}
    </li>
  )
}

/**
 * The change log as a list, newest first, with "load more". `load` fetches one page;
 * pass a stable function (it is the trigger for reloading).
 */
export function AuditList({ load }: { load: (before?: number, signal?: AbortSignal) => Promise<AuditPage> }) {
  const [entries, setEntries] = useState<AuditEntry[] | null>(null)
  const [next, setNext] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    load(undefined, abort.signal)
      .then((page) => {
        setEntries(page.entries)
        setNext(page.next)
        setError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setError(failure instanceof Error ? failure.message : 'Das Protokoll konnte nicht geladen werden.')
      })
    return () => abort.abort()
  }, [load, attempt])

  async function more() {
    if (next === null) return
    setBusy(true)
    try {
      const page = await load(next)
      setEntries((current) => [...(current ?? []), ...page.entries])
      setNext(page.next)
      setError(null)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Weitere Einträge konnten nicht geladen werden.')
    } finally {
      setBusy(false)
    }
  }

  if (entries === null) {
    return error ? (
      <div className="page-notice">
        <p className="notice notice-error" role="alert">
          {error}
        </p>
        <button type="button" className="quiet" onClick={() => setAttempt((value) => value + 1)}>
          Erneut versuchen
        </button>
      </div>
    ) : (
      <p className="status page-notice" role="status">
        Protokoll wird geladen …
      </p>
    )
  }

  if (entries.length === 0) {
    return <p className="status page-notice">Noch keine Einträge.</p>
  }

  return (
    <>
      <ol className="audit-list">
        {entries.map((entry) => (
          <li key={entry.id}>
            <p className="audit-what">{describe(entry)}</p>
            <p className="audit-who">
              <time dateTime={entry.occurredAt}>{dateTime.format(new Date(entry.occurredAt))}</time> ·{' '}
              {entry.actorKind === 'System' ? 'System' : entry.actorName}
            </p>
            {details(entry).length > 0 ? (
              <ul className="audit-changes">
                {details(entry).map((change) => (
                  <ChangeLine key={change.field} change={change} action={entry.action} />
                ))}
              </ul>
            ) : null}
          </li>
        ))}
      </ol>

      {error ? (
        <p className="notice notice-error page-notice" role="alert">
          {error}
        </p>
      ) : null}

      {next !== null ? (
        <p className="page-notice">
          <button type="button" className="quiet" disabled={busy} onClick={() => void more()}>
            {busy ? 'Wird geladen …' : 'Weitere laden'}
          </button>
        </p>
      ) : null}
    </>
  )
}
