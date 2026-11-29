import { useEffect, useState } from 'react'
import type { AuditChange, AuditEntry, AuditPage } from '../api/audit.ts'
import { Button } from '../ui/Button.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatDateTime } from '../ui/format.ts'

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
  // Master data
  OfficialName: 'Bezeichnung laut Finanzamt',
  LegalForm: 'Rechtsform',
  Street: 'Straße',
  PostalCode: 'Postleitzahl',
  City: 'Ort',
  Country: 'Land',
  Phone: 'Telefon',
  Steuernummer: 'Steuernummer',
  Uid: 'UID-Nummer',
  Gln: 'GLN',
  Finanzamt: 'Finanzamt',
  FoundedOn: 'Gegründet am',
  Note: 'Notiz',
  FirstName: 'Vorname',
  LastName: 'Nachname',
  BirthDate: 'Geburtsdatum',
  Sozialversicherungsnummer: 'Sozialversicherungsnummer',
  Person: 'Person',
  ValidFrom: 'Gültig ab',
  SharePercent: 'Anteil in Prozent',
  Gewinnermittlung: 'Gewinnermittlung',
  Umsatzsteuer: 'Umsatzsteuer',
  VerzichtAufKleinunternehmerbefreiung: 'Verzicht auf Kleinunternehmerbefreiung',
  UvaZeitraum: 'Umsatzsteuervoranmeldung',
  Label: 'Bezeichnung',
  Iban: 'IBAN',
  Bic: 'BIC',
  BankName: 'Bank',
  AccountHolder: 'Lautend auf',
  IsActive: 'In Verwendung',
  Kind: 'Art',
  SortOrder: 'Reihenfolge',
  Kennzahlen: 'Kennzahlen',
  IsCustomer: 'Kunde',
  IsSupplier: 'Lieferant',
  Ibans: 'IBANs',
  SenderAddresses: 'Absenderadressen',
  DefaultKategorie: 'Übliche Kategorie',
  Standort: 'Standort',
  PowerKwp: 'Leistung in kWp',
  CapacityKwh: 'Speicherkapazität in kWh',
  Einspeisung: 'Einspeisung',
  InOperationSince: 'In Betrieb seit',
  Number: 'Zählpunktnummer',
  Direction: 'Richtung',
  TechnischeAnlage: 'Anlage',
  Netzbetreiber: 'Netzbetreiber',
}

/** German names of the kinds of master data, with the article-free form used in "… angelegt". */
const typeNames: Record<string, string> = {
  MandantStammdaten: 'Stammdaten',
  Person: 'Person',
  Beteiligung: 'Beteiligung',
  Steuerprofil: 'Steuerprofil',
  Bankkonto: 'Bankkonto',
  Kategorie: 'Kategorie',
  Geschaeftspartner: 'Geschäftspartner',
  Standort: 'Standort',
  TechnischeAnlage: 'Anlage',
  Zaehlpunkt: 'Zählpunkt',
}

const dateFields = new Set(['FoundedOn', 'BirthDate', 'ValidFrom', 'InOperationSince'])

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
    case 'MandantStammdaten':
      return `Stammdaten des Mandanten ${actionWords[entry.action]}`
    case 'Beteiligung':
    case 'Steuerprofil':
      // Their label already says what they are: "Beteiligung ab 01.04.2012".
      return `${label} ${actionWords[entry.action]}`
    default:
      return `${typeNames[entry.entityType] ?? entry.entityType} „${label}“ ${actionWords[entry.action]}`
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
    return date.getUTCFullYear() > 3000 ? 'dauerhaft (deaktiviert)' : formatDateTime(date)
  }
  if (dateFields.has(field)) return formatDate(value)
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
      <div className="mt-8 grid justify-items-start gap-3">
        <Notice kind="error">{error}</Notice>
        <Button onClick={() => setAttempt((value) => value + 1)}>Erneut versuchen</Button>
      </div>
    ) : (
      <Loading className="mt-8">Protokoll wird geladen …</Loading>
    )
  }

  if (entries.length === 0) {
    return (
      <div className="mt-8">
        <EmptyState title="Noch keine Einträge" />
      </div>
    )
  }

  return (
    <>
      <ol className="mt-8 divide-y divide-line rounded-card border border-line bg-surface">
        {entries.map((entry) => (
          <li key={entry.id} className="px-4 py-3.5">
            <p className="font-semibold [overflow-wrap:anywhere]">{describe(entry)}</p>
            <p className="mt-0.5 text-sm text-ink-muted">
              <time dateTime={entry.occurredAt}>{formatDateTime(entry.occurredAt)}</time> ·{' '}
              {entry.actorKind === 'System' ? 'System' : entry.actorName}
            </p>
            {details(entry).length > 0 ? (
              <ul className="mt-1.5 list-disc pl-5 text-[0.9375rem] [overflow-wrap:anywhere]">
                {details(entry).map((change) => (
                  <ChangeLine key={change.field} change={change} action={entry.action} />
                ))}
              </ul>
            ) : null}
          </li>
        ))}
      </ol>

      {error ? (
        <Notice kind="error" className="mt-4">
          {error}
        </Notice>
      ) : null}

      {next !== null ? (
        <div className="mt-4">
          <Button disabled={busy} onClick={() => void more()}>
            {busy ? 'Wird geladen …' : 'Weitere laden'}
          </Button>
        </div>
      ) : null}
    </>
  )
}
