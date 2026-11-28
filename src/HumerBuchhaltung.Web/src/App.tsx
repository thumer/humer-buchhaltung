import { useEffect, useState } from 'react'
import { getHealth, type Health } from './api/health.ts'

type LoadState =
  | { kind: 'loading' }
  | { kind: 'ready'; health: Health }
  | { kind: 'error'; message: string }

const databaseLabels: Record<Health['database'], string> = {
  NotConfigured: 'Nicht eingerichtet',
  Reachable: 'Erreichbar',
  Unreachable: 'Nicht erreichbar',
}

export function App() {
  const [state, setState] = useState<LoadState>({ kind: 'loading' })

  useEffect(() => {
    const abort = new AbortController()
    getHealth(abort.signal)
      .then((health) => setState({ kind: 'ready', health }))
      .catch((error: unknown) => {
        if (abort.signal.aborted) return
        setState({
          kind: 'error',
          message: error instanceof Error ? error.message : 'Unbekannter Fehler.',
        })
      })
    return () => abort.abort()
  }, [])

  return (
    <main className="stage">
      <section className="card" aria-labelledby="title">
        <p className="eyebrow">Familie Humer</p>
        <h1 id="title">Humer Buchhaltung</h1>
        <p className="lead">
          Das Grundgerüst steht. Anmeldung, Mandanten und Erfassung folgen mit den nächsten
          Arbeitspaketen.
        </p>
        <StatusPanel state={state} />
      </section>
    </main>
  )
}

function StatusPanel({ state }: { state: LoadState }) {
  switch (state.kind) {
    case 'loading':
      return (
        <p className="status" role="status">
          Verbindung zur Anwendung wird geprüft …
        </p>
      )
    case 'error':
      return (
        <p className="status status-error" role="alert">
          Die Anwendung ist nicht erreichbar. {state.message} Läuft die API auf Port 5280?
        </p>
      )
    case 'ready':
      return (
        <dl className="status status-ok">
          <div>
            <dt>Zustand</dt>
            <dd>{state.health.status === 'ok' ? 'Läuft' : state.health.status}</dd>
          </div>
          <div>
            <dt>Betriebsmodus</dt>
            <dd>{state.health.mode === 'Demo' ? 'Demo (fiktive Daten)' : 'Normal'}</dd>
          </div>
          <div>
            <dt>Datenbank</dt>
            <dd>{databaseLabels[state.health.database]}</dd>
          </div>
          <div>
            <dt>Version</dt>
            <dd>{state.health.version}</dd>
          </div>
        </dl>
      )
  }
}
