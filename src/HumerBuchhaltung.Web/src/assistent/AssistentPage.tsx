import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router'
import { ArrowLeft, BookOpen } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { assistentStatusQuery, assistentThreadsQuery, useCreateThread, type AssistentStatus } from '../api/assistent.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Button, buttonLook, TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDateTime, formatEuro, formatNumber } from '../ui/format.ts'
import { PageHeader } from '../ui/Layout.tsx'
import { useMediaQuery, wideScreen } from '../ui/useMediaQuery.ts'
import { hinweisDaten } from './texte.ts'
import { ThreadAnsicht } from './ThreadAnsicht.tsx'

// The Assistent of a Mandant: the shared threads on the left, the open thread on the right. On a phone the list and the
// thread are views of their own (…/assistent and …/assistent/<Thread>), with a way back. Calm by design: one note that it
// advises and does not decide, and where the data go, the use of the month in small print.

const threadRoute = getRouteApi('/m/$mandantId/assistent/$threadId')

export function AssistentPage() {
  const breit = useMediaQuery(wideScreen)
  return (
    <Rahmen>
      <div className="grid gap-6 lg:grid-cols-[18rem_minmax(0,1fr)]">
        <ThreadListe />
        {breit ? (
          <EmptyState title="Einen Thread wählen oder neu beginnen">
            Alle Threads gehören dem Mandanten: Jede Person, die hier arbeitet, sieht sie und kann sie fortführen.
          </EmptyState>
        ) : null}
      </div>
    </Rahmen>
  )
}

export function AssistentThreadPage() {
  const { threadId } = threadRoute.useParams()
  const mandantId = useMandantId()
  const breit = useMediaQuery(wideScreen)
  return (
    <Rahmen>
      <div className="grid gap-6 lg:grid-cols-[18rem_minmax(0,1fr)]">
        {breit ? (
          <ThreadListe aktiv={threadId} />
        ) : (
          <Link to="/m/$mandantId/assistent" params={{ mandantId }} className="inline-flex min-h-11 items-center gap-2 no-underline">
            <ArrowLeft aria-hidden="true" className="size-4" /> Alle Threads
          </Link>
        )}
        <ThreadAnsicht key={threadId} threadId={threadId} />
      </div>
    </Rahmen>
  )
}

function Rahmen({ children }: { children: ReactNode }) {
  const mandantId = useMandantId()
  const status = useQuery(assistentStatusQuery(mandantId))
  return (
    <div className="grid gap-6">
      <PageHeader
        title="Assistent"
        lead={
          <>
            <strong className="font-semibold text-ink">Berät, entscheidet nicht.</strong> {hinweisDaten}
          </>
        }
        actions={
          <Link to="/m/$mandantId/assistent/unterlagen" params={{ mandantId }} className={buttonLook()}>
            <BookOpen aria-hidden="true" className="size-4" /> Unterlagen
          </Link>
        }
      />
      {status.data && !status.data.verfuegbar ? (
        <Notice kind="info">Der Assistent ist nicht eingerichtet; Fragen gehen nirgends hin. Die Threads bleiben lesbar.</Notice>
      ) : null}
      {status.data?.verbrauch.limitErreicht ? (
        <Notice kind="warning">Das Monatslimit ist erreicht. Fragen werden gespeichert, aber erst im nächsten Monat wieder beantwortet.</Notice>
      ) : null}
      {status.data?.verbrauch.steuerwissenLimitErreicht ? (
        <Notice kind="info">
          Das Monatslimit für Unterlagen ist erreicht. Bis zum nächsten Monat sucht der Assistent in den Unterlagen nur nach Wörtern und bereitet
          keine neuen vor; Fragen beantwortet er weiter.
        </Notice>
      ) : null}
      {children}
      {status.data ? <Verbrauch status={status.data} /> : null}
    </div>
  )
}

