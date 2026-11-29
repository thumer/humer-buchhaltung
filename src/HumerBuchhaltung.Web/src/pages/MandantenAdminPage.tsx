import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import {
  createMandant,
  mandantTypes,
  setMandantUsers,
  updateMandant,
  type MandantType,
  type MandantWithAccess,
} from '../api/mandanten.ts'
import { allMandantenQuery, errorText, keys, usersQuery } from '../api/queries.ts'
import { importStammdaten, type ImportReport } from '../api/stammdaten.ts'
import type { UserSummary } from '../api/users.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, FieldGroup, SelectField, TextField } from '../ui/Field.tsx'
import { PageHeader, RowButton, RowList, RowTitle } from '../ui/Layout.tsx'

/** Administration of Mandanten: which exist and who may work in each. Only for administrators. */
export function MandantenAdminPage() {
  const queryClient = useQueryClient()
  const mandanten = useQuery(allMandantenQuery)
  const users = useQuery(usersQuery)
  const [creating, setCreating] = useState(false)
  const [importing, setImporting] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  function applied(text: string) {
    void queryClient.invalidateQueries({ queryKey: keys.allMandanten })
    // The person's own list and the switcher in the frame may have changed too.
    void queryClient.invalidateQueries({ queryKey: keys.ownMandanten })
    setNotice(text)
    setCreating(false)
    setImporting(false)
    setSelectedId(null)
  }

  const error = mandanten.error ?? users.error
  const selected = mandanten.data?.find((entry) => entry.id === selectedId) ?? null
  const nameOf = (id: string) => users.data?.find((entry) => entry.id === id)?.displayName ?? 'Unbekannt'

  return (
    <>
      <PageHeader
        title="Mandanten"
        lead="Welche Mandanten es gibt und wer darin arbeiten darf. Das Administratorrecht allein gibt keinen Zugriff auf einen Mandanten."
        actions={
          <>
            <Button onClick={() => setImporting(true)}>Stammdaten einspielen</Button>
            <Button variant="primary" onClick={() => setCreating(true)}>
              Mandant anlegen
            </Button>
          </>
        }
      />

      <div className="mt-8 grid gap-4">
        {notice ? <Notice kind="success">{notice}</Notice> : null}

        {error ? (
          <div className="grid justify-items-start gap-3">
            <Notice kind="error">{errorText(error)}</Notice>
            <Button
              onClick={() => {
                void mandanten.refetch()
                void users.refetch()
              }}
            >
              Erneut versuchen
            </Button>
          </div>
        ) : !mandanten.data || !users.data ? (
          <Loading>Mandanten werden geladen …</Loading>
        ) : mandanten.data.length === 0 ? (
          <EmptyState title="Noch kein Mandant angelegt" />
        ) : (
          <RowList>
            {mandanten.data.map((mandant) => (
              <RowButton key={mandant.id} onClick={() => setSelectedId(mandant.id)}>
                <RowTitle title={mandant.name} sub={mandant.type} />
                <span className="text-sm text-ink-muted sm:text-right">
                  {mandant.userIds.length === 0
                    ? 'Niemand zugeordnet'
                    : mandant.userIds.map(nameOf).sort((a, b) => a.localeCompare(b, 'de')).join(', ')}
                </span>
              </RowButton>
            ))}
          </RowList>
        )}
      </div>

      {creating ? (
        <MandantDialog users={users.data ?? []} onClose={() => setCreating(false)} onDone={(mandant) => applied(`Mandant „${mandant.name}“ angelegt.`)} />
      ) : null}
      {importing ? (
        <ImportDialog
          onClose={() => setImporting(false)}
          onDone={(created) => applied(created === 1 ? 'Ein Mandant mit seinen Stammdaten eingespielt.' : `${created} Mandanten mit ihren Stammdaten eingespielt.`)}
        />
      ) : null}
      {selected ? (
        <MandantDialog
          key={selected.id}
          mandant={selected}
          users={users.data ?? []}
          onClose={() => setSelectedId(null)}
          onDone={(mandant) => applied(`Änderungen für „${mandant.name}“ gespeichert.`)}
        />
      ) : null}
    </>
  )
}

const outcomeText = { Created: 'wird angelegt', Skipped: 'gibt es schon, bleibt unverändert', Invalid: 'hat Fehler' } as const

/**
 * Brings whole Mandanten with their master data in from a file. The file is checked first;
 * only a file without errors can be stored, and then completely or not at all.
 */
