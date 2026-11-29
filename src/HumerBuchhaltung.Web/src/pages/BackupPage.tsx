import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { createBackupToken, revokeBackupToken, setBackupKey, type BackupStatus, type BackupToken } from '../api/backup.ts'
import { ApiError } from '../api/client.ts'
import { backupStatusQuery, errorText, keys } from '../api/queries.ts'
import { backupKeysSupported, generateBackupKeyPair, saveTextFile, shortKeyId, type BackupKeyPair } from '../backup/keys.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatBytes, formatDate, formatDateTime } from '../ui/format.ts'
import { Card, PageHeader, Row, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'

/**
 * Setting up and watching the backup. Every night the NAS fetches an encrypted copy of
 * everything; this page shows whether that works. Only for administrators.
 */
export function BackupPage() {
  const queryClient = useQueryClient()
  const { data: status, error, refetch } = useQuery(backupStatusQuery)
  const [dialog, setDialog] = useState<'key' | 'token' | null>(null)
  const [revoking, setRevoking] = useState<BackupToken | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  function done(text: string) {
    void queryClient.invalidateQueries({ queryKey: keys.backup })
    setNotice(text)
    setDialog(null)
    setRevoking(null)
  }

  if (error) {
    return (
      <>
        <PageHeader title="Sicherung" />
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{errorText(error)}</Notice>
          <Button onClick={() => void refetch()}>Erneut versuchen</Button>
        </div>
      </>
    )
  }

  const activeTokens = status?.tokens.filter((token) => !token.revokedAt) ?? []
  // The next step of setting up is the one main action of the page.
  const nextStep = !status ? null : !status.key ? 'key' : activeTokens.length === 0 ? 'token' : null

  return (
    <>
      <PageHeader
        title="Sicherung"
        lead="Jede Nacht holt die NAS zu Hause eine verschlüsselte Kopie aller Daten und Belege ab. Hier steht, ob das klappt."
      />

      {!status ? (
        <Loading className="mt-8">Stand der Sicherung wird geladen …</Loading>
      ) : (
        <>
          <div className="mt-8 grid gap-4">
            {notice ? <Notice kind="success">{notice}</Notice> : null}
            <StatusCard status={status} />
          </div>

          <Section
            title="Schlüssel"
            lead="Alles wird für diesen Schlüssel verschlüsselt, bevor es die Anwendung verlässt. Lesen kann es nur, wer die Datei mit dem privaten Schlüssel hat – weder die NAS noch die Anwendung haben sie."
            actions={
              <Button variant={nextStep === 'key' ? 'primary' : 'secondary'} onClick={() => setDialog('key')}>
                {status.key ? 'Schlüssel ersetzen' : 'Schlüssel einrichten'}
              </Button>
            }
          >
            {status.key ? (
              <RowList>
                <Row>
                  <RowTitle
                    title={<span className="font-mono tracking-wide">{shortKeyId(status.key.keyId)}</span>}
                    sub={`Kennung des Schlüssels · hinterlegt am ${formatDate(status.key.createdAt)}`}
                  />
                </Row>
              </RowList>
            ) : (
              <EmptyState title="Noch kein Schlüssel hinterlegt">Ohne Schlüssel gibt die Anwendung keine Sicherung heraus.</EmptyState>
            )}
          </Section>

          <Section
            title="Zugang für die NAS"
            lead="Mit diesem Zugang holt die NAS die Sicherung ab. Er öffnet nichts anderes, und was er liefert, ist verschlüsselt."
            actions={
              <Button variant={nextStep === 'token' ? 'primary' : 'secondary'} onClick={() => setDialog('token')}>
                Zugang anlegen
              </Button>
            }
          >
            {status.tokens.length === 0 ? (
              <EmptyState title="Noch kein Zugang angelegt" />
            ) : (
              <RowList>
                {status.tokens.map((token) => (
                  <Row key={token.id}>
                    <RowTitle
                      title={token.name}
                      sub={
                        token.revokedAt
                          ? `Gesperrt am ${formatDate(token.revokedAt)}`
                          : token.lastUsedAt
                            ? `Zuletzt verwendet am ${formatDateTime(token.lastUsedAt)}`
                            : `Angelegt am ${formatDate(token.createdAt)} · noch nie verwendet`
                      }
                    />
                    {token.revokedAt ? (
                      <Badge>Gesperrt</Badge>
                    ) : (
                      <Button size="sm" onClick={() => setRevoking(token)}>
                        Sperren
                      </Button>
                    )}
                  </Row>
                ))}
              </RowList>
            )}
          </Section>

          <Section title="Letzte Sicherungen" lead="Was die NAS als vollständig abgelegt gemeldet hat.">
            {status.recentRuns.length === 0 ? (
              <EmptyState title="Noch keine Sicherung gemeldet" />
            ) : (
              <DataTable
                caption="Letzte Sicherungen"
                rows={status.recentRuns}
                rowKey={(run) => `${run.completedAt}${run.setName}`}
                columns={[
                  { key: 'completedAt', header: 'Abgeschlossen', cell: (run) => formatDateTime(run.completedAt) },
                  { key: 'database', header: 'Datenbank', cell: (run) => formatBytes(run.databaseBytes), align: 'right' },
                  { key: 'files', header: 'Belege', cell: (run) => run.fileCount, align: 'right' },
                  { key: 'fileBytes', header: 'Größe der Belege', cell: (run) => formatBytes(run.fileBytes), align: 'right', hideOnPhone: true },
                ]}
              />
            )}
          </Section>
        </>
      )}

      {dialog === 'key' && status ? (
        <KeyDialog
          replaces={status.key !== null}
          onClose={() => setDialog(null)}
          onDone={() => done('Schlüssel hinterlegt. Ab jetzt wird jede Sicherung für ihn verschlüsselt.')}
        />
      ) : null}
      {dialog === 'token' ? <TokenDialog onClose={() => setDialog(null)} onDone={() => done('Zugang angelegt.')} /> : null}
      {revoking ? (
        <RevokeDialog token={revoking} onClose={() => setRevoking(null)} onDone={() => done(`Zugang „${revoking.name}“ gesperrt.`)} />
      ) : null}
    </>
  )
}

/** The one thing this page is about: did the last backup arrive? */
function StatusCard({ status }: { status: BackupStatus }) {
  const last = status.recentRuns[0]
  const lastText = last ? `Letzte Sicherung: ${formatDateTime(last.completedAt)}` : 'Noch keine Sicherung angekommen'

  const view = {
    Current: { tone: 'accent', badge: 'In Ordnung', title: lastText, text: 'Die NAS hat die letzte Sicherung vollständig abgelegt.' },
    Overdue: {
      tone: 'danger',
      badge: 'Überfällig',
      title: lastText,
      text: `Seit mehr als ${status.overdueAfterHours} Stunden ist keine Sicherung angekommen. Bitte nachsehen, ob die NAS läuft und das Internet erreicht.`,
    },
    Waiting: {
      tone: 'warning',
      badge: 'Wartet',
      title: 'Eingerichtet, aber noch keine Sicherung angekommen',
      text: 'Sobald die NAS das erste Mal abgeholt hat, steht es hier.',
    },
    NotSetUp: {
      tone: 'warning',
      badge: 'Nicht eingerichtet',
      title: 'Es gibt noch keine Sicherung',
      text: 'Dafür braucht es einen Schlüssel, einen Zugang für die NAS und das Abholprogramm auf der NAS. Solange das fehlt, gehören keine echten Daten in die Anwendung.',
    },
  } as const
  const { tone, badge, title, text } = view[status.state]

  return (
    <Card className="px-5 py-5">
      <Badge tone={tone}>{badge}</Badge>
      <p className="mt-3 text-2xl leading-snug font-semibold tracking-tight [overflow-wrap:anywhere]">{title}</p>
      <p className="mt-1.5 max-w-prose text-ink-muted">{text}</p>
    </Card>
  )
}

/**
 * Registers the key backups are encrypted for. The usual way creates it right here: the
 * private key is saved as a file on this device and only the public key is sent.
 */
function KeyDialog({ replaces, onClose, onDone }: { replaces: boolean; onClose: () => void; onDone: () => void }) {
  const supported = backupKeysSupported()
  const [mode, setMode] = useState<'create' | 'paste'>(supported ? 'create' : 'paste')
  const [pair, setPair] = useState<BackupKeyPair | null>(null)
  const [stored, setStored] = useState(false)
  const [pasted, setPasted] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const fileName = pair ? `humer-buchhaltung-sicherung-${pair.keyId.slice(0, 8)}.privat.pem` : ''

  async function create() {
    setBusy(true)
    setError(null)
    try {
      const created = await generateBackupKeyPair()
      setPair(created)
      saveTextFile(`humer-buchhaltung-sicherung-${created.keyId.slice(0, 8)}.privat.pem`, created.privateKeyPem)
    } catch {
      setError('Der Schlüssel konnte in diesem Browser nicht erzeugt werden. Bitte einen aktuellen Browser verwenden.')
    } finally {
      setBusy(false)
    }
  }

  async function register(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await setBackupKey(mode === 'create' ? (pair?.publicKeyPem ?? '') : pasted)
      onDone()
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['publicKeyPem']?.[0] : undefined
      setError(fieldMessage ?? errorText(failure, 'Der Schlüssel konnte nicht hinterlegt werden.'))
      setBusy(false)
    }
  }

  const ready = mode === 'create' ? pair !== null && stored : pasted.trim().length > 0

  return (
    <Dialog
      title={replaces ? 'Schlüssel ersetzen' : 'Schlüssel einrichten'}
      description="Der Schlüssel hat zwei Teile. Der öffentliche wird hier hinterlegt und verschlüsselt. Der private entschlüsselt – er wird nur auf diesem Gerät erzeugt und als Datei gespeichert."
      wide
      onClose={onClose}
    >
      <form onSubmit={register} noValidate className="grid gap-4">
        {replaces ? (
          <Notice kind="warning">
            Sicherungen, die es schon gibt, lassen sich weiterhin nur mit dem bisherigen privaten Schlüssel lesen. Die bisherige Datei daher
            aufbewahren.
          </Notice>
        ) : null}

        {mode === 'create' ? (
          pair ? (
            <>
              <Notice kind="success">
                Der Schlüssel ist erzeugt, die Datei <strong>{fileName}</strong> wurde gespeichert (meist im Ordner „Downloads“).
              </Notice>
              <p>
                Ohne diese Datei kann niemand mehr eine Sicherung lesen. Sie gehört an zwei sichere Orte, zum Beispiel in den
                Passwortmanager und auf einen USB-Stick im Schrank. Nicht auf die NAS.
              </p>
              <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
                <TextButton onClick={() => saveTextFile(fileName, pair.privateKeyPem)}>Datei noch einmal speichern</TextButton>
                <span className="text-sm text-ink-muted">
                  Kennung: <span className="font-mono">{shortKeyId(pair.keyId)}</span>
                </span>
              </div>
              <CheckField
                label="Ich habe die Datei an zwei sicheren Orten abgelegt."
                checked={stored}
                onChange={(event) => setStored(event.target.checked)}
              />
            </>
          ) : (
            <>
              <p>
                Mit „Schlüssel erzeugen“ entsteht der Schlüssel in diesem Browser, und die Datei mit dem privaten Teil wird gespeichert. Hinterlegt
                wird danach nur der öffentliche Teil.
              </p>
              <div>
                <Button onClick={() => void create()} disabled={busy}>
                  {busy ? 'Wird erzeugt …' : 'Schlüssel erzeugen'}
                </Button>
              </div>
            </>
          )
        ) : (
          <TextAreaField
            label="Öffentlicher Schlüssel"
            value={pasted}
            onChange={(event) => setPasted(event.target.value)}
            rows={8}
            className="font-mono text-sm"
            spellCheck={false}
            placeholder="-----BEGIN PUBLIC KEY-----"
            hint="RSA mit mindestens 3072 Bit im PEM-Format, zum Beispiel aus „hb-backup keygen“. Niemals den privaten Schlüssel einfügen."
          />
        )}

        {error ? <Notice kind="error">{error}</Notice> : null}

        {supported && !pair ? (
          <p className="text-sm">
            <TextButton
              onClick={() => {
                setMode(mode === 'create' ? 'paste' : 'create')
                setError(null)
              }}
            >
              {mode === 'create' ? 'Stattdessen einen vorhandenen öffentlichen Schlüssel einfügen' : 'Stattdessen hier einen neuen Schlüssel erzeugen'}
            </TextButton>
          </p>
        ) : null}

        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !ready}>
            {busy && ready ? 'Wird hinterlegt …' : 'Schlüssel hinterlegen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/** Creates the access for a device. The token is shown once, here, and never again. */
function TokenDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const [name, setName] = useState('')
  const [token, setToken] = useState<string | null>(null)
  const [copied, setCopied] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [nameError, setNameError] = useState<string | undefined>(undefined)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setNameError(undefined)
    try {
      setToken((await createBackupToken(name)).token)
    } catch (failure) {
      const fieldMessage = failure instanceof ApiError ? failure.fieldErrors['name']?.[0] : undefined
      if (fieldMessage) setNameError(fieldMessage)
      else setError(errorText(failure, 'Der Zugang konnte nicht angelegt werden.'))
    } finally {
      setBusy(false)
    }
  }

  async function copy() {
    if (!token) return
    try {
      await navigator.clipboard.writeText(token)
      setCopied(true)
    } catch {
      setError('Kopieren hat nicht funktioniert. Bitte den Zugangsschlüssel im Feld markieren und von Hand kopieren.')
    }
  }

  if (token) {
    return (
      // Closing counts as done: the access exists from the moment it was shown.
      <Dialog title="Zugang angelegt" description="Dieser Zugangsschlüssel wird nur jetzt angezeigt. Er kommt auf der NAS in die Einstellung HB_TOKEN." onClose={onDone}>
        <div className="grid gap-4">
          <TextField
            label="Zugangsschlüssel"
            value={token}
            readOnly
            className="font-mono text-sm"
            onFocus={(event) => event.target.select()}
            hint="Wer ihn hat, kann die verschlüsselte Sicherung abholen – lesen kann er sie ohne den privaten Schlüssel nicht."
          />
          {copied ? <Notice kind="success">In die Zwischenablage kopiert.</Notice> : null}
          {error ? <Notice kind="error">{error}</Notice> : null}
        </div>
        <DialogActions>
          <Button onClick={() => void copy()}>Kopieren</Button>
          <Button variant="primary" onClick={onDone}>
            Fertig
          </Button>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Dialog title="Zugang anlegen" description="Für jedes Gerät, das Sicherungen abholt, ein eigener Zugang. So lässt sich einer sperren, ohne die anderen zu stören." onClose={onClose}>
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="Bezeichnung"
          value={name}
          onChange={(event) => setName(event.target.value)}
          autoComplete="off"
          maxLength={100}
          placeholder="z. B. NAS im Keller"
          error={nameError}
          autoFocus
          required
        />
        {error ? <Notice kind="error">{error}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={busy || !name.trim()}>
            {busy ? 'Wird angelegt …' : 'Anlegen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

function RevokeDialog({ token, onClose, onDone }: { token: BackupToken; onClose: () => void; onDone: () => void }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function revoke() {
    setBusy(true)
    setError(null)
    try {
      await revokeBackupToken(token.id)
      onDone()
    } catch (failure) {
      setError(errorText(failure, 'Der Zugang konnte nicht gesperrt werden.'))
      setBusy(false)
    }
  }

  return (
    <Dialog
      title={`Zugang „${token.name}“ sperren?`}
      description="Das Gerät kann ab sofort keine Sicherung mehr abholen. Das lässt sich nicht rückgängig machen; bei Bedarf wird ein neuer Zugang angelegt."
      onClose={onClose}
    >
      {error ? <Notice kind="error">{error}</Notice> : null}
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={busy} onClick={() => void revoke()}>
          {busy ? 'Wird gesperrt …' : 'Sperren'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