/**
 * The use of this month, in small print: roughly in euro where prices are set, always in tokens – the chat and, apart with a
 * limit of its own, the preparing and searching of the Unterlagen; the pre-check of mailbox attachments only once it was used.
 */
function Verbrauch({ status }: { status: AssistentStatus }) {
  const { verbrauch } = status
  const [monat, jahr] = [verbrauch.monat.slice(5), verbrauch.monat.slice(0, 4)]
  return (
    <p className="text-xs text-ink-muted">
      Diesen Monat ({monat}/{jahr}){verbrauch.euro !== null ? ` etwa ${formatEuro(verbrauch.euro)}, ` : ' '}
      {formatNumber(verbrauch.tokens)} von {formatNumber(verbrauch.limit)} Tokens · Unterlagen {formatNumber(verbrauch.steuerwissenTokens)} von{' '}
      {formatNumber(verbrauch.steuerwissenLimit)} Tokens · Texterkennung {formatNumber(verbrauch.texterkennungSeiten)} von{' '}
      {formatNumber(verbrauch.texterkennungLimit)} Seiten
      {verbrauch.guenstigTokens > 0
        ? ` · Postfach-Vorprüfung ${formatNumber(verbrauch.guenstigTokens)} von ${formatNumber(verbrauch.guenstigLimit)} Tokens`
        : null}
      {verbrauch.preisStand ? ` · Preise: ${verbrauch.preisStand}` : null}
      {status.quelle ? ` · ${status.quelle}` : null}
    </p>
  )
}

/** The threads of the Mandant, the most recently active first; „Neuer Thread“ above, the archive below. */
function ThreadListe({ aktiv }: { aktiv?: string }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const [archiv, setArchiv] = useState(false)
  const threads = useQuery(assistentThreadsQuery(mandantId, archiv))
  const create = useCreateThread(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)

  function neu() {
    setFehler(null)
    create.mutate(null, {
      onSuccess: (thread) => void navigate({ to: '/m/$mandantId/assistent/$threadId', params: { mandantId, threadId: thread.kopf.id } }),
      onError: (error) => setFehler(errorText(error, 'Der Thread ließ sich nicht anlegen.')),
    })
  }

  return (
    <nav aria-label="Threads" className="grid content-start gap-3">
      {archiv ? (
        <h2 className="text-base font-semibold">Archiv</h2>
      ) : (
        <Button onClick={neu} disabled={create.isPending}>
          Neuer Thread
        </Button>
      )}
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      {threads.isPending ? (
        <Loading />
      ) : threads.isError ? (
        <Notice kind="error">{errorText(threads.error)}</Notice>
      ) : threads.data.length === 0 ? (
        <p className="text-sm text-ink-muted">{archiv ? 'Im Archiv liegt nichts.' : 'Noch keine Threads. Eine Frage beginnt einen.'}</p>
      ) : (
        <ul className="divide-y divide-line overflow-hidden rounded-card border border-line bg-surface">
          {threads.data.map((thread) => (
            <li key={thread.id}>
              <Link
                to="/m/$mandantId/assistent/$threadId"
                params={{ mandantId, threadId: thread.id }}
                aria-current={thread.id === aktiv ? 'page' : undefined}
                className={cx('grid gap-0.5 px-4 py-3 no-underline hover:bg-sunken', thread.id === aktiv && 'bg-accent-soft')}
              >
                <span className="font-semibold text-ink [overflow-wrap:anywhere]">{thread.titel}</span>
                <span className="text-xs text-ink-muted">
                  {thread.laeuft ? 'antwortet gerade … · ' : null}
                  {formatDateTime(thread.zuletztAktivAm)} · {formatCount(thread.nachrichten, 'Nachricht', 'Nachrichten')}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
      <TextButton onClick={() => setArchiv(!archiv)} className="justify-self-start">
        {archiv ? 'Zurück zu den Threads' : 'Archiv zeigen'}
      </TextButton>
    </nav>
  )
}