function ImportDialog({ onClose, onDone }: { onClose: () => void; onDone: (created: number) => void }) {
  const [content, setContent] = useState<unknown>(null)
  const [report, setReport] = useState<ImportReport | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function choose(file: File | undefined) {
    setReport(null)
    setContent(null)
    setError(null)
    if (!file) return
    setBusy(true)
    try {
      const parsed: unknown = JSON.parse(await file.text())
      setContent(parsed)
      setReport(await importStammdaten(parsed, true))
    } catch (failure) {
      setError(
        failure instanceof SyntaxError
          ? 'Die Datei ist kein gültiges JSON. Bitte auf fehlende Kommas oder Klammern prüfen.'
          : errorText(failure, 'Die Datei konnte nicht geprüft werden.'),
      )
    } finally {
      setBusy(false)
    }
  }

  async function store() {
    setBusy(true)
    setError(null)
    try {
      const result = await importStammdaten(content, false)
      if (result.stored) {
        onDone(result.mandanten.filter((mandant) => mandant.outcome === 'Created').length)
      } else {
        setReport(result)
        setBusy(false)
      }
    } catch (failure) {
      setError(errorText(failure, 'Die Datei konnte nicht eingespielt werden.'))
      setBusy(false)
    }
  }

  const toCreate = report?.mandanten.filter((mandant) => mandant.outcome === 'Created').length ?? 0
  const hasErrors = report?.mandanten.some((mandant) => mandant.outcome === 'Invalid') ?? false

  return (
    <Dialog
      title="Stammdaten einspielen"
      description="Legt ganze Mandanten mit ihren Stammdaten aus einer Datei an. Bestehende Mandanten werden nie verändert. Die Datei wird zuerst nur geprüft."
      wide
      onClose={onClose}
    >
      <div className="grid gap-4">
        <TextField label="Datei (JSON)" type="file" accept="application/json,.json" className="py-2" onChange={(event) => void choose(event.target.files?.[0])} />

        {busy && !report ? <Loading>Datei wird geprüft …</Loading> : null}
        {error ? <Notice kind="error">{error}</Notice> : null}

        {report ? (
          <>
            <Notice kind={hasErrors ? 'error' : toCreate > 0 ? 'success' : 'info'}>
              {hasErrors
                ? 'Die Datei enthält Fehler. Solange sie nicht behoben sind, wird nichts eingespielt.'
                : toCreate > 0
                  ? 'Die Datei ist in Ordnung. Mit „Einspielen“ wird sie übernommen.'
                  : 'Die Datei enthält nichts Neues: Alle Mandanten darin gibt es schon.'}
            </Notice>
            <ul className="divide-y divide-line rounded-card border border-line">
              {report.mandanten.map((mandant) => (
                <li key={mandant.name} className="px-4 py-3">
                  <p className="font-semibold [overflow-wrap:anywhere]">
                    {mandant.name} <span className="font-normal text-ink-muted">– {outcomeText[mandant.outcome]}</span>
                  </p>
                  {mandant.outcome === 'Created' ? (
                    <p className="text-sm text-ink-muted">
                      {mandant.records} Datensätze
                      {mandant.assignedUsers.length > 0 ? ` · zugeordnet: ${mandant.assignedUsers.join(', ')}` : ' · noch niemand zugeordnet'}
                    </p>
                  ) : null}
                  {mandant.unknownUsers.length > 0 ? (
                    <p className="mt-1 text-sm text-warning">
                      Für diese Adressen gibt es noch keinen Zugang; sie werden nicht zugeordnet: {mandant.unknownUsers.join(', ')}
                    </p>
                  ) : null}
                  {mandant.errors.length > 0 ? (
                    <ul className="mt-1.5 list-disc pl-5 text-[0.9375rem] text-danger">
                      {mandant.errors.map((entry) => (
                        <li key={`${entry.path}${entry.message}`}>
                          <code>{entry.path}</code>: {entry.message}
                        </li>
                      ))}
                    </ul>
                  ) : null}
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </div>

      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" disabled={busy || !report || hasErrors || toCreate === 0} onClick={() => void store()}>
          {busy && report ? 'Wird eingespielt …' : 'Einspielen'}
        </Button>
      </DialogActions>
    </Dialog>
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
        setError(errorText(failure, 'Der Mandant konnte nicht gespeichert werden.'))
      }
      setBusy(false)
    }
  }

  return (
    <Dialog title={mandant ? mandant.name : 'Mandant anlegen'} onClose={onClose}>
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="Name"
          value={name}
          onChange={(event) => setName(event.target.value)}
          autoComplete="off"
          maxLength={100}
          error={fieldErrors['name']?.[0]}
          autoFocus={!mandant}
          required
        />
        <SelectField
          label="Art"
          value={type}
          onChange={(event) => setType(event.target.value as MandantType | '')}
          error={fieldErrors['type']?.[0]}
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
        </SelectField>

        <FieldGroup
          legend="Wer darf in diesem Mandanten arbeiten?"
          hint="Alle Zugeordneten haben im Mandanten dieselben vollen Rechte."
          error={fieldErrors['userIds']?.[0]}
        >
          {users.map((entry) => (
            <CheckField
              key={entry.id}
              label={entry.displayName}
              hint={`${entry.email}${entry.status === 'Deactivated' ? ' · deaktiviert' : entry.status === 'Invited' ? ' · eingeladen' : ''}`}
              checked={userIds.has(entry.id)}
              onChange={(event) => toggle(entry.id, event.target.checked)}
            />
          ))}
        </FieldGroup>

        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !name.trim() || type === ''}>
            {busy ? 'Wird gespeichert …' : mandant ? 'Speichern' : 'Anlegen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
