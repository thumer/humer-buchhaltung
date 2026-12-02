import { useQuery } from '@tanstack/react-query'
import { Link, useLocation } from '@tanstack/react-router'
import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { assistentStatusQuery, assistentThreadQuery, useSendNachricht, useUpdateThread, type AssistentThread } from '../api/assistent.ts'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { ChatBubble, Thinking } from '../ui/Chat.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { TextAreaField, TextField } from '../ui/Field.tsx'
import { Kbd } from '../ui/Keyboard.tsx'
import { Nachricht } from './Nachricht.tsx'
import { beispielFragen } from './texte.ts'

/** How often the page looks while an answer is being written, here or by someone else. */
const NachsehenAlle = 1500

/**
 * How often it looks otherwise, so that someone who only watches sees a question of another person. Only while the page is
 * visible (TanStack Query pauses intervals of a hidden page).
 */
const NachsehenRuhig = 25_000

/**
 * One thread: its messages, what the Assistent is doing while it answers („denkt nach … sieht Buchungen an“), and the
 * field for the next question (Strg+Enter sends). An empty thread offers a few questions to start with. A question that
 * cannot go now (another one is being answered) stays in the field with a calm sentence.
 */
export function ThreadAnsicht({ threadId }: { threadId: string }) {
  const mandantId = useMandantId()
  const status = useQuery(assistentStatusQuery(mandantId))
  const send = useSendNachricht(mandantId, threadId)
  const thread = useQuery({
    ...assistentThreadQuery(mandantId, threadId),
    refetchInterval: (query) => (send.isPending || query.state.data?.lauf ? NachsehenAlle : NachsehenRuhig),
    refetchIntervalInBackground: false,
  })
  // A thread opened from a Prüfhinweis brings its question as a draft: the person reads it, changes it, and sends it or not.
  // Once the thread has messages (back in the history later), the draft is not offered again.
  const entwurf = useLocation({ select: (location) => location.state.entwurf })
  const [text, setText] = useState(() => ((thread.data?.nachrichten.length ?? 0) > 0 ? '' : (entwurf ?? '')))
  const [fehler, setFehler] = useState<string | null>(null)
  const [bearbeiten, setBearbeiten] = useState(false)
  const ende = useRef<HTMLDivElement>(null)
  const anzahl = thread.data?.nachrichten.length ?? 0

  // A new message scrolls into view; the page does not jump while one reads further up otherwise.
  useEffect(() => {
    ende.current?.scrollIntoView({ block: 'nearest' })
  }, [anzahl])

  if (thread.isPending) return <Loading />
  if (thread.isError) return <Notice kind="error">{errorText(thread.error)}</Notice>

  const view = thread.data
  const verfuegbar = status.data?.verfuegbar ?? true
  const archiviert = view.kopf.archiviert
  const gestellt = send.isPending ? send.variables : undefined
  const sichtbar = gestellt !== undefined && !view.nachrichten.some((nachricht) => nachricht.rolle === 'Person' && nachricht.text === gestellt.trim())

  function absenden(frage = text) {
    const wortlaut = frage.trim()
    if (!wortlaut || send.isPending) return
    setFehler(null)
    send.mutate(wortlaut, {
      onSuccess: () => setText((aktuell) => (aktuell.trim() === wortlaut ? '' : aktuell)),
      onError: (error) => {
        setText((aktuell) => aktuell || wortlaut)
        setFehler(error instanceof ApiError && error.status === 429 ? 'Zu viele Fragen in kurzer Zeit. Bitte eine Minute warten.' : errorText(error, 'Die Frage ging nicht durch.'))
      },
    })
  }

  function onSubmit(event: FormEvent) {
    event.preventDefault()
    absenden()
  }

  function onKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault()
      absenden()
    }
  }

  return (
    <section aria-labelledby="thread-titel" className="grid min-w-0 content-start gap-5">
      <header className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h2 id="thread-titel" className="text-lg font-semibold [overflow-wrap:anywhere]">
          {view.kopf.titel}
        </h2>
        <span className="flex gap-3">
          <TextButton onClick={() => setBearbeiten(true)}>Umbenennen</TextButton>
          <Archivieren thread={view} />
        </span>
      </header>
      <p className="-mt-3 text-xs text-ink-muted">Begonnen von {view.kopf.angelegtVon}. Alle Personen dieses Mandanten sehen den Thread.</p>
      {view.kopf.pruefhinweis ? (
        <p className="-mt-2 text-sm">
          Zu einem Prüfhinweis.{' '}
          <Link
            to="/m/$mandantId/pruefung"
            params={{ mandantId }}
            search={{ jahr: view.kopf.pruefhinweis.jahr, zeitraum: view.kopf.pruefhinweis.zeitraum ?? undefined }}
            state={{ pruefhinweis: view.kopf.pruefhinweis.schluessel }}
          >
            Zum Prüfhinweis
          </Link>{' '}
          <span className="text-ink-muted">– entschieden wird dort.</span>
        </p>
      ) : null}

      {view.nachrichten.length === 0 && !sichtbar ? (
        <div className="grid gap-2">
          <p className="text-ink-muted">Zum Beispiel:</p>
          <ul className="flex flex-wrap gap-2">
            {beispielFragen.map((frage) => (
              <li key={frage}>
                <Button size="sm" disabled={!verfuegbar || archiviert || send.isPending} onClick={() => absenden(frage)}>
                  {frage}
                </Button>
              </li>
            ))}
          </ul>
        </div>
      ) : (
        <ol aria-label="Verlauf" className="grid gap-5">
          {view.nachrichten.map((nachricht) => (
            <Nachricht key={nachricht.id} mandantId={mandantId} threadId={threadId} nachricht={nachricht} />
          ))}
          {sichtbar ? (
            <ChatBubble seite="rechts" kopf="Wird gesendet …">
              {gestellt}
            </ChatBubble>
          ) : null}
        </ol>
      )}

      <Thinking>
        {view.lauf || send.isPending ? (
          <>
            Der Assistent denkt nach{view.lauf?.schritt ? ` … ${view.lauf.schritt}` : ' …'}
            {view.lauf?.fuer && !send.isPending ? ` (Frage von ${view.lauf.fuer})` : null}
          </>
        ) : null}
      </Thinking>
      <div ref={ende} />

      {archiviert ? (
        <Notice kind="info">Dieser Thread ist archiviert. Zum Weiterfragen bitte ihn zurückholen.</Notice>
      ) : (
        <form onSubmit={onSubmit} className="grid gap-3">
          <TextAreaField
            label="Frage an den Assistenten"
            hint={
              <>
                <Kbd combo="Mod+Enter" /> sendet. Er antwortet aus den Daten dieses Mandanten und nennt die Vorgänge, auf die er sich stützt.
              </>
            }
            rows={3}
            maxLength={4000}
            value={text}
            onChange={(event) => setText(event.target.value)}
            onKeyDown={onKeyDown}
            disabled={!verfuegbar}
          />
          {fehler ? <Notice kind="warning">{fehler}</Notice> : null}
          <div>
            <Button type="submit" variant="primary" disabled={!verfuegbar || send.isPending || text.trim() === ''}>
              {send.isPending ? 'Wird beantwortet …' : 'Senden'}
            </Button>
          </div>
        </form>
      )}

      {bearbeiten ? <Umbenennen thread={view} onClose={() => setBearbeiten(false)} /> : null}
    </section>
  )
}

function Archivieren({ thread }: { thread: AssistentThread }) {
  const mandantId = useMandantId()
  const update = useUpdateThread(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const archiviert = thread.kopf.archiviert
  return (
    <>
      <TextButton
        disabled={update.isPending}
        onClick={() =>
          update.mutate(
            { id: thread.kopf.id, archiviert: !archiviert, version: thread.kopf.version },
            { onError: (error) => setFehler(errorText(error, 'Das hat nicht geklappt.')) },
          )
        }
      >
        {archiviert ? 'Zurückholen' : 'Archivieren'}
      </TextButton>
      {fehler ? <span className="text-sm text-danger">{fehler}</span> : null}
    </>
  )
}

function Umbenennen({ thread, onClose }: { thread: AssistentThread; onClose: () => void }) {
  const mandantId = useMandantId()
  const update = useUpdateThread(mandantId)
  const [titel, setTitel] = useState(thread.kopf.titel)
  const [fehler, setFehler] = useState<string | undefined>(undefined)

  function speichern(event: FormEvent) {
    event.preventDefault()
    update.mutate(
      { id: thread.kopf.id, titel, version: thread.kopf.version },
      {
        onSuccess: onClose,
        onError: (error) => setFehler(error instanceof ApiError ? (error.fieldErrors['titel']?.[0] ?? error.message) : errorText(error)),
      },
    )
  }

  return (
    <Dialog title="Thread umbenennen" onClose={onClose}>
      <form onSubmit={speichern} className="grid gap-4">
        <TextField label="Titel" value={titel} maxLength={120} onChange={(event) => setTitel(event.target.value)} error={fehler} autoFocus />
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={update.isPending || titel.trim() === ''}>
            Speichern
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
